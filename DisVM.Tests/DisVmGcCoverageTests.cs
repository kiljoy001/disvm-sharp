using System.Collections;
using System.Reflection;
using DisVM;

namespace DisVM.Tests;

public sealed class DisVmGcCoverageTests
{
    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public async Task Gc_threshold_uses_live_count_times_two_with_many_args(WordSize ws)
    {
        var b = new TestModuleBuilder(ws);
        int f = b.AddFrameType(5, 8, 9);
        b.Ret();
        var m = DisModule.Load(b.Build(0, f), ws);
        string[] args = Enumerable.Repeat("arg", 17000).ToArray();
        foreach (bool async in new[] { false, true })
        {
            var vm = new DisVm(ws);
            typeof(DisVm).GetField("_nextGcLive", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(vm, 0);
            var r = async ? await vm.RunAsync(m, 10, args) : vm.Run(m, 10, args);
            Assert.Equal(0, r.ExitCode);
            Assert.True((int)typeof(DisVm).GetField("_nextGcLive", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(vm)! > 32768);
            Assert.True(r.Frames.ContainsKey(r.EntryFrame.Handle));
            Assert.True(vm.Heap.LiveCount > 16384);
        }
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Gc_frames_threshold_mutations_exact(WordSize ws)
    {
        var b = new TestModuleBuilder(ws);
        int child = b.AddFrameType(1);
        int ef = b.AddFrameType(4);
        int O(int i) => b.LocalOffset(i);
        b.MovwImm(0, O(0));
        int loopStart = b.InstructionCount;
        b.Frame(child, O(1));
        b.AddwImm(O(0), 1, O(0));
        b.MovwImm(4095, O(2));
        b.Emit(Opcode.IBLTW, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AIMM), O(2), O(0), loopStart);
        b.Ret();
        var m = DisModule.Load(b.Build(0, ef), ws);
        var vm = new DisVm(ws) { Quantum = 1 };
        typeof(DisVm).GetField("_nextGcLive", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(vm, int.MaxValue);
        var r = vm.Run(m, 100_000);
        Assert.Equal(0, r.ExitCode);
        Assert.True(vm.Heap.CollectionCount >= 1);
        Assert.True(r.Frames.Count < 10);
    }

    [Fact]
    public void Collect_garbage_direct_roots_frames_channels_mp_and_done_processes()
    {
        var ws = WordSize.Bits64;
        int w = 8;
        var vm = new DisVm(ws);
        var heap = vm.Heap;
        var moduleWithData = DisModule.Load(new TestModuleBuilder(ws)
            .Build(0, -1), ws); // no types, entry invalid
        var typeWithData = new TestModuleBuilder(ws);
        typeWithData.AddType(w, 0x80);
        int tf = typeWithData.AddFrameType(1);
        typeWithData.Ret();
        var module = DisModule.Load(typeWithData.Build(0, tf, w), ws);
        var frameType = new DisTypeDescriptor
        {
            Id = -1, Size = 11 * w, PointerMap = new byte[] { 0x04 }, FileOffset = 0,
        };
        var smallType = new DisTypeDescriptor
        {
            Id = -1, Size = 6 * w, PointerMap = new byte[] { 0x04 }, FileOffset = 0,
        };
        DisFrame MakeFrame(int handle, DisTypeDescriptor type, int stringSlot, int strHandle)
        {
            var f = new DisFrame(handle, type, new byte[type.Size], module);
            vm.Layout.WriteHandle(f.Data, stringSlot * w, strHandle);
            return f;
        }

        var mainStr = heap.NewString("main");
        var callerStr = heap.NewString("caller");
        var zeroStr = heap.NewString("zero");
        var minStr = heap.NewString("min");
        var maxStr = heap.NewString("max");
        var negStr = heap.NewString("neg");
        var savedStr = heap.NewString("saved");
        var mpStr = heap.NewString("mp");
        var chanStr = heap.NewString("chan");
        var doneStr = heap.NewString("done");
        var deadStr = heap.NewString("dead");

        var mainFrame = MakeFrame(0x30000000, frameType, 5, mainStr.Handle);
        // Slots 6..9 carry child frame handles (including boundaries).
        var zeroFrame = MakeFrame(0, smallType, 5, zeroStr.Handle);
        var minFrame = MakeFrame(0x20000000, smallType, 5, minStr.Handle);
        var maxFrame = MakeFrame(int.MaxValue, smallType, 5, maxStr.Handle);
        var negFrame = MakeFrame(-5, smallType, 5, negStr.Handle);
        // Negative frame is outside the handle range and must not become a root.
        vm.Layout.WriteHandle(mainFrame.Data, 6 * w, 0x20000000);
        vm.Layout.WriteHandle(mainFrame.Data, 7 * w, int.MaxValue);
        vm.Layout.WriteHandle(mainFrame.Data, 8 * w, -5);
        vm.Layout.WriteHandle(mainFrame.Data, 9 * w, 0);
        var callerFrame = MakeFrame(0x30000001, smallType, 5, callerStr.Handle);
        mainFrame.SavedFp = callerFrame.Handle;
        callerFrame.SavedFp = callerFrame.Handle; // cycle must stop via seen set

        var savedMp = new byte[w];
        vm.Layout.WriteHandle(savedMp, 0, savedStr.Handle);
        mainFrame.SavedMp = savedMp;
        mainFrame.SavedModule = module; // type 0 is pointer slot at 0

        var p = new DisProcess(0, module, new byte[w], mainFrame, 0) { State = ProcessState.Running };
        vm.Layout.WriteHandle(p.Mp, 0, mpStr.Handle);
        var elem = new DisTypeDescriptor { Id = -1, Size = w, PointerMap = new byte[] { 0x80 }, FileOffset = 0 };
        var chan = heap.NewChannel(elem, 1);
        var buf = new byte[w];
        vm.Layout.WriteHandle(buf, 0, chanStr.Handle);
        chan.Buffer.Add(buf);
        p.Channel = chan;

        // Done process whose frame/channel references must not be roots.
        var doneStr2 = heap.NewString("done2");
        var doneChanStr = heap.NewString("donechan");
        var doneFrame = MakeFrame(0x30000002, smallType, 5, doneStr2.Handle);
        var doneChan = heap.NewChannel(elem, 1);
        var dbuf = new byte[w];
        vm.Layout.WriteHandle(dbuf, 0, doneChanStr.Handle);
        doneChan.Buffer.Add(dbuf);
        var pDone = new DisProcess(1, module, new byte[w], doneFrame, 0)
        { State = ProcessState.Done, Channel = doneChan };
        // A process whose module has no type0 and nonempty MP exercises the null-type guard.
        var pNoType = new DisProcess(2, moduleWithData, new byte[w],
            MakeFrame(0x30000003, smallType, 5, deadStr.Handle), 0) { State = ProcessState.Done };

        var processes = (IList)typeof(DisVm).GetField("_processes", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(vm)!;
        processes.Add(p); processes.Add(pDone); processes.Add(pNoType);
        var frames = (IDictionary)typeof(DisVm).GetField("_frames", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(vm)!;
        frames[mainFrame.Handle] = mainFrame;
        frames[callerFrame.Handle] = callerFrame;
        frames[zeroFrame.Handle] = zeroFrame;
        frames[minFrame.Handle] = minFrame;
        frames[maxFrame.Handle] = maxFrame;
        frames[negFrame.Handle] = negFrame;

        vm.CollectGarbage();

        Assert.True(heap.IsAlive(mainStr));
        Assert.True(heap.IsAlive(callerStr));
        Assert.True(heap.IsAlive(minStr));
        Assert.True(heap.IsAlive(maxStr));
        Assert.True(heap.IsAlive(savedStr));
        Assert.True(heap.IsAlive(mpStr));
        Assert.True(heap.IsAlive(chanStr));
        Assert.False(heap.IsAlive(negStr));
        Assert.False(heap.IsAlive(doneStr2));
        Assert.False(heap.IsAlive(doneChanStr));
        Assert.False(heap.IsAlive(deadStr));
        Assert.True(frames.Contains(mainFrame.Handle));
        Assert.True(frames.Contains(callerFrame.Handle));
        Assert.True(frames.Contains(minFrame.Handle));
        Assert.True(frames.Contains(maxFrame.Handle));
        Assert.False(frames.Contains(negFrame.Handle));
        Assert.False(frames.Contains(doneFrame.Handle));
        // Zero handle is below the frame-handle range, so it is dead.
        Assert.False(frames.Contains(zeroFrame.Handle));
        Assert.False(heap.IsAlive(zeroStr));
    }
}
