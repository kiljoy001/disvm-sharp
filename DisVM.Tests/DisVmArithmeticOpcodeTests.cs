using DisVM;

namespace DisVM.Tests;

public sealed class DisVmArithmeticOpcodeTests
{
    private static int RunIntModule(WordSize ws, Action<TestModuleBuilder> body, int locals, Func<TestModuleBuilder, int, int>? data = null,
        int dataSize = 0)
    {
        var b = new TestModuleBuilder(ws);
        if (dataSize > 0) b.AddType(dataSize);
        int frame = b.AddFrameType(locals);
        data?.Invoke(b, dataSize);
        body(b);
        b.Ret();
        var result = VmOp.Run(b, frame, dataSize, ws);
        Assert.Equal(0, result.ExitCode);
        return result.FrameDataOffsetForTest(locals);
    }

    private static int ReadW(WordSize ws, DisExecutionResult r, int localIndex)
        => new WordLayout(ws).ReadWord(r.EntryFrame.Data, new TestModuleBuilder(ws).LocalOffset(localIndex));

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Word_arithmetic_logic_shift_and_comparisons(WordSize ws)
    {
        int L(int i) => new TestModuleBuilder(ws).LocalOffset(i);
        int Run(Action<TestModuleBuilder> body, int locals = 4)
        {
            var b = new TestModuleBuilder(ws);
            int frame = b.AddFrameType(locals);
            body(b); b.Ret();
            var r = VmOp.Run(b, frame, 0, ws);
            Assert.Equal(0, r.ExitCode);
            return 0;
        }
        int EvalWord(Opcode op, int a, int c)
        {
            var bb = new TestModuleBuilder(ws);
            int frame = bb.AddFrameType(4);
            bb.MovwImm(a, L(0)); bb.MovwImm(c, L(1));
            VmOp.MidSrcDst(bb, op, VmOp.AXINF, L(0), VmOp.AFP, L(1), VmOp.AFP, L(2));
            bb.Ret();
            var r = VmOp.Run(bb, frame, 0, ws);
            Assert.Equal(0, r.ExitCode);
            return new WordLayout(ws).ReadWord(r.EntryFrame.Data, L(2));
        }

        Assert.Equal(42, EvalWord(Opcode.IADDW, 40, 2));
        Assert.Equal(38, EvalWord(Opcode.ISUBW, 40, 2));
        Assert.Equal(80, EvalWord(Opcode.IMULW, 40, 2));
        Assert.Equal(20, EvalWord(Opcode.IDIVW, 40, 2));
        Assert.Equal(1, EvalWord(Opcode.IMODW, 41, 2));
        Assert.Equal(10, EvalWord(Opcode.IANDW, 0x0f, 0x0a));
        Assert.Equal(0x0f, EvalWord(Opcode.IORW, 0x05, 0x0a));
        Assert.Equal(0x05, EvalWord(Opcode.IXORW, 0x0f, 0x0a));
        Assert.Equal(8, EvalWord(Opcode.ISHLW, 1, 3));
        Assert.Equal(-4, EvalWord(Opcode.ISHRW, -8, 1));
        Assert.Equal(unchecked((int)0x7ffffff8), EvalWord(Opcode.ILSRW, -16, 1));
        Assert.Equal(2, EvalWord(Opcode.ISHLW, 1, 33)); // masked to 1
        Assert.Equal(-4, EvalWord(Opcode.ISHRW, -8, 33));
        Assert.Equal(unchecked((int)0x7ffffff8), EvalWord(Opcode.ILSRW, -16, 33));
        // MinValue / -1 wraparound and Mod -> 0 (built from module data since the immediate is 30-bit).
        int wb = (int)ws / 8;
        int EvalWordData(Opcode op, int a, int c)
        {
            var d = new TestModuleBuilder(ws); d.AddType(wb); d.AddDefW(a, 0); int frame = d.AddFrameType(4);
            d.MovwMpToFp(0, L(0)); d.MovwImm(c, L(1));
            VmOp.MidSrcDst(d, op, VmOp.AXINF, L(0), VmOp.AFP, L(1), VmOp.AFP, L(2));
            d.Ret();
            var r = VmOp.Run(d, frame, wb, ws);
            Assert.Equal(0, r.ExitCode);
            return new WordLayout(ws).ReadWord(r.EntryFrame.Data, L(2));
        }
        Assert.Equal(int.MinValue, EvalWordData(Opcode.IDIVW, int.MinValue, -1));
        Assert.Equal(0, EvalWordData(Opcode.IMODW, int.MinValue, -1));
        Assert.Equal(-40, EvalWordData(Opcode.IDIVW, 40, -1));
        Assert.Equal(int.MinValue / 3, EvalWordData(Opcode.IDIVW, int.MinValue, 3));
        Assert.Equal(int.MinValue % 3, EvalWordData(Opcode.IMODW, int.MinValue, 3));
        // Immediate source mode.
        Run(b => { b.MovwImm(10, L(0)); b.Emit(Opcode.IADDW, VmOp.Add(VmOp.AXINF, VmOp.AIMM, VmOp.AFP), L(0), 5, L(1)); });
        // Verify that run's result separately.
        {
            var bb = new TestModuleBuilder(ws); int frame = bb.AddFrameType(2);
            bb.MovwImm(10, L(0)); bb.Emit(Opcode.IADDW, VmOp.Add(VmOp.AXINF, VmOp.AIMM, VmOp.AFP), L(0), 5, L(1)); bb.Ret();
            var rr = VmOp.Run(bb, frame, 0, ws);
            Assert.Equal(15, new WordLayout(ws).ReadWord(rr.EntryFrame.Data, L(1)));
        }
        // Immediate middle operand.
        {
            var bb = new TestModuleBuilder(ws); int frame = bb.AddFrameType(2);
            bb.MovwImm(7, L(1)); bb.Emit(Opcode.IADDW, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 5, L(1), L(0)); bb.Ret();
            var rr = VmOp.Run(bb, frame, 0, ws);
            Assert.Equal(12, new WordLayout(ws).ReadWord(rr.EntryFrame.Data, L(0)));
        }

        int BranchWord(Opcode op, int src, int mid)
        {
            var bb = new TestModuleBuilder(ws); int frame = bb.AddFrameType(3);
            bb.MovwImm(0, L(2)); // result 0
            bb.MovwImm(src, L(0));
            VmOp.BranchImm(bb, op, mid, L(0), 4); // true skips Ret? layout adjust below
            // rebuild with explicit indices
            var m = new TestModuleBuilder(ws); int f2 = m.AddFrameType(3);
            m.MovwImm(0, L(2));                       // 0
            m.MovwImm(src, L(0));                     // 1
            VmOp.BranchImm(m, op, mid, L(0), 5);      // 2 true -> 5
            m.Ret();                                  // 3? need result at 5 set1 then Ret
            // redo indices: 0 result,1 src,2 branch,3 mov1,4 ret,5 ret? Better:
            var n = new TestModuleBuilder(ws); int f3 = n.AddFrameType(3);
            n.MovwImm(0, L(2));                       // 0
            n.MovwImm(src, L(0));                     // 1
            VmOp.BranchImm(n, op, mid, L(0), 4);      // 2 true -> 4
            n.Ret();                                  // 3 false return result0
            n.MovwImm(1, L(2));                       // 4
            n.Ret();                                  // 5
            var rr = VmOp.Run(n, f3, 0, ws);
            return new WordLayout(ws).ReadWord(rr.EntryFrame.Data, L(2));
        }
        foreach (var (op, a, c, ex) in new[]
        {
            (Opcode.IBEQW, 5, 5, 1), (Opcode.IBEQW, 5, 6, 0),
            (Opcode.IBNEW, 5, 6, 1), (Opcode.IBNEW, 5, 5, 0),
            (Opcode.IBLTW, 4, 5, 1), (Opcode.IBLTW, 5, 5, 0), (Opcode.IBLTW, 6, 5, 0),
            (Opcode.IBLEW, 5, 5, 1), (Opcode.IBLEW, 6, 5, 0),
            (Opcode.IBGTW, 6, 5, 1), (Opcode.IBGTW, 5, 5, 0),
            (Opcode.IBGEW, 5, 5, 1), (Opcode.IBGEW, 4, 5, 0),
        })
            Assert.Equal(ex, BranchWord(op, a, c));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Byte_operations_and_comparisons(WordSize ws)
    {
        int L(int i) => new TestModuleBuilder(ws).LocalOffset(i);
        byte EvalByte(Opcode op, byte a, byte c)
        {
            var b = new TestModuleBuilder(ws); int frame = b.AddFrameType(3);
            b.MovwImm(a, L(0)); b.MovwImm(c, L(1));
            b.Emit(op, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), L(0), L(1), L(2));
            b.Ret();
            var r = VmOp.Run(b, frame, 0, ws);
            return r.EntryFrame.Data[L(2)];
        }
        Assert.Equal(unchecked((byte)250), EvalByte(Opcode.IADDB, 200, 50));
        Assert.Equal((byte)(200 - 50), EvalByte(Opcode.ISUBB, 200, 50));
        Assert.Equal(unchecked((byte)(20 * 13)), EvalByte(Opcode.IMULB, 20, 13));
        Assert.Equal((byte)(200 / 7), EvalByte(Opcode.IDIVB, 200, 7));
        Assert.Equal((byte)(200 % 7), EvalByte(Opcode.IMODB, 200, 7));
        Assert.Equal((byte)(0xf0 & 0xcc), EvalByte(Opcode.IANDB, 0xf0, 0xcc));
        Assert.Equal((byte)(0xf0 | 0x0c), EvalByte(Opcode.IORB, 0xf0, 0x0c));
        Assert.Equal((byte)(0xf0 ^ 0xcc), EvalByte(Opcode.IXORB, 0xf0, 0xcc));
        Assert.Equal((byte)(1 << 7), EvalByte(Opcode.ISHLB, 1, 7));
        Assert.Equal((byte)(0x80 >> 3), EvalByte(Opcode.ISHRB, 0x80, 3));
        Assert.Equal((byte)(0x80 >> 7), EvalByte(Opcode.ISHRB, 0x80, 15)); // count masked to 7

        int BranchByte(Opcode op, byte src, int mid)
        {
            var n = new TestModuleBuilder(ws); int f = n.AddFrameType(3);
            n.MovwImm(0, L(2)); n.MovwImm(src, L(0));
            n.Emit(op, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AIMM), mid, L(0), 4);
            n.Ret();
            n.MovwImm(1, L(2)); n.Ret();
            var r = VmOp.Run(n, f, 0, ws);
            return new WordLayout(ws).ReadWord(r.EntryFrame.Data, L(2));
        }
        foreach (var (op, s, m, ex) in new[]
        {
            (Opcode.IBEQB, (byte)5, 5, 1), (Opcode.IBEQB, (byte)5, 6, 0),
            (Opcode.IBNEB, (byte)5, 6, 1), (Opcode.IBNEB, (byte)5, 5, 0),
            (Opcode.IBLTB, (byte)4, 5, 1), (Opcode.IBLTB, (byte)5, 5, 0),
            (Opcode.IBLEB, (byte)5, 5, 1), (Opcode.IBLEB, (byte)6, 5, 0),
            (Opcode.IBGTB, (byte)6, 5, 1), (Opcode.IBGTB, (byte)5, 5, 0),
            (Opcode.IBGEB, (byte)5, 5, 1), (Opcode.IBGEB, (byte)4, 5, 0),
        }) Assert.Equal(ex, BranchByte(op, s, m));

