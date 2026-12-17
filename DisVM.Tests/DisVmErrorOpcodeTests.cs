using DisVM;

namespace DisVM.Tests;

public sealed class DisVmErrorOpcodeTests
{
    private static (TestModuleBuilder B, Func<int, int> O, int Frame, int Data) New(WordSize ws, bool abc = false, int locals = 16)
    {
        var b = new TestModuleBuilder(ws);
        int data = abc ? (int)ws / 8 : 0;
        if (data > 0) b.AddType(data);
        if (abc) b.AddDefS("abc", 0);
        int f = b.AddFrameType(locals);
        return (b, i => b.LocalOffset(i), f, data);
    }
    private static string Status(WordSize ws, int data, TestModuleBuilder b, int frame)
    {
        var m = DisModule.Load(b.Build(0, frame, data), ws);
        return new DisVm(ws).Run(m, 100000, []).Status;
    }
    private static void Imm(TestModuleBuilder b, Func<int, int> O, int v, int slot) => b.MovwImm(v, O(slot));

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void String_array_list_bounds_and_errors(WordSize ws)
    {
        int w = (int)ws / 8;
        // IMOVM and IMOVMP error paths and n == 0 no-op.
        {
            var (b, O, f, d) = New(ws);
            Imm(b, O, 0x11223344, 0); Imm(b, O, 0x12345678, 1);
            b.Emit(Opcode.IMOVM, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 0, O(0), O(1));
            b.Ret();
            var m = DisModule.Load(b.Build(0, f, d), ws);
            var r = new DisVm(ws).Run(m, 100000, []);
            Assert.Equal(0, r.ExitCode);
            Assert.Equal(0x12345678, new WordLayout(ws).ReadWord(r.EntryFrame.Data, O(1)));
        }
        {
            var (b, O, f, d) = New(ws);
            b.Emit(Opcode.IMOVM, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), -1, O(0), O(1));
            b.Ret();
            var m = DisModule.Load(b.Build(0, f, d), ws);
            var ex = Assert.Throws<DisRuntimeException>(() => new DisVm(ws).Run(m, 100000, []));
            Assert.Equal("MOVM out of bounds", ex.Message);
        }
        {
            var (b, O, f, d) = New(ws);
            b.Emit(Opcode.IMOVM, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 2000, O(0), O(1));
            b.Ret();
            var m = DisModule.Load(b.Build(0, f, d), ws);
            var ex = Assert.Throws<DisRuntimeException>(() => new DisVm(ws).Run(m, 100000, []));
            Assert.Equal("MOVM out of bounds", ex.Message);
        }
        {
            var (b, O, f, d) = New(ws);
            b.Emit(Opcode.IMOVMP, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 99, O(0), O(1));
            b.Ret();
            var m = DisModule.Load(b.Build(0, f, d), ws);
            var ex = Assert.Throws<DisRuntimeException>(() => new DisVm(ws).Run(m, 100000, []));
            Assert.Equal("MOVMP unknown type 99", ex.Message);
        }

