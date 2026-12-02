using DisVM;

namespace DisVM.Tests;

public class SchedulerTests
{
    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Producer_consumer_over_unbuffered_channel(WordSize wordSize)
    {
        var b = new TestModuleBuilder(wordSize);
        int w = b.Word;
        int data = b.AddType(w * 2, 0xc0);          // MP0 data chan, MP1 done chan
        int entry = b.AddFrameType(3);
        int prod = b.AddFrameType(2);
        int cons = b.AddFrameType(4);

        int e0 = b.LocalOffset(0), e1 = b.LocalOffset(1), e2 = b.LocalOffset(2);
        int pl0 = b.LocalOffset(0), pl1 = b.LocalOffset(1);
        int cl0 = b.LocalOffset(0), cl1 = b.LocalOffset(1), cl2 = b.LocalOffset(2), cl3 = b.LocalOffset(3);

        // Parent: create data + done channels, spawn producer/consumer, wait.
        b.NewcwMp(0, 0);                        // 0: MP0 = data channel
        b.NewcwMp(0, w);                        // 1: MP1 = done channel
        b.Frame(prod, e0);                    // 2
        b.MovwMpToFrameIndirect(0, e0, pl0);// 3: producer arg = data chan
        b.Spawn(e0, 11);                      // 4
        b.Frame(cons, e1);                    // 5
        b.MovwMpToFrameIndirect(0, e1, cl0);// 6: consumer arg = data chan
        b.MovwMpToFrameIndirect(w, e1, cl1);// 7: consumer arg = done chan
        b.Spawn(e1, 18);                      // 8
        b.RecvMp(w, e2);                      // 9: wait for sum
        b.Ret();                              // 10

        Assert.Equal(11, b.InstructionCount);

        // Producer: send 10, 20, 30 then exit.
        b.MovwImm(10, pl1); b.Send(pl1, pl0);
        b.MovwImm(20, pl1); b.Send(pl1, pl0);
        b.MovwImm(30, pl1); b.Send(pl1, pl0);
        b.Ret();
        Assert.Equal(18, b.InstructionCount);

        // Consumer: receive three values, sum, send sum on done channel.
        b.MovwImm(0, cl2);
        b.Recv(cl0, cl3); b.AddwFp(cl2, cl3, cl2);
        b.Recv(cl0, cl3); b.AddwFp(cl2, cl3, cl2);
        b.Recv(cl0, cl3); b.AddwFp(cl2, cl3, cl2);
        b.Send(cl2, cl1);
        b.Ret();

        var module = DisModule.Load(b.Build(0, entry, dataSize: w * 2), wordSize);
        var vm = new DisVm(wordSize);
        var result = vm.Run(module, instructionBudget: 10_000);

        Assert.Equal(60, vm.Layout.ReadWord(result.EntryFrame.Data, e2));
        Assert.Equal(5, result.Frames.Count);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Spawned_processes_run_in_spawn_order(WordSize wordSize)
    {
        var b = new TestModuleBuilder(wordSize);
        int w = b.Word;
        int data = b.AddType(w * 2, 0xc0);
        int entry = b.AddFrameType(4);
        int child = b.AddFrameType(2);
        int l0 = b.LocalOffset(0), l1 = b.LocalOffset(1), l2 = b.LocalOffset(2), l3 = b.LocalOffset(3);
        int cl0 = b.LocalOffset(0), cl1 = b.LocalOffset(1);

        b.NewcwMp(10, 0); // 0: buffered channel in MP0
        for (int id = 1; id <= 3; id++)
        {
            b.Frame(child, l0);
            b.MovwMpToFrameIndirect(0, l0, cl0);
            b.MovwImmToFrameIndirect(id, l0, cl1);
            b.Spawn(l0, 17);
        }
        Assert.Equal(13, b.InstructionCount);

        b.RecvMp(0, l1);
        b.RecvMp(0, l2);
        b.RecvMp(0, l3);
        b.Ret();
        Assert.Equal(17, b.InstructionCount);

        b.Send(cl1, cl0); // child sends its id
        b.Ret();

        var module = DisModule.Load(b.Build(0, entry, dataSize: w * 2), wordSize);
        var vm = new DisVm(wordSize);
        var result = vm.Run(module, instructionBudget: 10_000);

        Assert.Equal(1, vm.Layout.ReadWord(result.EntryFrame.Data, l1));
        Assert.Equal(2, vm.Layout.ReadWord(result.EntryFrame.Data, l2));
        Assert.Equal(3, vm.Layout.ReadWord(result.EntryFrame.Data, l3));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Two_receivers_race_and_each_value_goes_to_one(WordSize wordSize)
    {
        var b = new TestModuleBuilder(wordSize);
        int w = b.Word;
        int data = b.AddType(2 * w, 0xc0); // MP0 data, MP1 result
        int entry = b.AddFrameType(3);
        int child = b.AddFrameType(3);
        int e0 = b.LocalOffset(0), e1 = b.LocalOffset(1), e2 = b.LocalOffset(2);
        int c0 = b.LocalOffset(0), c1 = b.LocalOffset(1), c2 = b.LocalOffset(2);

        b.NewcwMp(0, 0);                        // 0: unbuffered data channel
        b.NewcwMp(2, w);                        // 1: buffered result channel
        b.Frame(child, e0);                     // 2
        b.MovwMpToFrameIndirect(0, e0, c0);     // 3
        b.MovwMpToFrameIndirect(w, e0, c1);     // 4
        b.Spawn(e0, 18);                        // 5: receiver A
        b.Frame(child, e0);                     // 6
        b.MovwMpToFrameIndirect(0, e0, c0);     // 7
        b.MovwMpToFrameIndirect(w, e0, c1);     // 8
        b.Spawn(e0, 18);                        // 9: receiver B
        b.MovwMpToFp(0, e2);                   // 10: data channel handle
        b.MovwImm(7, e1);                       // 11
        b.Send(e1, e2);                         // 12
        b.MovwImm(8, e1);                       // 13
        b.Send(e1, e2);                         // 14
        b.RecvMp(w, e1);                        // 15
        b.RecvMp(w, e2);                        // 16
        b.Ret();                                // 17
        Assert.Equal(18, b.InstructionCount);

        // Receiver: take one value, forward it to the result channel.
        b.Recv(c0, c2);
        b.Send(c2, c1);
        b.Ret();

        var module = DisModule.Load(b.Build(0, entry, dataSize: 2 * w), wordSize);
        var vm = new DisVm(wordSize);
        var result = vm.Run(module, instructionBudget: 10_000);

        int first = vm.Layout.ReadWord(result.EntryFrame.Data, e1);
        int second = vm.Layout.ReadWord(result.EntryFrame.Data, e2);
        Assert.Equal(new[] { 7, 8 }, new[] { first, second }.OrderBy(x => x).ToArray());
    }

    [Fact]
    public void Alt_selects_the_first_ready_channel_in_declaration_order()
    {
        var vm = new DisVm(WordSize.Bits64);
        var word = new DisTypeDescriptor
        {
            Id = -1, Size = 8, PointerMap = Array.Empty<byte>(), FileOffset = 0,
        };
        var c0 = vm.Heap.NewChannel(word, 1);
        var c1 = vm.Heap.NewChannel(word, 1);

        var v1 = new byte[8];
        vm.Layout.WriteWord(v1, 0, 7);
        c1.Buffer.Add(v1);

        Assert.Equal(1, vm.TrySelectReceive(new[] { c0, c1 }, out var selected));
        Assert.NotNull(selected);
        Assert.Equal(7, vm.Layout.ReadWord(selected!, 0));

        var v0 = new byte[8];
        vm.Layout.WriteWord(v0, 0, 9);
        c0.Buffer.Add(v0);
        Assert.Equal(0, vm.TrySelectReceive(new[] { c0, c1 }, out var selected0));
        Assert.Equal(9, vm.Layout.ReadWord(selected0!, 0));
        Assert.Equal(-1, vm.TrySelectReceive(new[] { c0, c1 }, out _));
    }
}