        // Byte division by zero.
        var z = new TestModuleBuilder(ws); int fz = z.AddFrameType(3);
        z.MovwImm(5, L(0)); z.MovwImm(0, L(1)); z.Emit(Opcode.IDIVB, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), L(0), L(1), L(2)); z.Ret();
        var rz = VmOp.Run(z, fz, 0, ws);
        Assert.Equal("zero divide", rz.Status);
        var zm = new TestModuleBuilder(ws); int fm = zm.AddFrameType(3);
        zm.MovwImm(5, L(0)); zm.MovwImm(0, L(1)); zm.Emit(Opcode.IMODB, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), L(0), L(1), L(2)); zm.Ret();
        Assert.Equal("zero divide", VmOp.Run(zm, fm, 0, ws).Status);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Long_real_and_conversion_opcodes(WordSize ws)
    {
        int L(int i) => new TestModuleBuilder(ws).LocalOffset(i);
        long EvalLong(Opcode op, long a, long c)
        {
            var b = new TestModuleBuilder(ws); b.AddType(48); int frame = b.AddFrameType(12);
            b.AddDefL(a, 0); b.AddDefL(c, 8);
            // load longs via IMOVL from MP
            b.Emit(Opcode.IMOVL, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, L(0));
            b.Emit(Opcode.IMOVL, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 8, L(4));
            b.Emit(op, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), L(0), L(4), L(8));
            b.Ret();
            var r = VmOp.Run(b, frame, 48, ws);
            Assert.Equal(0, r.ExitCode);
            return new WordLayout(ws).ReadBig(r.EntryFrame.Data, L(8));
        }
        Assert.Equal(0x1_0000_0002L, EvalLong(Opcode.IADDL, 0x1_0000_0000L, 2));
        Assert.Equal(-2L, EvalLong(Opcode.ISUBL, 0L, 2));
        Assert.Equal(0x2_0000_0006L, EvalLong(Opcode.IMULL, 0x1_0000_0003L, 2));
        Assert.Equal(0x8000_0000L, EvalLong(Opcode.IDIVL, 0x1_0000_0000L, 2));
        Assert.Equal(3L, EvalLong(Opcode.IMODL, 0x1_0000_0003L, 0x4000_0000L));
        Assert.Equal(0x100000001L, EvalLong(Opcode.IANDL, 0x300000001L, 0x100000001L));
        Assert.Equal(0x300000001L, EvalLong(Opcode.IORL, 0x300000001L, 0x100000000L));
        Assert.Equal(0x200000001L, EvalLong(Opcode.IXORL, 0x300000001L, 0x100000000L));
        Assert.Equal(8L, EvalLong(Opcode.ISHLL, 1, 3));
        Assert.Equal(-4L, EvalLong(Opcode.ISHRL, -8, 1));
        Assert.Equal(0x7FFF_FFFF_FFFF_FFF8L, EvalLong(Opcode.ILSRL, -16, 1));
        Assert.Equal(2L, EvalLong(Opcode.ISHLL, 1, 65));
        Assert.Equal(long.MinValue, EvalLong(Opcode.IDIVL, long.MinValue, -1));
        Assert.Equal(0L, EvalLong(Opcode.IMODL, long.MinValue, -1));
        Assert.Equal(-40L, EvalLong(Opcode.IDIVL, 40, -1));
        Assert.Equal(long.MinValue / 3, EvalLong(Opcode.IDIVL, long.MinValue, 3));
        Assert.Equal(long.MinValue % 3, EvalLong(Opcode.IMODL, long.MinValue, 3));
        // Long division/mod zero.
        {
            var b = new TestModuleBuilder(ws); b.AddType(32); int frame = b.AddFrameType(12);
            b.AddDefL(5, 0); b.AddDefL(0, 8);
            b.Emit(Opcode.IMOVL, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, L(0));
            b.Emit(Opcode.IMOVL, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 8, L(4));
            b.Emit(Opcode.IDIVL, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), L(0), L(4), L(8)); b.Ret();
            Assert.Equal("zero divide", VmOp.Run(b, frame, 32, ws).Status);
        }
        {
            var b = new TestModuleBuilder(ws); b.AddType(32); int frame = b.AddFrameType(12);
            b.AddDefL(5, 0); b.AddDefL(0, 8);
            b.Emit(Opcode.IMOVL, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, L(0));
            b.Emit(Opcode.IMOVL, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 8, L(4));
            b.Emit(Opcode.IMODL, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), L(0), L(4), L(8)); b.Ret();
            Assert.Equal("zero divide", VmOp.Run(b, frame, 32, ws).Status);
        }
        // Long branch comparisons.
        int BranchLong(Opcode op, long src, long mid)
        {
            var m = new TestModuleBuilder(ws); m.AddType(32); int f = m.AddFrameType(8);
            m.AddDefL(src, 0); m.AddDefL(mid, 8);
            m.MovwImm(0, L(0));
            m.Emit(Opcode.IMOVL, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, L(2));
            m.Emit(Opcode.IMOVL, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 8, L(6));
            m.Emit(op, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AIMM), L(6), L(2), 5);
            m.Ret();
            m.MovwImm(1, L(0)); m.Ret();
            var rr = VmOp.Run(m, f, 32, ws);
            return new WordLayout(ws).ReadWord(rr.EntryFrame.Data, L(0));
        }
        foreach (var (op, a, c, ex) in new[]
        {
            (Opcode.IBEQL, 5L, 5L, 1), (Opcode.IBEQL, 5L, 6L, 0),
            (Opcode.IBNEL, 5L, 6L, 1), (Opcode.IBNEL, 5L, 5L, 0),
            (Opcode.IBLTL, 4L, 5L, 1), (Opcode.IBLTL, 5L, 5L, 0),
            (Opcode.IBLEL, 5L, 5L, 1), (Opcode.IBLEL, 6L, 5L, 0),
            (Opcode.IBGTL, 6L, 5L, 1), (Opcode.IBGTL, 5L, 5L, 0),
            (Opcode.IBGEL, 5L, 5L, 1), (Opcode.IBGEL, 4L, 5L, 0),
        }) Assert.Equal(ex, BranchLong(op, a, c));

        // Real operations and comparisons.
        double EvalReal(Opcode op, double a, double c)
        {
            var b = new TestModuleBuilder(ws); b.AddType(32); int frame = b.AddFrameType(12);
            b.AddDefF(a, 0); b.AddDefF(c, 8);
            b.Emit(Opcode.IMOVF, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, L(0));
            b.Emit(Opcode.IMOVF, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 8, L(2));
            b.Emit(op, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), L(0), L(2), L(4));
            b.Ret();
            var r = VmOp.Run(b, frame, 32, ws);
            Assert.Equal(0, r.ExitCode);
            return new WordLayout(ws).ReadReal(r.EntryFrame.Data, L(4));
        }
        Assert.Equal(3.5, EvalReal(Opcode.IADDF, 1.5, 2.0));
        Assert.Equal(-0.5, EvalReal(Opcode.ISUBF, 1.5, 2.0));
        Assert.Equal(3.0, EvalReal(Opcode.IMULF, 1.5, 2.0));
        Assert.Equal(0.75, EvalReal(Opcode.IDIVF, 1.5, 2.0));

        int BranchReal(Opcode op, double src, double mid)
        {
            var m = new TestModuleBuilder(ws); m.AddType(32); int f = m.AddFrameType(8);
            m.AddDefF(src, 0); m.AddDefF(mid, 8);
            m.MovwImm(0, L(0));
            m.Emit(Opcode.IMOVF, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, L(2));
            m.Emit(Opcode.IMOVF, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 8, L(4));
            m.Emit(op, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AIMM), L(4), L(2), 5);
            m.Ret();
            m.MovwImm(1, L(0)); m.Ret();
            var rr = VmOp.Run(m, f, 32, ws);
            return new WordLayout(ws).ReadWord(rr.EntryFrame.Data, L(0));
        }
        foreach (var (op, s, m, ex) in new[]
        {
            (Opcode.IBEQF, 2.0, 2.0, 1), (Opcode.IBEQF, 2.0, 3.0, 0),
            (Opcode.IBNEF, 2.0, 3.0, 1), (Opcode.IBNEF, 2.0, 2.0, 0),
            (Opcode.IBLTF, 1.0, 2.0, 1), (Opcode.IBLTF, 2.0, 2.0, 0),
            (Opcode.IBLEF, 2.0, 2.0, 1), (Opcode.IBLEF, 3.0, 2.0, 0),
            (Opcode.IBGTF, 3.0, 2.0, 1), (Opcode.IBGTF, 2.0, 2.0, 0),
            (Opcode.IBGEF, 2.0, 2.0, 1), (Opcode.IBGEF, 1.0, 2.0, 0),
        }) Assert.Equal(ex, BranchReal(op, s, m));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Conversions_neg_and_exponent_ops(WordSize ws)
    {
        int L(int i) => new TestModuleBuilder(ws).LocalOffset(i);
        // Word -> byte/float/long and back.
        var c = new TestModuleBuilder(ws); int cf = c.AddFrameType(20);
        c.MovwImm(0x12345678, L(0));
        c.Emit(Opcode.ICVTWB, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), L(0), L(1)); // byte 0x78
        c.Emit(Opcode.ICVTBW, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), L(1), L(2)); // 0x78
        c.Emit(Opcode.ICVTWF, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), L(2), L(4)); // 120.0
        c.Emit(Opcode.ICVTFW, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), L(4), L(3)); // 120
        c.Emit(Opcode.ICVTWL, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), L(2), L(6)); // 120L
        c.Emit(Opcode.ICVTLW, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), L(6), L(8)); // 120
        c.Emit(Opcode.ICVTLF, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), L(6), L(10)); // 120.0
        c.Emit(Opcode.ICVTFL, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), L(10), L(12)); // long 120
        c.MovwImm(-2, L(14));
        c.Emit(Opcode.ICVTWS, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), L(14), L(16)); // short -2
        c.Emit(Opcode.ICVTSW, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), L(16), L(18)); // -2
        c.Ret();
        var rc = VmOp.Run(c, cf, 0, ws);
        Assert.Equal(0x78, new WordLayout(ws).ReadWord(rc.EntryFrame.Data, L(2)));
        Assert.Equal(120, new WordLayout(ws).ReadWord(rc.EntryFrame.Data, L(3)));
        Assert.Equal(120L, new WordLayout(ws).ReadBig(rc.EntryFrame.Data, L(6)));
        Assert.Equal(120, new WordLayout(ws).ReadWord(rc.EntryFrame.Data, L(8)));
        Assert.Equal(120.0, new WordLayout(ws).ReadReal(rc.EntryFrame.Data, L(10)));
        Assert.Equal(120L, new WordLayout(ws).ReadBig(rc.EntryFrame.Data, L(12)));
        Assert.Equal(-2, new WordLayout(ws).ReadWord(rc.EntryFrame.Data, L(18)));
        // Need pad locals order? L(12) and L(14) overlap! L(12) big uses locals12,13; L(14) is next okay. L16 word at16? Wait locals are word slots; big at local12 covers bytes offset12*w..+8 = locals12-13 on 32 or12 only on64; use L16 after L12 too close on 32? adjust below if fail.

        // Float rounding for ICVTFW / ICVTFL positive and negative.
        double[] vals = { 1.5, -1.5, 0.5, -0.5, 2.49, -2.49 };
        foreach (double v in vals)
        {
            var m = new TestModuleBuilder(ws); m.AddType(16); int f2 = m.AddFrameType(8);
            m.AddDefF(v, 0); m.Emit(Opcode.IMOVF, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, L(0));
            m.Emit(Opcode.ICVTFW, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), L(0), L(2));
            m.Emit(Opcode.ICVTFL, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), L(0), L(4));
            m.Ret();
            var rr = VmOp.Run(m, f2, 16, ws);
            int expected = (int)(v < 0 ? v - .5 : v + .5);
            Assert.Equal(expected, new WordLayout(ws).ReadWord(rr.EntryFrame.Data, L(2)));
            Assert.Equal((long)expected, new WordLayout(ws).ReadBig(rr.EntryFrame.Data, L(4)));
        }
        // ICVTRF / ICVTFR, INEGF, real-to-string.
        {
            int wb = (int)ws / 8;
            var m = new TestModuleBuilder(ws); m.AddType(wb); m.AddDefW(BitConverter.SingleToInt32Bits(2.5f), 0); int f2 = m.AddFrameType(10);
            m.MovwMpToFp(0, L(0));
            m.Emit(Opcode.ICVTRF, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), L(0), L(2));
            m.Emit(Opcode.INEGF, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), L(2), L(4));
            m.Emit(Opcode.ICVTFR, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), L(4), L(6));
            m.Ret();
            var rr = VmOp.Run(m, f2, wb, ws);
            Assert.Equal(-2.5f, BitConverter.Int32BitsToSingle(new WordLayout(ws).ReadWord(rr.EntryFrame.Data, L(6))));
        }
        // Exponent ops IEXPW/IEXPL/IEXPF (positive and negative exponent).
        int[] exps = { 3, -2, 0, 1 };
        foreach (int ex in exps)
        {
            var m = new TestModuleBuilder(ws); m.AddType(32); int f2 = m.AddFrameType(12);
            m.AddDefF(2.0, 0); m.Emit(Opcode.IMOVF, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), L(4), L(4), L(4)); // unused
            // Rebuild cleanly with data longs and reals.
            m = new TestModuleBuilder(ws); m.AddType(32); f2 = m.AddFrameType(12);
            m.AddDefF(2.0, 0); m.AddDefL(3, 8);
            m.Emit(Opcode.IMOVF, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, L(4));
            m.Emit(Opcode.IMOVL, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 8, L(8));
            m.MovwImm(3, L(0)); m.MovwImm(ex, L(1));
            m.Emit(Opcode.IEXPW, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), L(0), L(1), L(2));
            m.Emit(Opcode.IEXPF, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), L(4), L(1), L(6));
            m.Emit(Opcode.IEXPL, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), L(8), L(1), L(10));
            m.Ret();
            var rr = VmOp.Run(m, f2, 32, ws);
            int expectedInt = ex >= 0 ? (int)Math.Pow(3, ex) : 1 / (int)Math.Pow(3, -ex);
            long expectedLong = ex >= 0 ? (long)Math.Pow(3, ex) : 1L / (long)Math.Pow(3, -ex);
            Assert.Equal(expectedInt, new WordLayout(ws).ReadWord(rr.EntryFrame.Data, L(2)));
            Assert.Equal(Math.Pow(2.0, ex), new WordLayout(ws).ReadReal(rr.EntryFrame.Data, L(6)));
            Assert.Equal(expectedLong, new WordLayout(ws).ReadBig(rr.EntryFrame.Data, L(10)));
        }
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Extended_arithmetic_opcodes_and_shift_word(WordSize ws)
    {
        int L(int i) => new TestModuleBuilder(ws).LocalOffset(i);
        int Run(Opcode op, int x, int y, int p, int a, int b)
        {
            var m = new TestModuleBuilder(ws); int f = m.AddFrameType(6);
            // TempWord(5)=local0, TempWord(7)=local2; locals1/3/4 for x/y/dest
            m.MovwImm(a, L(0)); // a at slot 5
            m.MovwImm(p, L(2)); // p at slot 7
            m.MovwImm(x, L(4));
            m.MovwImm(y, L(5));
            m.MovwImm(b, L(4)); // b shares x slot for ops using b? don't care; preset maybe overwrite
            // restore x if op uses x and a/b separately: choose slots: local0=a slot5, local2=p slot7, local4=x, local5=y
            m.MovwImm(x, L(4));
            m.MovwImm(y, L(5));
            m.Emit(op, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), L(4), L(5), L(3));
            m.Ret();
            var r = VmOp.Run(m, f, 0, ws);
            Assert.Equal(0, r.ExitCode);
            return new WordLayout(ws).ReadWord(r.EntryFrame.Data, L(3));
        }
        // IMULX: x*y shifted by p (p stored in TempWord7 local2).
        Assert.Equal(3 * 4, Run(Opcode.IMULX, 3, 4, 0, 1, 1));
        Assert.Equal((3 * 4) << 2, Run(Opcode.IMULX, 3, 4, 2, 1, 1));
        Assert.Equal((3 * 4) >> 2, Run(Opcode.IMULX, 3, 4, -2, 1, 1));
        // IDIVX: n = x shifted by p; result n / y.
        Assert.Equal(8, Run(Opcode.IDIVX, 4, 2, 2, 1, 1));
        Assert.Equal(2, Run(Opcode.IDIVX, 8, 2, -1, 1, 1)); // 8>>1=4/2=2
        Assert.Equal(2, Run(Opcode.IDIVX, -8, -2, -1, 1, 1)); // (-8>>1)/-2 = -4/-2 = 2
        Assert.Equal(-4, Run(Opcode.ICVTXX, -1, -8, 0, 1, 1));
        // ICVTXX: middle p immediate, source x.
        {
            var m = new TestModuleBuilder(ws); int f = m.AddFrameType(3);
            m.MovwImm(3, L(0));
            // ICVTXX middle immediate p, source AFP x, dest AFP
            m.Emit(Opcode.ICVTXX, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 2, L(0), L(1));
            m.Ret();
            var r = VmOp.Run(m, f, 0, ws);
            Assert.Equal(12, new WordLayout(ws).ReadWord(r.EntryFrame.Data, L(1)));
            var m2 = new TestModuleBuilder(ws); int f2 = m2.AddFrameType(3);
            m2.MovwImm(3, L(0));
            m2.Emit(Opcode.ICVTXX, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), -1, L(0), L(1));
            m2.Ret();
            Assert.Equal(1, new WordLayout(ws).ReadWord(VmOp.Run(m2, f2, 0, ws).EntryFrame.Data, L(1)));
        }
        // IMULX0 rounding: (x*y shifted)/a, zero short-circuit.
        Assert.Equal(0, Run(Opcode.IMULX0, 0, 5, 0, 4, 1));
        Assert.Equal(0, Run(Opcode.IMULX0, 5, 0, 0, 4, 1));
        Assert.Equal(0, Run(Opcode.IMULX0, 0, 5, 0, 0, 1));
        Assert.Equal(0, Run(Opcode.IMULX0, 0, 0, -1, 0, 1));
        Assert.Equal(-24, Run(Opcode.IMULX0, -3, 8, 0, 1, 1));
        Assert.Equal(-12, Run(Opcode.IMULX0, -3, 8, -1, 1, 1));
        Assert.Equal((3 * 4) / 4, Run(Opcode.IMULX0, 3, 4, 0, 4, 1));
        Assert.Equal(((3 * 4) << 1) / 4, Run(Opcode.IMULX0, 3, 4, 1, 4, 1));
        Assert.Equal(((3 * 4) >> 1) / 4, Run(Opcode.IMULX0, 3, 4, -1, 4, 1));
        // IDIVX0: b * x shifted / y, zero x.
        Assert.Equal(0, Run(Opcode.IDIVX0, 0, 5, 0, 4, 1));
        Assert.Equal(0, Run(Opcode.IDIVX0, 0, 0, 0, 4, 1));
        Assert.Equal(-1, Run(Opcode.IDIVX0, -3, 2, 0, 1, 1));
        Assert.Equal(-1, Run(Opcode.IDIVX0, -3, 2, -1, 1, 1));
        Assert.Equal(-3, Run(Opcode.IDIVX0, -3, 2, 0, 2, 1));
        Assert.Equal((4 * 3) / 2, Run(Opcode.IDIVX0, 3, 2, 0, 4, 1));
        Assert.Equal(((4 * 3) << 1) / 2, Run(Opcode.IDIVX0, 3, 2, 1, 4, 1));
        Assert.Equal(((4 * 3) >> 1) / 2, Run(Opcode.IDIVX0, 3, 2, -1, 4, 1));
        // ICVTXX0: (x shifted)/a, zero x.
        {
            int Cvt(int x, int p, int a)
            {
                var m = new TestModuleBuilder(ws); int f = m.AddFrameType(3);
                m.MovwImm(a, L(0)); m.MovwImm(x, L(1));
                m.Emit(Opcode.ICVTXX0, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), p, L(1), L(2));
                m.Ret();
                return new WordLayout(ws).ReadWord(VmOp.Run(m, f, 0, ws).EntryFrame.Data, L(2));
            }
            Assert.Equal(0, Cvt(0, 2, 4));
            Assert.Equal(0, Cvt(0, -2, 1));
            Assert.Equal(12 / 3, Cvt(12, 0, 3));
            Assert.Equal(24 / 3, Cvt(12, 1, 3));
            Assert.Equal(6 / 3, Cvt(12, -1, 3));
            Assert.Equal(-16, Cvt(-12, 2, 3));
            Assert.Equal(-6 / 3, Cvt(-12, -1, 3));
        }
        // IMULX1 rounding modes with vnz/wnz flags.
        foreach (int p in new[] { 0, 1, 2, 3, 5, -1, -2, -3, -4, 4, (-2 << 2) | 3, (-1 << 2) | 2, (-1 << 2) | 1, (-1 << 2) })
            foreach (int a in new[] { 2, 3, 4, 5 })
                foreach (int x in new[] { 0, 1, -1, 3, -3 })
                    foreach (int y in new[] { 0, 1, -1, 2, -2 })
                    {
                        int procVal = Run(Opcode.IMULX1, x, y, p, a, 1);
                        if (x == 0 || y == 0) Assert.Equal(0, procVal);
                        else Assert.Equal(RefMulX1(x, y, p, a), procVal);
                    }
        // IDIVX1 rounding modes.
        foreach (int p in new[] { 0, 1, 2, 3, -1, -2, -3, (-2 << 2) | 3, (-1 << 2) | 2, (-1 << 2), 2, 4 })
            foreach (int b in new[] { 1, 2, 4 })
                foreach (int x in new[] { 0, 1, -1, 3, -3 })
                    foreach (int y in new[] { 2, -2 })
                    {
                        int procVal = Run(Opcode.IDIVX1, x, y, p, b, 1);
                        if (x == 0) Assert.Equal(0, procVal);
                        else Assert.Equal(RefDivX1(x, y, p, b), procVal);
                    }
        // ICVTXX1 rounding modes.
        foreach (int p in new[] { 0, 1, 2, 3, -1, -2, -3, -4, 4, (-2 << 2) | 3, (-1 << 2) | 2, (-1 << 2), 2 })
            foreach (int a in new[] { 2, 3, 5 })
                foreach (int x in new[] { 0, 1, -1, 3, -3 })
                {
                    var m = new TestModuleBuilder(ws); int f = m.AddFrameType(3);
                    m.MovwImm(a, L(0)); m.MovwImm(p, L(2)); m.MovwImm(x, L(1));
                    m.Emit(Opcode.ICVTXX1, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), p, L(1), L(2));
                    m.Ret();
                    int procVal = new WordLayout(ws).ReadWord(VmOp.Run(m, f, 0, ws).EntryFrame.Data, L(2));
                    Assert.Equal(x == 0 ? 0 : RefCvtXX1(x, p, a), procVal);
                }
        // ICVTFX / ICVTXF.
        {
            var m = new TestModuleBuilder(ws); m.AddType(32); int f = m.AddFrameType(10);
            m.AddDefF(1.6, 0); m.AddDefF(2.0, 8);
            m.Emit(Opcode.IMOVF, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, L(0));
            m.Emit(Opcode.IMOVF, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 8, L(4));
            m.Emit(Opcode.ICVTFX, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), L(4), L(0), L(2));
            m.Ret();
            var rr = VmOp.Run(m, f, 32, ws);
            Assert.Equal(3, new WordLayout(ws).ReadWord(rr.EntryFrame.Data, L(2)));
            var mn = new TestModuleBuilder(ws); mn.AddType(32); int mnf = mn.AddFrameType(10);
            mn.AddDefF(-1.6, 0); mn.AddDefF(2.0, 8);
            mn.Emit(Opcode.IMOVF, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, L(0));
            mn.Emit(Opcode.IMOVF, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 8, L(4));
            mn.Emit(Opcode.ICVTFX, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), L(4), L(0), L(2));
            mn.Ret();
            var mnr = VmOp.Run(mn, mnf, 32, ws);
            Assert.Equal(-3, new WordLayout(ws).ReadWord(mnr.EntryFrame.Data, L(2)));
        }
        {
            var m = new TestModuleBuilder(ws); m.AddType(16); int f = m.AddFrameType(6);
            m.AddDefF(0.5, 0);
            m.MovwImm(7, L(0));
            // ICVTXF middle AMP? Use middle AXINF at L(2) holding real? simpler middle AMP offset0 source AFP word L0 dest AFP real L4
            m.Emit(Opcode.ICVTXF, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), L(0), L(0), L(4)); // wrong middle alias dest? Need AXINF middle real L2
            // set real middle via IMOVF into L2 first
            var n = new TestModuleBuilder(ws); n.AddType(16); int fn = n.AddFrameType(8);
            n.AddDefF(0.5, 0);
            n.Emit(Opcode.IMOVF, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, L(2));
            n.MovwImm(7, L(0));
            n.Emit(Opcode.ICVTXF, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), L(2), L(0), L(4));
            n.Ret();
            var rr = VmOp.Run(n, fn, 16, ws);
            Assert.Equal(3.5, new WordLayout(ws).ReadReal(rr.EntryFrame.Data, L(4)));
        }
    }

    private static int ShiftWordRef(long value, int amount) =>
        amount >= 0 ? unchecked((int)(value << amount)) : unchecked((int)(value >> -amount));

    private static int RefMulX1(int x, int y, int p, int a)
    {
        bool vnz = (p & 2) != 0, wnz = (p & 1) != 0;
        p >>= 2;
        long v = 0, w = 0;
        if (vnz)
        {
            v = a - 1;
            if (((x >= 0) != (y >= 0))) v = -v;
        }
        if (wnz && ((!vnz && ((x > 0) != (y > 0))) || (vnz && ((x > 0) == (y > 0)))))
            w = (1L << -p) - 1;
        long r = (long)x * y + w;
        r = p >= 0 ? r << p : r >> -p;
        r += v;
        return (int)(r / a);
    }

    private static int RefDivX1(int x, int y, int p, int b)
    {
        bool vnz = (p & 2) != 0, wnz = (p & 1) != 0;
        p >>= 2;
        long v = 0, w = 0;
        if (vnz)
        {
            v = 1;
            if ((x >= 0) != (y >= 0)) v = -v;
        }
        if (wnz && x <= 0) w = (1L << -p) - 1;
        long s = (long)b * x + w;
        s = p >= 0 ? s << p : s >> -p;
        return (int)(s / y) + (int)v;
    }

    private static int RefCvtXX1(int x, int p, int a)
    {
        bool vnz = (p & 2) != 0, wnz = (p & 1) != 0;
        p >>= 2;
        long v = 0, w = 0;
        if (vnz)
        {
            v = a - 1;
            if (x < 0) v = -v;
        }
        if (wnz && ((!vnz && x < 0) || (vnz && x > 0))) w = (1L << -p) - 1;
        long r = x + w;
        r = p >= 0 ? r << p : r >> -p;
        r += v;
        return (int)(r / a);
    }
}

internal static class DisExecutionResultExtensions
{
    public static int FrameDataOffsetForTest(this DisExecutionResult r, int locals) => locals;
}