        // String errors.
        foreach (var (op, arg, expect) in new[]
        {
            (Opcode.IINDC, 3, "array bounds error"),
            (Opcode.IINDC, -1, "array bounds error"),
        })
        {
            var (b, O, f, d) = New(ws, abc: true);
            b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, O(0));
            Imm(b, O, arg, 1);
            b.Emit(op, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), O(1), O(0), O(2));
            b.Ret();
            Assert.Equal(expect, Status(ws, d, b, f));
        }
        // IINDC nil string.
        {
            var (b, O, f, d) = New(ws);
            Imm(b, O, -1, 0); Imm(b, O, 0, 1);
            b.Emit(Opcode.IINDC, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), O(1), O(0), O(2));
            b.Ret();
            Assert.Equal("dereference of nil", Status(ws, d, b, f));
        }
        // IINSC append valid, nil destination, and bounds errors.
        {
            var (b, O, f, d) = New(ws, abc: true);
            b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, O(0));
            Imm(b, O, (int)'!', 1); Imm(b, O, 3, 2);
            b.Emit(Opcode.IINSC, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), O(2), O(1), O(0));
            b.Ret();
            var m = DisModule.Load(b.Build(0, f, d), ws);
            var vm = new DisVm(ws); var r = vm.Run(m, 100000, []);
            Assert.Equal(0, r.ExitCode);
            int h = vm.Layout.ReadHandle(r.EntryFrame.Data, O(0));
            Assert.Equal("abc!", ((DisString)vm.Heap.Resolve(h)!).ToString());
        }
        foreach (int bad in new[] { -1, 4 })
        {
            var (b, O, f, d) = New(ws, abc: true);
            b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, O(0));
            Imm(b, O, (int)'!', 1); Imm(b, O, bad, 2);
            b.Emit(Opcode.IINSC, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), O(2), O(1), O(0));
            b.Ret();
            Assert.Equal("array bounds error", Status(ws, d, b, f));
        }
        {
            var (b, O, f, d) = New(ws);
            Imm(b, O, -1, 0); Imm(b, O, (int)'Z', 1); Imm(b, O, 0, 2);
            b.Emit(Opcode.IINSC, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), O(2), O(1), O(0));
            b.Ret();
            var m = DisModule.Load(b.Build(0, f, d), ws);
            var vm = new DisVm(ws); var r = vm.Run(m, 100000, []);
            Assert.Equal(0, r.ExitCode);
            Assert.Equal("Z", ((DisString)vm.Heap.Resolve(vm.Layout.ReadHandle(r.EntryFrame.Data, O(0)))!).ToString());
        }
        // ICVTAC nil and non-array cases.
        {
            var (b, O, f, d) = New(ws);
            Imm(b, O, -1, 0);
            b.Emit(Opcode.ICVTAC, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(0), O(1));
            b.Ret();
            var m = DisModule.Load(b.Build(0, f, d), ws);
            var vm = new DisVm(ws); var r = vm.Run(m, 100000, []);
            Assert.Equal(-1, vm.Layout.ReadHandle(r.EntryFrame.Data, O(1)));
        }
        // ISLICEC bounds.
        foreach (var (s, e, ptrInit, expect) in new[]
        {
            (-1, 1, 0, "array bounds error"),
            (2, 1, 0, "array bounds error"),
            (0, 4, 0, "array bounds error"),
            (0, 1, -1, "array bounds error"),
        })
        {
            var (b, O, f, d) = New(ws, abc: true);
            if (ptrInit == 0)
                b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, O(0));
            else Imm(b, O, -1, 0);
            Imm(b, O, s, 1); Imm(b, O, e, 2);
            b.Emit(Opcode.ISLICEC, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), O(2), O(1), O(0));
            b.Ret();
            Assert.Equal(expect, Status(ws, d, b, f));
        }
        // ISLICEA / ISLICELA errors.
        foreach (var (op, st, en, ptrInit, expect) in new[]
        {
            (Opcode.ISLICEA, -1, 1, 1, "array bounds error"),
            (Opcode.ISLICEA, 2, 1, 1, "array bounds error"),
            (Opcode.ISLICEA, 0, 4, 1, "array bounds error"),
            (Opcode.ISLICEA, 0, 1, -1, "dereference of nil"),
            (Opcode.ISLICELA, -1, 1, 2, "array bounds error"),
            (Opcode.ISLICELA, 1, 1, 2, "array bounds error"),
            (Opcode.ISLICELA, 0, 1, -1, "dereference of nil"),
        })
        {
            var (b, O, f, d) = New(ws, abc: true);
            b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, O(0));
            b.Emit(Opcode.ICVTCA, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(0), O(1));
            if (op == Opcode.ISLICEA)
            {
                if (ptrInit >= 0) b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(ptrInit), O(3));
                else Imm(b, O, -1, 3);
                Imm(b, O, st, 4); Imm(b, O, en, 5);
                b.Emit(op, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), O(5), O(4), O(3));
            }
            else
            {
                // ISLICELA: source pointer O1, middle start, destination O2 (array or nil)
                if (ptrInit >= 0) b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(1), O(2));
                else Imm(b, O, -1, 2);
                Imm(b, O, st, 4);
                b.Emit(op, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), O(4), O(1), O(2));
            }
            b.Ret();
            Assert.Equal(expect, Status(ws, d, b, f));
        }
        // ITAIL/IHEAD nil and non-list.
        {
            var (b, O, f, d) = New(ws);
            Imm(b, O, -1, 0);
            b.Emit(Opcode.ITAIL, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(0), O(1));
            b.Ret();
            Assert.Equal("dereference of nil", Status(ws, d, b, f));
        }
        {
            var (b, O, f, d) = New(ws, abc: true);
            b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, O(0));
            b.Emit(Opcode.ITAIL, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(0), O(1));
            b.Ret();
            var m = DisModule.Load(b.Build(0, f, d), ws);
            var ex = Assert.Throws<DisRuntimeException>(() => new DisVm(ws).Run(m, 100000, []));
            Assert.Contains("TAIL source is not a list", ex.Message);
        }
        {
            var (b, O, f, d) = New(ws);
            Imm(b, O, -1, 0);
            b.Emit(Opcode.IHEADP, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(0), O(1));
            b.Ret();
            Assert.Equal("dereference of nil", Status(ws, d, b, f));
        }
        // HEADM/HEADMP errors on a non-raw list and wrong type.
        {
            var (b, O, f, d) = New(ws);
            Imm(b, O, -1, 0); Imm(b, O, 7, 1);
            b.Emit(Opcode.ICONSW, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(1), O(0));
            b.Emit(Opcode.IHEADM, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 1, O(0), O(2));
            b.Ret();
            var m = DisModule.Load(b.Build(0, f, d), ws);
            var ex = Assert.Throws<DisRuntimeException>(() => new DisVm(ws).Run(m, 100000, []));
            Assert.Equal("HEADM of non-raw head", ex.Message);
        }
        {
            var (b, O, f, d) = New(ws);
            Imm(b, O, -1, 0); Imm(b, O, 7, 1);
            b.Emit(Opcode.ICONSW, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(1), O(0));
            b.Emit(Opcode.IHEADMP, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 0, O(0), O(2));
            b.Ret();
            // Type 0 is the module data type (size 0), existing here because Data==0 means no type 0.
            // On raw-list absence the HEADMP check still rejects the non-raw head first.
            var m = DisModule.Load(b.Build(0, f, d), ws);
            var ex = Assert.Throws<DisRuntimeException>(() => new DisVm(ws).Run(m, 100000, []));
            Assert.Equal("HEADMP of non-raw head", ex.Message);
        }
    }
}

