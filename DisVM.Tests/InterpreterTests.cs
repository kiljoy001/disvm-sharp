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
        Assert.Equal(42, vm.Layout.ReadWord(result.ModuleData, 0));
        Assert.Equal(2, result.Frames.Count); // entry + callee frames are retained for inspection
        Assert.Contains(result.Frames.Values, f => f.Type.Id == funcFrame);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Function_arguments_and_return_value(WordSize wordSize)
    {
        var b = new TestModuleBuilder(wordSize);
        int data = b.AddWordType();
        int entry = b.AddFrameType(2);
        int func = b.AddFrameType(2);
        int slot = b.LocalOffset(0), outOff = b.LocalOffset(1);
        int arg = b.LocalOffset(0), tmp = b.LocalOffset(1);

        b.Frame(func, slot);                    // 0
        b.MovwImmToFrameIndirect(21, slot, arg); // 1: callee arg = 21
        b.Call(slot, 5);                         // 2
        b.MovwMpToFp(0, outOff);                 // 3: result from MP
        b.Ret();                                 // 4
        b.MulwImm(arg, 2, tmp);                  // 5: double the argument
        b.MovwFpToMp(tmp, 0);                    // 6
        b.Ret();                                 // 7

        var module = DisModule.Load(b.Build(0, entry, dataSize: b.Word), wordSize);
        var vm = new DisVm(wordSize);
        var result = vm.Run(module);

        Assert.Equal(42, vm.Layout.ReadWord(result.EntryFrame.Data, outOff));
        Assert.Equal(42, vm.Layout.ReadWord(result.ModuleData, 0));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Array_indexing_uses_indw_address_tokens(WordSize wordSize)
    {
        var b = new TestModuleBuilder(wordSize);
        int data = b.AddWordType();       // id 0: MP
        int elem = b.AddWordType();       // id 1: array element
        int frame = b.AddFrameType(4);
        int arr = b.LocalOffset(0), idx = b.LocalOffset(1), addr = b.LocalOffset(2), got = b.LocalOffset(3);

        b.Newa(elem, 3, arr);                 // 0
        b.MovwImm(1, idx);                    // 1
        b.Indw(addr, arr, idx);               // 2: address of arr[1]
        b.MovwImmToIndirect(99, addr, 0);     // 3: arr[1] = 99
        b.Indw(addr, arr, idx);               // 4: address again
        b.MovwIndirectToFp(addr, 0, got);     // 5: got = arr[1]
        b.Ret();                              // 6

        var module = DisModule.Load(b.Build(0, frame, dataSize: b.Word), wordSize);
        var vm = new DisVm(wordSize);
        var result = vm.Run(module);

        Assert.Equal(99, vm.Layout.ReadWord(result.EntryFrame.Data, got));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Heap_list_is_built_with_consp_and_walked_with_tail(WordSize wordSize)
    {
        var b = new TestModuleBuilder(wordSize);
        int data = b.AddWordType();
        int node = b.AddType(b.Word); // id 1: empty ADT used as list head pointer
        int frame = b.AddFrameType(6, 2); // local 2 is the list pointer
        int n0 = b.LocalOffset(0), n1 = b.LocalOffset(1), list = b.LocalOffset(2);
        int count = b.LocalOffset(3), nil = b.LocalOffset(4);

        b.MovwImm(-1, list);      // 0
        b.New(node, n0);          // 1
        b.New(node, n1);          // 2
        b.Consp(n1, list);        // 3: list = n1 :: nil
        b.Consp(n0, list);        // 4: list = n0 :: list
        b.MovwImm(0, count);      // 5
        b.MovwImm(-1, nil);       // 6
        b.BeqwImm(-1, list, 11);  // 7: while list != nil
        b.Tail(list, list);       // 8
        b.AddwImm(count, 1, count); // 9
        b.Jmp(7);                 // 10
        b.Ret();                  // 11

        var module = DisModule.Load(b.Build(0, frame, dataSize: b.Word), wordSize);
        var vm = new DisVm(wordSize);
        var result = vm.Run(module);

        Assert.Equal(2, vm.Layout.ReadWord(result.EntryFrame.Data, count));
    }

    [Fact]
    public void Unimplemented_opcode_names_pc_and_opcode()
    {
        var b = new TestModuleBuilder(WordSize.Bits64);
        int data = b.AddWordType();
        int frame = b.AddFrameType(0);
        b.Emit((Opcode)250, 0x3b); // no operands, unknown opcode byte

        var module = DisModule.Load(b.Build(0, frame, dataSize: b.Word), WordSize.Bits64);
        var vm = new DisVm(WordSize.Bits64);
        var ex = Assert.Throws<DisExecutionException>(() => vm.Run(module));

        Assert.Equal(0, ex.Pc);
        Assert.Equal(250, ex.Opcode);
        Assert.Contains("pc 0 opcode 250", ex.Message);
    }

    [Fact]
    public void Only_import_free_real_fixture_blocks_instead_of_faking_success()
    {
        // pause.dis is the only .dis in purgatorio-64/dis with no imports:
        // it creates a channel and receives forever. There is no pure-compute
        // module without Sys in that tree, so the capstone stays in slice (e).
        var module = DisModule.Load(Path.Combine(AppContext.BaseDirectory, "fixtures", "purgatorio64", "pause.dis"),
            WordSize.Bits64);
        Assert.Empty(module.LinkageDescriptors);

        var vm = new DisVm(WordSize.Bits64);
        var ex = Assert.Throws<DisRuntimeException>(() => vm.Run(module));
        Assert.Contains("blocked", ex.Message);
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
        var result = vm.Run(module);
        Assert.Equal("zero divide", result.Status);
        Assert.Equal("zero divide", result.ExitMessage);
    }
}
