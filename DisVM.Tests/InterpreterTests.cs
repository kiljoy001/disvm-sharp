using DisVM;

namespace DisVM.Tests;

public class InterpreterTests
{
    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Arithmetic_load_store_and_ret(WordSize wordSize)
    {
        var b = new TestModuleBuilder(wordSize);
        int data = b.AddWordType();          // id 0: module data (one word)
        int frame = b.AddFrameType(5);       // id 1
        int l0 = b.LocalOffset(0), l1 = b.LocalOffset(1), l2 = b.LocalOffset(2);
        int l3 = b.LocalOffset(3), l4 = b.LocalOffset(4);

        b.MovwImm(6, l0);
        b.MovwImm(7, l1);
        b.AddwFp(l0, l1, l2);       // (6 + 7)
        b.MulwImm(l2, 2, l3);       // * 2
        b.SubwImm(l3, 1, l4);       // - 1  => 25
        b.Ret();

        var image = b.Build(0, frame, dataSize: b.Word);
        var module = DisModule.Load(image, wordSize);
        var vm = new DisVm(wordSize);

        var result = vm.Run(module);

        Assert.Equal(25, vm.Layout.ReadWord(result.EntryFrame.Data, l4));
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(6, result.InstructionsExecuted);
        Assert.Single(result.Frames);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Branch_and_immediate_middle_operand(WordSize wordSize)
    {
        var b = new TestModuleBuilder(wordSize);
        int data = b.AddWordType();
        int frame = b.AddFrameType(3);
        int counter = b.LocalOffset(0), sum = b.LocalOffset(1), resultOff = b.LocalOffset(2);

        b.MovwImm(5, counter);
        b.MovwImm(0, sum);
        // loop: sum += counter; counter -= 1; if counter > 0 goto loop
        b.AddwFp(sum, counter, sum);
        b.SubwImm(counter, 1, counter);
        b.BgtwImm(0, counter, 2);
        b.Movw(sum, resultOff);
        b.Ret();

        var image = b.Build(0, frame, dataSize: b.Word);
        var module = DisModule.Load(image, wordSize);
        var vm = new DisVm(wordSize);
        var result = vm.Run(module);

        Assert.Equal(15, vm.Layout.ReadWord(result.EntryFrame.Data, resultOff));
        Assert.True(result.InstructionsExecuted > 10); // loop actually iterated
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Frame_call_ret_and_module_data(WordSize wordSize)
    {
        var b = new TestModuleBuilder(wordSize);
        int data = b.AddWordType();      // id 0
        int entryFrame = b.AddFrameType(2); // id 1
        int funcFrame = b.AddFrameType(0);  // id 2
        int slot = b.LocalOffset(0), outOff = b.LocalOffset(1);

        // 0: FRAME funcFrame -> slot; 1: CALL slot -> 4
        b.Frame(funcFrame, slot);
        b.Call(slot, 4);
        b.MovwMpToFp(0, outOff); // 2: read result from MP
        b.Ret();                 // 3
        b.MovwImmToMp(42, 0);    // 4
        b.Ret();                 // 5

        var image = b.Build(0, entryFrame, dataSize: b.Word);
        var module = DisModule.Load(image, wordSize);
        Assert.Equal("Test", module.Name);
        Assert.Equal(6, module.InstructionCount);

        var vm = new DisVm(wordSize);
        var result = vm.Run(module);

        Assert.Equal(42, vm.Layout.ReadWord(result.EntryFrame.Data, outOff));
        Assert.Equal(2, result.Frames.Count); // entry + callee frames are retained for inspection
        Assert.Contains(result.Frames.Values, f => f.Type.Id == funcFrame);
    }

    [Fact]
    public void Modules_resolve_through_the_vm_registry()
    {
        var b = new TestModuleBuilder(WordSize.Bits64);
        int data = b.AddWordType();
        int frame = b.AddFrameType(0);
        b.Ret();
        var module = DisModule.Load(b.Build(0, frame, dataSize: b.Word), WordSize.Bits64);

        var vm = new DisVm(WordSize.Bits64);
        vm.RegisterModule(module);

        Assert.True(vm.TryResolveModule("Test", out var resolved));
        Assert.Same(module, resolved);
        Assert.False(vm.TryResolveModule("Missing", out _));
    }

    [Fact]
    public void Invalid_pc_is_a_typed_runtime_error()
    {
        var b = new TestModuleBuilder(WordSize.Bits64);
        int data = b.AddWordType();
        int frame = b.AddFrameType(0);
        b.Jmp(99);

        var module = DisModule.Load(b.Build(0, frame, dataSize: b.Word), WordSize.Bits64);
        var vm = new DisVm(WordSize.Bits64);
        Assert.Throws<DisRuntimeException>(() => vm.Run(module));
    }

    [Fact]
    public void Divide_by_zero_is_a_typed_runtime_error()
    {
        var b = new TestModuleBuilder(WordSize.Bits64);
        int data = b.AddWordType();
        int frame = b.AddFrameType(3);
        int l0 = b.LocalOffset(0), l1 = b.LocalOffset(1), l2 = b.LocalOffset(2);
        b.MovwImm(10, l0);
        b.MovwImm(0, l1);
        // IDIVW d = m / s with m=l0, s=l1
        b.Emit(Opcode.IDIVW, 0x80 | (1 << 3) | 1, l0, l1, l2);
        b.Ret();

        var module = DisModule.Load(b.Build(0, frame, dataSize: b.Word), WordSize.Bits64);
        var vm = new DisVm(WordSize.Bits64);
        Assert.Throws<DisRuntimeException>(() => vm.Run(module));
    }
}