public sealed class DisVmFrameOpcodeErrorTests
{
    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Frame_spawn_call_invalid_handles_and_types(WordSize ws)
    {
        // IFRAME unknown type.
        var b = new TestModuleBuilder(ws);
        int f = b.AddFrameType(4);
        int O(int i) => b.LocalOffset(i);
        b.Emit(Opcode.IFRAME, VmOp.Add(VmOp.AXNON, VmOp.AIMM, VmOp.AFP), 99, O(0));
        b.Ret();
        var m = DisModule.Load(b.Build(0, f, 0), ws);
        var ex = Assert.Throws<DisRuntimeException>(() => new DisVm(ws).Run(m, 100000, []));
        Assert.Equal("FRAME unknown type 99", ex.Message);

        // ISPAWN source not a frame.
        var b2 = new TestModuleBuilder(ws); int f2 = b2.AddFrameType(4);
        int O2(int i) => b2.LocalOffset(i);
        b2.MovwImm(-1, O2(0));
        b2.Emit(Opcode.ISPAWN, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AIMM), O2(0), 0);
        b2.Ret();
        var m2 = DisModule.Load(b2.Build(0, f2, 0), ws);
        var ex2 = Assert.Throws<DisRuntimeException>(() => new DisVm(ws).Run(m2, 100000, []));
        Assert.Equal("SPAWN source is not a frame", ex2.Message);

        // ICALL target not a frame.
        var b3 = new TestModuleBuilder(ws); int f3 = b3.AddFrameType(4);
        int O3(int i) => b3.LocalOffset(i);
        b3.MovwImm(-1, O3(0));
        b3.Emit(Opcode.ICALL, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AIMM), O3(0), 0);
        b3.Ret();
        var m3 = DisModule.Load(b3.Build(0, f3, 0), ws);
        var ex3 = Assert.Throws<DisRuntimeException>(() => new DisVm(ws).Run(m3, 100000, []));
        Assert.Equal("CALL target is not a frame", ex3.Message);
    }
}
