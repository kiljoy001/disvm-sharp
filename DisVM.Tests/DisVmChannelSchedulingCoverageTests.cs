using System.Reflection;
using DisVM;

namespace DisVM.Tests;

public sealed class DisVmChannelSchedulingCoverageTests
{
    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Buffered_channel_full_send_blocks_and_deadlocks(WordSize ws)
    {
        var b = new TestModuleBuilder(ws);
        int f = b.AddFrameType(4);
        int O(int i) => b.LocalOffset(i);
        b.Newcw(1, O(0));
        b.MovwImm(1, O(1)); b.Send(O(1), O(0));
        b.MovwImm(2, O(1)); b.Send(O(1), O(0));
        b.Ret();
        var m = DisModule.Load(b.Build(0, f, 0), ws);
        var ex = Assert.Throws<DisRuntimeException>(() => new DisVm(ws).Run(m));
        Assert.Equal("all processes are blocked (deadlock); no runnable process or sleeper", ex.Message);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Receive_admits_blocked_sender_and_wakes_it(WordSize ws)
    {
        var b = new TestModuleBuilder(ws);
        int w = b.Word;
        int entry = b.AddFrameType(10);
        int child = b.AddFrameType(4);
        int E(int i) => b.LocalOffset(i);
        int C(int i) => b.LocalOffset(i);
        b.Newcw(1, E(0)); // value channel capacity 1
        b.Newcw(1, E(1)); // done channel capacity 1
        b.MovwImm(10, E(2)); b.Send(E(2), E(0));
        b.Frame(child, E(3));
        b.MovwFpToIndirect(E(0), E(3), C(0));
        b.MovwFpToIndirect(E(1), E(3), C(1));
        b.Spawn(E(3), 12);
        b.Recv(E(0), E(4)); // 10, then blocked sender's 20 moves into the buffer
        b.Recv(E(0), E(6)); // next receive must get the rotated 20
        b.Recv(E(1), E(5)); // waits for child 99; deadlocks if child not woken
        b.Ret();
        // child at pc 12
        b.MovwImm(20, C(2));
        b.Send(C(2), C(0));
        b.MovwImm(99, C(3));
        b.Send(C(3), C(1));
        b.Ret();
        var m = DisModule.Load(b.Build(0, entry, 0), ws);
        var vm = new DisVm(ws) { Quantum = 8 };
        var r = vm.Run(m, 200000);
        Assert.Equal(0, r.ExitCode);
        Assert.Equal(10, vm.Layout.ReadWord(r.EntryFrame.Data, E(4)));
        Assert.Equal(20, vm.Layout.ReadWord(r.EntryFrame.Data, E(6)));
        Assert.Equal(99, vm.Layout.ReadWord(r.EntryFrame.Data, E(5)));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Alternate_receive_admits_blocked_sender_and_wakes_it(WordSize ws)
    {
        var b = new TestModuleBuilder(ws);
        int entry = b.AddFrameType(24);
        int child = b.AddFrameType(4);
        int E(int i) => b.LocalOffset(i);
        int C(int i) => b.LocalOffset(i);
        b.Newcw(1, E(0));
        b.Newcw(1, E(1));
        b.MovwImm(10, E(2)); b.Send(E(2), E(0));
        b.Frame(child, E(3));
        b.MovwFpToIndirect(E(0), E(3), C(0));
        b.MovwFpToIndirect(E(1), E(3), C(1));
        b.Spawn(E(3), 18);
        int t = 10;
        b.MovwImm(0, E(t)); b.MovwImm(1, E(t + 1));
        b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), E(0), E(t + 2));
        b.Emit(Opcode.ILEA, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), E(14), E(t + 3));
        b.MovwImm(99, E(14)); b.MovwImm(9, E(15));
        b.Emit(Opcode.INBALT, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), E(t), E(15));
        b.Recv(E(1), E(16));
        b.Recv(E(0), E(17));
        b.Ret();
        Assert.Equal(18, b.InstructionCount);
        b.MovwImm(20, C(2));
        b.Send(C(2), C(0));
        b.MovwImm(99, C(3));
        b.Send(C(3), C(1));
        b.Ret();
        var m = DisModule.Load(b.Build(0, entry, 0), ws);
        var vm = new DisVm(ws) { Quantum = 8 };
        var r = vm.Run(m, 200000);
        Assert.Equal(0, r.ExitCode);
        Assert.Equal(10, vm.Layout.ReadWord(r.EntryFrame.Data, E(14)));
        Assert.Equal(0, vm.Layout.ReadWord(r.EntryFrame.Data, E(15)));
        Assert.Equal(99, vm.Layout.ReadWord(r.EntryFrame.Data, E(16)));
        Assert.Equal(20, vm.Layout.ReadWord(r.EntryFrame.Data, E(17)));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void TrySelectReceive_wakes_blocked_sender_and_admits_sender(WordSize ws)
    {
        var vm = new DisVm(ws);
        int w = (int)ws / 8;
        var elem = new DisTypeDescriptor { Id = -1, Size = w, PointerMap = new byte[] { 0x80 }, FileOffset = 0 };
        var channel = vm.Heap.NewChannel(elem, 1);
        var frame = new DisFrame(0x20000000, new DisTypeDescriptor
        { Id = -1, Size = 6 * w, PointerMap = new byte[w], FileOffset = 0 }, new byte[6 * w], null!);
        var mod = DisModule.Load(new TestModuleBuilder(ws).Build(0, -1), ws);

        // Direct blocked sender handoff.
        byte[] pending = new byte[w];
        vm.Layout.WriteWord(pending, 0, 55);
        var sender = new DisProcess(1, mod, new byte[w], frame, 0)
        { State = ProcessState.Send, PendingValue = pending, Channel = channel };
        channel.SendQueue.Enqueue(sender);
        Assert.Equal(0, vm.TrySelectReceive([channel], out var got));
        Assert.NotNull(got);
        Assert.Equal(55, vm.Layout.ReadWord(got!, 0));
        Assert.Equal(ProcessState.Ready, sender.State);
        Assert.Null(sender.PendingValue);

        // Buffered value first, then blocked sender is admitted into freed buffer.
        var c2 = vm.Heap.NewChannel(elem, 1);
        byte[] first = new byte[w];
        vm.Layout.WriteWord(first, 0, 11);
        c2.Buffer.Add(first);
        byte[] second = new byte[w];
        vm.Layout.WriteWord(second, 0, 22);
        var sender2 = new DisProcess(2, mod, new byte[w], frame, 0)
        { State = ProcessState.Send, PendingValue = second, Channel = c2 };
        c2.SendQueue.Enqueue(sender2);
        Assert.Equal(0, vm.TrySelectReceive([c2], out var got2));
        Assert.Equal(11, vm.Layout.ReadWord(got2!, 0));
        Assert.Equal(ProcessState.Ready, sender2.State);
        Assert.Single(c2.Buffer);
        Assert.Equal(22, vm.Layout.ReadWord(c2.Buffer[0], 0));
        Assert.Equal(0, vm.TrySelectReceive([c2], out var got2b));
        Assert.Equal(22, vm.Layout.ReadWord(got2b!, 0));
        Assert.Empty(c2.Buffer);

        // Buffered value with no sender.
        byte[] only = new byte[w];
        vm.Layout.WriteWord(only, 0, 33);
        c2.Buffer.Add(only);
        Assert.Equal(0, vm.TrySelectReceive([c2], out var got3));
        Assert.Equal(33, vm.Layout.ReadWord(got3!, 0));
        Assert.Empty(c2.Buffer);

        Assert.Equal(-1, vm.TrySelectReceive([c2], out var none));
        Assert.Null(none);
    }
}
