using DisVM;

namespace DisVM.Tests;

public class ProgLifecycleTests
{
    private static DisNativeModule Sleeper() => new DisNativeModule("Sleeper")
        .Export("nap", (vm, frame) => vm.SleepCurrent(vm.ReadArgWord(frame, 0)));

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Sleepers_wake_in_virtual_time_order(WordSize wordSize)
    {
        var b = new TestModuleBuilder(wordSize);
        int w = b.Word;
        int data = b.AddType(2 * w, 0xc0); // MP0: "Sleeper" string, MP1: channel
        int entry = b.AddFrameType(3);
        int child = b.AddFrameType(5);
        int e0 = b.LocalOffset(0), e1 = b.LocalOffset(1), e2 = b.LocalOffset(2);
        int c0 = b.LocalOffset(0), c1 = b.LocalOffset(1), c2 = b.LocalOffset(2);
        int c3 = b.LocalOffset(3), c4 = b.LocalOffset(4);
        b.AddDefS("Sleeper", 0);
        int group = b.AddLinkage("nap");

        // Parent: data channel, spawn 30ms/1 then 10ms/2, receive both ids.
        b.NewcwMp(2, w);
        b.Frame(child, e0);
        b.MovwImmToFrameIndirect(30, e0, c0);
        b.MovwImmToFrameIndirect(1, e0, c1);
        b.MovwMpToFrameIndirect(w, e0, c2);
        b.Spawn(e0, 14);
        b.Frame(child, e0);
        b.MovwImmToFrameIndirect(10, e0, c0);
        b.MovwImmToFrameIndirect(2, e0, c1);
        b.MovwMpToFrameIndirect(w, e0, c2);
        b.Spawn(e0, 14);
        b.RecvMp(w, e1);
        b.RecvMp(w, e2);
        b.Ret();
        Assert.Equal(14, b.InstructionCount);

        // Child: nap(ms), then send id.
        b.Iload(0, group, c3);
        b.Mframe(c3, 0, c4);
        b.MovwFpToIndirect(c0, c4, 8 * w); // native arg 0
        b.Mcall(c4, 0, c3);
        b.Send(c1, c2);
        b.Ret();

        var module = DisModule.Load(b.Build(0, entry, dataSize: 2 * w), wordSize);
        Assert.Contains(module.DataRecords, r => r.Kind == 3 && r.TargetOffset == 0);
        var vm = new DisVm(wordSize);
        var mpProbe = vm.CreateModuleData(module);
        Assert.IsType<DisString>(vm.Heap.Resolve(vm.Layout.ReadHandle(mpProbe, 0)));
        vm.RegisterNativeModule(Sleeper());
        var result = vm.Run(module, instructionBudget: 10_000);

        Assert.Equal(2, vm.Layout.ReadWord(result.EntryFrame.Data, e1)); // 10ms first
        Assert.Equal(1, vm.Layout.ReadWord(result.EntryFrame.Data, e2)); // 30ms second
        Assert.Equal(30, vm.CurrentTimeMs); // virtual ticks, no wall clock
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Faulting_prog_is_isolated_and_sibling_completes(WordSize wordSize)
    {
        var b = new TestModuleBuilder(wordSize);
        int w = b.Word;
        int data = b.AddWordType();
        int entry = b.AddFrameType(2);
        int child = b.AddFrameType(2);
        int e0 = b.LocalOffset(0), e1 = b.LocalOffset(1);
        int c0 = b.LocalOffset(0), c1 = b.LocalOffset(1);

        b.NewcwMp(2, 0);                 // 0
        b.Frame(child, e0);              // 1
        b.MovwMpToFrameIndirect(0, e0, c0); // 2
        b.Spawn(e0, 10);                 // 3: faulting child
        b.Frame(child, e0);              // 4
        b.MovwMpToFrameIndirect(0, e0, c0); // 5
        b.MovwImmToFrameIndirect(2, e0, c1); // 6
        b.Spawn(e0, 11);                 // 7: good child
        b.RecvMp(0, e1);                 // 8
        b.Ret();                         // 9
        b.Emit((Opcode)250, 0x3b);       // 10: fault
        b.Send(c1, c0);                  // 11
        b.Ret();                         // 12

        var module = DisModule.Load(b.Build(0, entry, dataSize: w), wordSize);
        var vm = new DisVm(wordSize);
        int events = 0;
        vm.ProgFaulted += (_, _) => events++;
        var result = vm.Run(module, instructionBudget: 10_000);

        Assert.Equal(2, vm.Layout.ReadWord(result.EntryFrame.Data, e1));
        Assert.Single(vm.Faults);
        Assert.Equal(1, events);
        Assert.Equal(250, vm.Faults[0].Opcode);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Exit_terminates_only_the_current_prog(WordSize wordSize)
    {
        var b = new TestModuleBuilder(wordSize);
        int w = b.Word;
        int data = b.AddWordType();
        int entry = b.AddFrameType(2);
        int child = b.AddFrameType(2);
        int e0 = b.LocalOffset(0), e1 = b.LocalOffset(1);
        int c0 = b.LocalOffset(0), c1 = b.LocalOffset(1);

        b.NewcwMp(2, 0);                 // 0
        b.Frame(child, e0);              // 1
        b.MovwMpToFrameIndirect(0, e0, c0); // 2
        b.Spawn(e0, 10);                 // 3: child exits
        b.Frame(child, e0);              // 4
        b.MovwMpToFrameIndirect(0, e0, c0); // 5
        b.MovwImmToFrameIndirect(3, e0, c1); // 6
        b.Spawn(e0, 11);                 // 7: child sends
        b.RecvMp(0, e1);                 // 8
        b.Ret();                         // 9
        b.Emit(Opcode.IEXIT, 0x3b);      // 10
        b.Send(c1, c0);                  // 11
        b.Ret();                         // 12

        var module = DisModule.Load(b.Build(0, entry, dataSize: w), wordSize);
        var vm = new DisVm(wordSize);
        var result = vm.Run(module, instructionBudget: 10_000);

        Assert.Equal(3, vm.Layout.ReadWord(result.EntryFrame.Data, e1));
        Assert.Empty(vm.Faults);
    }
}
