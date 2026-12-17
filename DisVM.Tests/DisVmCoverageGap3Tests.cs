using System.Collections;
using System.Reflection;
using DisVM;

namespace DisVM.Tests;

public sealed class DisVmSliceAndCaseCoverageTests
{
    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Array_and_string_slice_boundaries(WordSize ws)
    {
        int w = (int)ws / 8;
        // ISLICEA zero-length slice at start == end.
        var b = new TestModuleBuilder(ws);
        b.AddType(w, 0x80);
        int byteType = b.AddType(1);
        b.AddDefA(byteType, 4, 0);
        int f = b.AddFrameType(8);
        int O(int i) => b.LocalOffset(i);
        b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, O(0));
        b.MovwImm(2, O(1)); b.MovwImm(2, O(2));
        b.Emit(Opcode.ISLICEA, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), O(2), O(1), O(0));
        b.Emit(Opcode.ILENA, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(0), O(3));
        b.Ret();
        var vm = new DisVm(ws);
        var r = vm.Run(DisModule.Load(b.Build(0, f, w), ws), 100000, []);
        Assert.Equal(0, r.ExitCode);
        Assert.Equal(0, vm.Layout.ReadWord(r.EntryFrame.Data, O(3)));

        // ISLICEC start 0 is valid and keeps the slice text.
        var sb = new TestModuleBuilder(ws);
        sb.AddType(w, 0x80);
        sb.AddDefS("abcd", 0);
        int sf = sb.AddFrameType(8);
        int S(int i) => sb.LocalOffset(i);
        sb.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, S(0));
        sb.MovwImm(0, S(1)); sb.MovwImm(2, S(2));
        sb.Emit(Opcode.ISLICEC, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), S(2), S(1), S(0));
        sb.Ret();
        var svm = new DisVm(ws);
        var sr = svm.Run(DisModule.Load(sb.Build(0, sf, w), ws), 100000, []);
        Assert.Equal(0, sr.ExitCode);
        int sh = svm.Layout.ReadHandle(sr.EntryFrame.Data, S(0));
        Assert.Equal("ab", ((DisString)svm.Heap.Resolve(sh)!).ToString());

        // ISLICEC nil 0..0 writes the nil handle over an existing non-nil word.
        var nb = new TestModuleBuilder(ws);
        int nf = nb.AddFrameType(4);
        int N(int i) => nb.LocalOffset(i);
        nb.MovwImm(5, N(0)); nb.MovwImm(0, N(1)); nb.MovwImm(0, N(2));
        nb.Emit(Opcode.ISLICEC, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), N(2), N(1), N(0));
        nb.Ret();
        var nvm = new DisVm(ws);
        var nr = nvm.Run(DisModule.Load(nb.Build(0, nf, 0), ws), 100000, []);
        Assert.Equal(-1, nvm.Layout.ReadHandle(nr.EntryFrame.Data, N(0)));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Slicela_copies_at_start_zero_and_exact_fit_with_element_stride(WordSize ws)
    {
        int w = (int)ws / 8;
        foreach (int start in new[] { 0, 2 })
        {
            var b = new TestModuleBuilder(ws);
            b.AddType(2 * w, 0xC0);
            int elem = b.AddType(4);
            b.AddDefA(elem, 2, 0);
            b.AddDefA(elem, 4, w);
            b.AddDefDind(0, 0); b.AddDefB(0x11, 0); b.AddDefDapop();
            b.AddDefDind(1, 0); b.AddDefB(0x22, 0); b.AddDefDapop();
            int f = b.AddFrameType(8);
            int O(int i) => b.LocalOffset(i);
            b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, O(0));
            b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), w, O(1));
            b.MovwImm(start, O(2));
            b.Emit(Opcode.ISLICELA, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), O(2), O(0), O(1));
            b.Ret();
            var vm = new DisVm(ws);
            var r = vm.Run(DisModule.Load(b.Build(0, f, 2 * w), ws), 100000, []);
            Assert.Equal(0, r.ExitCode);
            var dest = (DisArray)vm.Heap.Resolve(vm.Layout.ReadHandle(r.EntryFrame.Data, O(1)))!;
            int baseOff = start * 4;
            Assert.Equal((byte)0x11, dest.Data[baseOff]);
            Assert.Equal((byte)0x22, dest.Data[baseOff + 4]);
            if (start == 2)
            {
                Assert.Equal((byte)0, dest.Data[0]);
                Assert.Equal((byte)0, dest.Data[4]);
            }
        }
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Long_case_zero_entry_table_has_no_extra_iteration(WordSize ws)
    {
        int w = (int)ws / 8;
        var b = new TestModuleBuilder(ws);
        b.AddType(3 * w);
        int f = b.AddFrameType(4);
        b.Emit(Opcode.ICASEL, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AMP), b.LocalOffset(0), 0);
        b.Ret();
        b.AddDefW(1, 2 * w); // default pc = 1
        var m = DisModule.Load(b.Build(0, f, 3 * w), ws);
        var r = new DisVm(ws).Run(m, 100000, []);
        Assert.Equal(0, r.ExitCode);
    }

    private static int EvalStringCase(WordSize ws, string input, Action<TestModuleBuilder, int> setup,
        int dataWords, int inputOffset)
    {
        int w = (int)ws / 8;
        var b = new TestModuleBuilder(ws);
        b.AddType(dataWords * w);
        setup(b, w);
        b.AddDefS(input, inputOffset);
        int f = b.AddFrameType(4);
        int O(int i) => b.LocalOffset(i);
        b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), inputOffset, O(0));
        b.Emit(Opcode.ICASEC, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AMP), O(0), 0);
        b.Ret();
        b.MovwImm(1, O(1));
        b.Ret();
        var vm = new DisVm(ws);
        var m = DisModule.Load(b.Build(0, f, dataWords * w), ws);
        var r = vm.Run(m, 100000, []);
        Assert.Equal(0, r.ExitCode);
        return vm.Layout.ReadWord(r.EntryFrame.Data, O(1));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void String_case_multi_entry_arithmetic_and_handle_zero(WordSize ws)
    {
        int w = (int)ws / 8;
        int Eval(string input) => EvalStringCase(ws, input, (b, w) =>
        {
            b.AddDefW(2, 0);
            b.AddDefS("a", w); // handle 0
            b.AddDefW(-1, 2 * w);
            b.AddDefW(3, 3 * w);
            b.AddDefS("b", 4 * w); // handle 1
            b.AddDefW(-1, 5 * w);
            b.AddDefW(3, 6 * w);
            b.AddDefW(2, 7 * w);
        }, 12, 8 * w);
        Assert.Equal(1, Eval("a"));
        Assert.Equal(1, Eval("b"));
        Assert.Equal(0, Eval("c"));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void String_case_nil_lower_bound_matches_empty_string(WordSize ws)
    {
        int w = (int)ws / 8;
        var b = new TestModuleBuilder(ws);
        b.AddType(6 * w);
        b.AddDefW(1, 0);
        b.AddDefW(-1, w);
        b.AddDefW(-1, 2 * w);
        b.AddDefW(3, 3 * w);
        b.AddDefW(2, 4 * w); // default pc = Ret (2)
        int f = b.AddFrameType(4);
        int O(int i) => b.LocalOffset(i);
        b.MovwImm(-1, O(0));
        b.Emit(Opcode.ICASEC, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AMP), O(0), 0);
        b.Ret();
        b.MovwImm(1, O(1));
        b.Ret();
        var vm = new DisVm(ws);
        var r = vm.Run(DisModule.Load(b.Build(0, f, 6 * w), ws), 100000, []);
        Assert.Equal(0, r.ExitCode);
        Assert.Equal(1, vm.Layout.ReadWord(r.EntryFrame.Data, O(1)));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void String_case_upper_bound_handle_zero_is_a_range(WordSize ws)
    {
        int w = (int)ws / 8;
        int Eval()
        {
            var b = new TestModuleBuilder(ws);
            b.AddType(8 * w);
            b.AddDefS("b", 2 * w); // handle 0 = high
            b.AddDefS("a", w);     // handle 1 = low
            b.AddDefS("b", 5 * w); // handle 2 = input
            b.AddDefW(1, 0);
            b.AddDefW(3, 3 * w);
            b.AddDefW(2, 4 * w); // default pc = Ret (2)
            int f = b.AddFrameType(4);
            int O(int i) => b.LocalOffset(i);
            b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 5 * w, O(0));
            b.Emit(Opcode.ICASEC, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AMP), O(0), 0);
            b.Ret(); // pc 1
            b.MovwImm(1, O(1)); // pc 2
            b.Ret(); // pc 3
            var vm = new DisVm(ws);
            var r = vm.Run(DisModule.Load(b.Build(0, f, 8 * w), ws), 100000, []);
            Assert.Equal(0, r.ExitCode);
            return vm.Layout.ReadWord(r.EntryFrame.Data, O(1));
        }
        Assert.Equal(1, Eval());
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void String_case_zero_entry_table_has_no_extra_iteration(WordSize ws)
    {
        int w = (int)ws / 8;
        var b = new TestModuleBuilder(ws);
        b.AddType(2 * w);
        int f = b.AddFrameType(4);
        int O(int i) => b.LocalOffset(i);
        b.MovwImm(-1, O(0));
        b.Emit(Opcode.ICASEC, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AMP), O(0), 0);
        b.Ret();
        b.AddDefW(2, w); // default pc = Ret (2)
        var m = DisModule.Load(b.Build(0, f, 2 * w), ws);
        var r = new DisVm(ws).Run(m, 100000, []);
        Assert.Equal(0, r.ExitCode);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Exit_opcode_on_main_honors_EndWithLastProg(WordSize ws)
    {
        var b = new TestModuleBuilder(ws);
        int f = b.AddFrameType(2);
        int O0 = b.LocalOffset(0);
        b.Emit(Opcode.IEXIT, 0x3b);
        b.MovwImm(42, O0);
        b.Ret();
        var m = DisModule.Load(b.Build(0, f, 0), ws);
        foreach (bool endWithLast in new[] { false, true })
        {
            var vm = new DisVm(ws) { EndWithLastProg = endWithLast };
            var r = vm.Run(m, 1000, []);
            Assert.Equal(0, r.ExitCode);
            Assert.Equal(1, r.InstructionsExecuted);
            Assert.Equal(0, vm.Layout.ReadWord(r.EntryFrame.Data, O0));
        }
    }
}

