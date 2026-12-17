using System.Reflection;
using DisVM;

namespace DisVM.Tests;

public sealed class DisVmOpcodeAndLinkCoverageTests
{
    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Wrong_type_operand_error_messages(WordSize ws)
    {
        int w = (int)ws / 8;
        // List operand error (string handle 0).
        var lb = new TestModuleBuilder(ws);
        lb.AddType(w, 0x80);
        lb.AddDefS("s", 0);
        int lf = lb.AddFrameType(4);
        int LO(int i) => lb.LocalOffset(i);
        lb.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, LO(0));
        lb.Emit(Opcode.IHEADB, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), LO(0), LO(1));
        lb.Ret();
        var lex = Assert.Throws<DisRuntimeException>(() =>
            new DisVm(ws).Run(DisModule.Load(lb.Build(0, lf, w), ws)));
        Assert.Equal("list operand is not a list (handle 0, DisString, pc 1, Test)", lex.Message);

        // Array handle 0 used where a string is required.
        TestModuleBuilder ArrayModule(out int frame, out int LoadOffset)
        {
            var b = new TestModuleBuilder(ws);
            b.AddType(w, 0x80);
            int byteType = b.AddType(1);
            b.AddDefA(byteType, 1, 0);
            frame = b.AddFrameType(6);
            int O(int i) => b.LocalOffset(i);
            b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, O(0));
            LoadOffset = O(0);
            return b;
        }
        var sb = ArrayModule(out int sf, out int s0);
        sb.Emit(Opcode.ICVTCA, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), s0, sb.LocalOffset(1));
        sb.Ret();
        var sex = Assert.Throws<DisRuntimeException>(() =>
            new DisVm(ws).Run(DisModule.Load(sb.Build(0, sf, w), ws)));
        Assert.Equal("string operand is not a string (handle 0, DisArray)", sex.Message);

        var ib = ArrayModule(out int ibf, out int i0);
        ib.MovwImm(0, ib.LocalOffset(1));
        ib.Emit(Opcode.IINDC, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), ib.LocalOffset(1), i0, ib.LocalOffset(2));
        ib.Ret();
        var iex = Assert.Throws<DisRuntimeException>(() =>
            new DisVm(ws).Run(DisModule.Load(ib.Build(0, ibf, w), ws)));
        Assert.Equal("INDC source is not a string", iex.Message);

        var nsb = ArrayModule(out int nsf, out int ns0);
        nsb.MovwImm('A', nsb.LocalOffset(1));
        nsb.MovwImm(0, nsb.LocalOffset(2));
        nsb.Emit(Opcode.IINSC, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), nsb.LocalOffset(2), nsb.LocalOffset(1), ns0);
        nsb.Ret();
        var nsex = Assert.Throws<DisRuntimeException>(() =>
            new DisVm(ws).Run(DisModule.Load(nsb.Build(0, nsf, w), ws)));
        Assert.Equal("INSC destination is not a string", nsex.Message);

        // Index source not an array (string handle 0).
        var xb = new TestModuleBuilder(ws);
        xb.AddType(w, 0x80);
        xb.AddDefS("s", 0);
        int xf = xb.AddFrameType(4);
        int XO(int i) => xb.LocalOffset(i);
        xb.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, XO(0));
        xb.Emit(Opcode.IINDW, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), XO(0), XO(1));
        xb.Ret();
        var xex = Assert.Throws<DisRuntimeException>(() =>
            new DisVm(ws).Run(DisModule.Load(xb.Build(0, xf, w), ws)));
        Assert.Equal("index source is not an array", xex.Message);

        var cb = new TestModuleBuilder(ws);
        cb.AddType(w, 0x80);
        cb.AddDefS("s", 0);
        int cf = cb.AddFrameType(4);
        int CO(int i) => cb.LocalOffset(i);
        cb.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, CO(0));
        cb.Emit(Opcode.ICVTAC, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), CO(0), CO(1));
        cb.Ret();
        var cex = Assert.Throws<DisRuntimeException>(() =>
            new DisVm(ws).Run(DisModule.Load(cb.Build(0, cf, w), ws)));
        Assert.Equal("CVTAC source is not an array", cex.Message);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Raw_list_head_tail_bounds_and_messages(WordSize ws)
    {
        int w = (int)ws / 8;
        // HEADP on a raw list reads the handle from the first raw word.
        var rb = new TestModuleBuilder(ws);
        rb.AddType(w, 0x80);
        rb.AddDefS("s", 0);
        int rf = rb.AddFrameType(6);
        int R(int i) => rb.LocalOffset(i);
        rb.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, R(0)); // handle 0 word
        rb.MovwImm(-1, R(1));
        rb.Emit(Opcode.ICONSM, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), w, R(0), R(1));
        rb.Emit(Opcode.IHEADP, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), R(1), R(2));
        rb.Ret();
        var rvm = new DisVm(ws);
        var rr = rvm.Run(DisModule.Load(rb.Build(0, rf, w), ws), 100000);
        Assert.Equal(0, rr.ExitCode);
        Assert.Equal(0, rvm.Layout.ReadHandle(rr.EntryFrame.Data, R(2)));

        // CONSP nil head gives a pointer list whose HEADP is -1; stale pointer throws.
        var pb = new TestModuleBuilder(ws);
        int pf = pb.AddFrameType(4);
        int P(int i) => pb.LocalOffset(i);
        pb.MovwImm(-1, P(0)); pb.MovwImm(-1, P(1));
        pb.Emit(Opcode.ICONSP, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), P(0), P(1));
        pb.Emit(Opcode.IHEADP, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), P(1), P(2));
        pb.Ret();
        var pvm = new DisVm(ws);
        var pr = pvm.Run(DisModule.Load(pb.Build(0, pf, 0), ws), 100000);
        Assert.Equal(0, pr.ExitCode);
        Assert.Equal(-1, pvm.Layout.ReadHandle(pr.EntryFrame.Data, P(2)));

        var stale = new TestModuleBuilder(ws);
        int stf = stale.AddFrameType(4);
        int S(int i) => stale.LocalOffset(i);
        stale.MovwImm(999, S(0)); stale.MovwImm(-1, S(1));
        stale.Emit(Opcode.ICONSP, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), S(0), S(1));
        stale.Ret();
        var stex = Assert.Throws<DisRuntimeException>(() =>
            new DisVm(ws).Run(DisModule.Load(stale.Build(0, stf, 0), ws)));
        Assert.Equal("CONSP stale pointer", stex.Message);

        // HEADM zero length succeeds; negative and overlong error; CONSM invalid head.
        var hb = new TestModuleBuilder(ws);
        int hf = hb.AddFrameType(6);
        int H(int i) => hb.LocalOffset(i);
        hb.MovwImm(1, H(0)); hb.MovwImm(-1, H(1));
        hb.Emit(Opcode.ICONSM, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), w, H(0), H(1));
        hb.Emit(Opcode.IHEADM, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 0, H(1), H(2));
        hb.Emit(Opcode.IHEADMP, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 0, H(1), H(3));
        hb.Ret();
        // Add a size-1 type 0 and size-8 type 1 after data type? data type0 is w.
        // Use a new module for HEADMP types below; HEADM zero here uses module data type0 size w? Not valid; use type1 below instead.
        pvm = new DisVm(ws);
        // Build separate module with extra types for HEADMP equality/smaller/larger.
        var mb = new TestModuleBuilder(ws);
        mb.AddType(w, 0x80);
        mb.AddDefS("s", 0);
        int smallType = mb.AddType(1);
        int bigType = mb.AddType(2 * w);
        int mf = mb.AddFrameType(6);
        int M(int i) => mb.LocalOffset(i);
        mb.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, M(0));
        mb.MovwImm(-1, M(1));
        mb.Emit(Opcode.ICONSM, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), w, M(0), M(1));
        mb.Emit(Opcode.IHEADM, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 0, M(1), M(2));
        mb.Emit(Opcode.IHEADMP, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), smallType, M(1), M(3));
        mb.Ret();
        var mvm = new DisVm(ws);
        var mr = mvm.Run(DisModule.Load(mb.Build(0, mf, w), ws), 100000);
        Assert.Equal(0, mr.ExitCode);

        foreach (var (n, msg) in new[] { (-1, "HEADM of non-raw head"), (w + 1, "HEADM of non-raw head") })
        {
            var eb = new TestModuleBuilder(ws); int ef = eb.AddFrameType(4);
            int EO(int i) => eb.LocalOffset(i);
            eb.MovwImm(1, EO(0)); eb.MovwImm(-1, EO(1));
            eb.Emit(Opcode.ICONSM, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), w, EO(0), EO(1));
            eb.Emit(Opcode.IHEADM, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), n, EO(1), EO(2));
            eb.Ret();
            var ex = Assert.Throws<DisRuntimeException>(() =>
                new DisVm(ws).Run(DisModule.Load(eb.Build(0, ef, 0), ws)));
            Assert.Equal(msg, ex.Message);
        }
        {
            var eb = new TestModuleBuilder(ws); int ef = eb.AddFrameType(4);
            int EO(int i) => eb.LocalOffset(i);
            eb.MovwImm(1, EO(0)); eb.MovwImm(-1, EO(1));
            eb.Emit(Opcode.ICONSM, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 100, EO(0), EO(1));
            eb.Ret();
            var ex = Assert.Throws<DisRuntimeException>(() =>
                new DisVm(ws).Run(DisModule.Load(eb.Build(0, ef, 0), ws)));
            Assert.Equal("CONSM of invalid head", ex.Message);
        }
        // HEADMP larger-than-head type error.
        {
            var eb = new TestModuleBuilder(ws); eb.AddType(w, 0x80); eb.AddDefS("s", 0);
            int big = eb.AddType(2 * w); int ef = eb.AddFrameType(4);
            int EO(int i) => eb.LocalOffset(i);
            eb.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, EO(0));
            eb.MovwImm(-1, EO(1));
            eb.Emit(Opcode.ICONSM, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), w, EO(0), EO(1));
            eb.Emit(Opcode.IHEADMP, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), big, EO(1), EO(2));
            eb.Ret();
            var ex = Assert.Throws<DisRuntimeException>(() =>
                new DisVm(ws).Run(DisModule.Load(eb.Build(0, ef, w), ws)));
            Assert.Equal("HEADMP of non-raw head", ex.Message);
        }
        // Unknown type errors for HEADMP/CONSMP and CONSMP exact-fit / overflow.
        foreach (var op in new[] { Opcode.IHEADMP, Opcode.ICONSMP })
        {
            var eb = new TestModuleBuilder(ws); int ef = eb.AddFrameType(4);
            int EO(int i) => eb.LocalOffset(i);
            eb.MovwImm(-1, EO(0));
            eb.Emit(op, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 99, EO(0), EO(1));
            eb.Ret();
            var ex = Assert.Throws<DisRuntimeException>(() =>
                new DisVm(ws).Run(DisModule.Load(eb.Build(0, ef, 0), ws)));
            Assert.Contains(op == Opcode.IHEADMP ? "HEADMP unknown type 99" : "CONSMP unknown type 99", ex.Message);
        }
        {
            // CONSMP exact fit and overflow.
            var eb = new TestModuleBuilder(ws); eb.AddType(2 * w);
            int ef = eb.AddFrameType(2);
            int EO(int i) => eb.LocalOffset(i);
            eb.Emit(Opcode.ICONSMP, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 0, EO(1), EO(0));
            // source last local is exact fit for size w? type0 is 2*w, so use overflow; exact-fit module separately below.
            eb.Ret();
            var ex = Assert.Throws<DisRuntimeException>(() =>
                new DisVm(ws).Run(DisModule.Load(eb.Build(0, ef, 0), ws)));
            Assert.Equal("CONSMP of invalid head", ex.Message);
        }
        {
            var eb = new TestModuleBuilder(ws); eb.AddType(w);
            int ef = eb.AddFrameType(1);
            int EO(int i) => eb.LocalOffset(i);
            eb.Emit(Opcode.ICONSMP, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 0, EO(0), EO(0));
            eb.Ret();
            Assert.Equal(0, new DisVm(ws).Run(DisModule.Load(eb.Build(0, ef, 0), ws), 100000).ExitCode);
        }
        // HEADMP unknown type 99 on non-raw nil list still type-checks first.
        var ub = new TestModuleBuilder(ws); int uf = ub.AddFrameType(3);
        int UO(int i) => ub.LocalOffset(i);
        ub.MovwImm(-1, UO(0));
        ub.Emit(Opcode.IHEADMP, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 99, UO(0), UO(1));
        ub.Ret();
        Assert.Equal("HEADMP unknown type 99", Assert.Throws<DisRuntimeException>(() =>
            new DisVm(ws).Run(DisModule.Load(ub.Build(0, uf, 0), ws))).Message);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Addressing_mode_errors_and_branch_without_target(WordSize ws)
    {
        foreach (int mode in new[] { 3, 6, 7 })
        {
            var b = new TestModuleBuilder(ws);
            int f = b.AddFrameType(2);
            b.Emit(Opcode.IMOVW, (mode << 3) | VmOp.AFP, b.LocalOffset(0));
            b.Ret();
            var ex = Assert.Throws<DisRuntimeException>(() =>
                new DisVm(ws).Run(DisModule.Load(b.Build(0, f, 0), ws)));
            Assert.Equal($"unsupported source mode {mode}", ex.Message);
        }
        {
            var b = new TestModuleBuilder(ws);
            int f = b.AddFrameType(2);
            b.Emit(Opcode.IMOVW, VmOp.Add(VmOp.AXNON, VmOp.AIMM, VmOp.AIMM), 5, 0);
            b.Ret();
            var ex = Assert.Throws<DisRuntimeException>(() =>
                new DisVm(ws).Run(DisModule.Load(b.Build(0, f, 0), ws)));
            Assert.Equal("immediate destination is a branch target", ex.Message);
        }
        foreach (int mode in new[] { 3, 6, 7 })
        {
            var b = new TestModuleBuilder(ws);
            int f = b.AddFrameType(2);
            b.Emit(Opcode.IMOVW, VmOp.Add(VmOp.AXNON, VmOp.AIMM, mode), 5);
            b.Ret();
            var ex = Assert.Throws<DisRuntimeException>(() =>
                new DisVm(ws).Run(DisModule.Load(b.Build(0, f, 0), ws)));
            Assert.Equal($"unsupported destination mode {mode}", ex.Message);
        }
        {
            var b = new TestModuleBuilder(ws);
            int f = b.AddFrameType(2);
            b.Emit(Opcode.IJMP, VmOp.Add(VmOp.AXNON, 3, 3));
            var ex = Assert.Throws<DisRuntimeException>(() =>
                new DisVm(ws).Run(DisModule.Load(b.Build(0, f, 0), ws)));
            Assert.Equal("branch without target", ex.Message);
        }
        {
            var vm = new DisVm(ws);
            var prop = typeof(DisVm).GetProperty("FrameData", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var tie = Assert.Throws<TargetInvocationException>(() => prop.GetValue(vm));
            var inner = Assert.IsType<DisRuntimeException>(tie.InnerException);
            Assert.Equal("no current frame", inner.Message);
        }
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Move_memory_and_array_string_slice_boundaries(WordSize ws)
    {
        int w = (int)ws / 8;
        // IMOVM exact fit source last local to earlier local.
        var b = new TestModuleBuilder(ws);
        int f = b.AddFrameType(2);
        int O(int i) => b.LocalOffset(i);
        b.MovwImm(0x1234, O(1));
        b.Emit(Opcode.IMOVM, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), w, O(1), O(0));
        b.Ret();
        var vm = new DisVm(ws);
        var r = vm.Run(DisModule.Load(b.Build(0, f, 0), ws));
        Assert.Equal(0x1234, vm.Layout.ReadWord(r.EntryFrame.Data, O(0)));
        // destination exact fit.
        var b2 = new TestModuleBuilder(ws); int f2 = b2.AddFrameType(2);
        int O2(int i) => b2.LocalOffset(i);
        b2.MovwImm(0x4321, O2(0));
        b2.Emit(Opcode.IMOVM, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), w, O2(0), O2(1));
        b2.Ret();
        var vm2 = new DisVm(ws);
        var r2 = vm2.Run(DisModule.Load(b2.Build(0, f2, 0), ws));
        Assert.Equal(0x4321, vm2.Layout.ReadWord(r2.EntryFrame.Data, O2(1)));
        // source overflow only while destination MP fits.
        var b3 = new TestModuleBuilder(ws); b3.AddType(4 * w);
        int f3 = b3.AddFrameType(2);
        int O3(int i) => b3.LocalOffset(i);
        b3.Emit(Opcode.IMOVM, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AMP), 2 * w, O3(1), 0);
        b3.Ret();
        var ex3 = Assert.Throws<DisRuntimeException>(() =>
            new DisVm(ws).Run(DisModule.Load(b3.Build(0, f3, 4 * w), ws)));
        Assert.Equal("MOVM out of bounds", ex3.Message);
        // destination overflow only while source MP fits.
        var b4 = new TestModuleBuilder(ws); b4.AddType(4 * w);
        int f4 = b4.AddFrameType(2);
        int O4(int i) => b4.LocalOffset(i);
        b4.Emit(Opcode.IMOVM, VmOp.Add(VmOp.AXIMM, VmOp.AMP, VmOp.AFP), 2 * w, 0, O4(1));
        b4.Ret();
        var ex4 = Assert.Throws<DisRuntimeException>(() =>
            new DisVm(ws).Run(DisModule.Load(b4.Build(0, f4, 4 * w), ws)));
        Assert.Equal("MOVM out of bounds", ex4.Message);

        // IMOVMP exact source/dest fit using type size w.
        var m1 = new TestModuleBuilder(ws); m1.AddType(4 * w); int wt = m1.AddType(w);
        int mf1 = m1.AddFrameType(2);
        int M1(int i) => m1.LocalOffset(i);
        m1.MovwImm(77, M1(1));
        m1.Emit(Opcode.IMOVMP, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), wt, M1(1), M1(0));
        m1.Ret();
        var mv = new DisVm(ws);
        var mr = mv.Run(DisModule.Load(m1.Build(0, mf1, 4 * w), ws));
        Assert.Equal(77, mv.Layout.ReadWord(mr.EntryFrame.Data, M1(0)));
        var m2 = new TestModuleBuilder(ws); m2.AddType(4 * w); int wt2 = m2.AddType(w);
        int mf2 = m2.AddFrameType(2);
        int M2(int i) => m2.LocalOffset(i);
        m2.MovwImm(88, M2(0));
        m2.Emit(Opcode.IMOVMP, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), wt2, M2(0), M2(1));
        m2.Ret();
        var mv2 = new DisVm(ws);
        var mr2 = mv2.Run(DisModule.Load(m2.Build(0, mf2, 4 * w), ws));
        Assert.Equal(88, mv2.Layout.ReadWord(mr2.EntryFrame.Data, M2(1)));
        // overflow to either side.
        var m3 = new TestModuleBuilder(ws); m3.AddType(4 * w); int bigT = m3.AddType(2 * w);
        int mf3 = m3.AddFrameType(2);
        int M3(int i) => m3.LocalOffset(i);
        m3.Emit(Opcode.IMOVMP, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), bigT, M3(1), M3(0));
        m3.Ret();
        Assert.Equal("MOVMP out of bounds", Assert.Throws<DisRuntimeException>(() =>
            new DisVm(ws).Run(DisModule.Load(m3.Build(0, mf3, 4 * w), ws))).Message);
        // Replace placeholder above properly using AMP source.
        var m4b = new TestModuleBuilder(ws); m4b.AddType(4 * w); int bigT3 = m4b.AddType(2 * w);
        int mf4b = m4b.AddFrameType(2);
        int N4(int i) => m4b.LocalOffset(i);
        m4b.Emit(Opcode.IMOVMP, VmOp.Add(VmOp.AXIMM, VmOp.AMP, VmOp.AFP), bigT3, 0, N4(1));
        m4b.Ret();
        Assert.Equal("MOVMP out of bounds", Assert.Throws<DisRuntimeException>(() =>
            new DisVm(ws).Run(DisModule.Load(m4b.Build(0, mf4b, 4 * w), ws))).Message);
    }
}