public sealed class DisVmLinkAndSpawnGapTests
{
    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Module_return_restores_caller_module(WordSize ws)
    {
        int w = (int)ws / 8;
        const int sig = 0x13579bdf;
        var tb = new TestModuleBuilder(ws);
        tb.AddType(w, 0x80);
        int tf = tb.AddFrameType(2);
        tb.Ret();
        tb.AddExternalLink(0, tf, sig, "run");
        var target = DisModule.Load(tb.Build(0, tf, w), ws);
        var cb = new TestModuleBuilder(ws);
        cb.AddType(w, 0x80);
        cb.AddDefS("Target", 0);
        int cf = cb.AddFrameType(4);
        cb.AddLinkageWithSignatures(("run", sig));
        int C(int i) => cb.LocalOffset(i);
        cb.Iload(0, 0, C(0));
        cb.Mframe(C(0), 0, C(1));
        cb.Mcall(C(1), 0, C(0));
        cb.Ret();
        var caller = DisModule.Load(cb.Build(0, cf, w), ws);
        var vm = new DisVm(ws);
        vm.RegisterModule("Target", target);
        var r = vm.Run(caller, 100000, []);
        Assert.Equal(0, r.ExitCode);
        var modField = typeof(DisVm).GetField("_module", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Assert.Same(caller, modField.GetValue(vm));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Return_to_missing_caller_frame_errors(WordSize ws)
    {
        var b = new TestModuleBuilder(ws);
        int f = b.AddFrameType(2);
        b.Ret();
        var m = DisModule.Load(b.Build(0, f, 0), ws);
        var vm = new DisVm(ws);
        vm.Run(m, 1000, []);
        var frame = vm.CurrentFrame!;
        typeof(DisFrame).GetProperty("SavedFp", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(frame, 12345);
        var execute = typeof(DisVm).GetMethod("Execute", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var inst = new DisInstruction { Index = 0, FileOffset = 0, Op = (byte)Opcode.IRET, Add = 0x3b };
        var tie = Assert.Throws<TargetInvocationException>(() => execute.Invoke(vm, [inst]));
        var ex = Assert.IsType<DisRuntimeException>(tie.InnerException);
        Assert.Equal("RET to missing frame", ex.Message);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Imspawn_unloaded_negative_and_process_registration(WordSize ws)
    {
        int w = (int)ws / 8;
        // Unloaded module reference.
        var ub = new TestModuleBuilder(ws);
        ub.AddType(w, 0x80);
        ub.AddDefS("Target", 0);
        int uf = ub.AddFrameType(4);
        int U(int i) => ub.LocalOffset(i);
        ub.Emit(Opcode.ISELF, (3 << 3) | VmOp.AFP, U(0));
        ub.Emit(Opcode.IMSPAWN, VmOp.Add(VmOp.AXIMM, VmOp.AFP, 3), 0, U(0));
        ub.Ret();
        var uex = Assert.Throws<DisRuntimeException>(() =>
            new DisVm(ws).Run(DisModule.Load(ub.Build(0, uf, w), ws), 100000, []));
        Assert.Equal("IMSPAWN bad link index", uex.Message);

        var tb = new TestModuleBuilder(ws);
        tb.AddType(w, 0x80);
        int tf = tb.AddFrameType(2);
        tb.Ret();
        tb.AddExternalLink(0, tf, 0, "run");
        var target = DisModule.Load(tb.Build(0, tf, w), ws);

        TestModuleBuilder Caller(int linkIndex)
        {
            var c = new TestModuleBuilder(ws);
            c.AddType(w, 0x80);
            c.AddDefS("Target", 0);
            int f = c.AddFrameType(4);
            c.AddLinkage("run");
            int C(int i) => c.LocalOffset(i);
            c.Iload(0, 0, C(0));
            c.Emit(Opcode.IMSPAWN, VmOp.Add(VmOp.AXIMM, VmOp.AFP, 3), linkIndex, C(0));
            c.Ret();
            return c;
        }
        var bvm = new DisVm(ws) { EndWithLastProg = true };
        bvm.RegisterModule("Target", target);
        var bad = Caller(-1);
        var bex = Assert.Throws<DisRuntimeException>(() =>
            bvm.Run(DisModule.Load(bad.Build(0, 1, w), ws), 100000, []));
        Assert.Equal("IMSPAWN bad link index", bex.Message);

        var vm = new DisVm(ws) { EndWithLastProg = true };
        vm.RegisterModule("Target", target);
        var ok = Caller(0);
        var r = vm.Run(DisModule.Load(ok.Build(0, 1, w), ws), 100000, []);
        Assert.Equal(0, r.ExitCode);
        var procs = (IList)typeof(DisVm).GetField("_processes",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(vm)!;
        Assert.Equal(2, procs.Count);
    }
}
