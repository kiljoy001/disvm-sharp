using System.Globalization;
using System.Text;
using DisVM;

namespace DisVM.Tests;

public sealed class DisVmDataOpcodeTests
{
    private static int L(TestModuleBuilder b, int i) => b.LocalOffset(i);
    private static string StrAt(WordLayout layout, DisExecutionResult r, int offset, DisHeap heap)
    {
        int h = layout.ReadHandle(r.EntryFrame.Data, offset);
        return (heap.Resolve(h) as DisString)?.ToString() ?? "<nil>";
    }
    private static DisVm RunVm(TestModuleBuilder b, int frame, int data, WordSize ws, out DisExecutionResult r)
    {
        var module = DisModule.Load(b.Build(0, frame, data), ws);
        var vm = new DisVm(ws);
        r = vm.Run(module, 1_000_000);
        return vm;
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Strings_conversions_slices_index_and_insert(WordSize ws)
    {
        int w = (int)ws / 8;
        var b = new TestModuleBuilder(ws);
        b.AddType(160);
        b.AddDefS("ab", 0);
        b.AddDefS("cd", 8);
        b.AddDefS("42", 16);
        b.AddDefS("x", 24);
        b.AddDefS("-77", 32);
        b.AddDefS("2.5", 40);
        b.AddDefS("bad", 48);
        b.AddDefS("XY", 56);
        b.AddDefL(-5, 64);
        b.AddDefF(2.5, 72);
        int f = b.AddFrameType(70);
        int O(int i) => L(b, i);
        void MovpMp(int off, int dst) => b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), off, O(dst));
        void Movp(int src, int dst) => b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(src), O(dst));
        void Bin(Opcode op, int src, int dst) => b.Emit(op, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(src), O(dst));
        void Mid(Opcode op, int mid, int src, int dst) => b.Emit(op, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), O(mid), O(src), O(dst));
        void Imm(int value, int dst) => b.MovwImm(value, O(dst));

        MovpMp(0, 0); MovpMp(8, 1);
        Bin(Opcode.ILENC, 0, 2);
        Mid(Opcode.IADDC, 0, 1, 3); // "abcd"
        Bin(Opcode.ICVTCA, 3, 4);
        Bin(Opcode.ILENA, 4, 5);
        Bin(Opcode.ICVTAC, 4, 6); // "abcd"
        Imm(-1, 7); Bin(Opcode.ICVTAC, 7, 8);
        Imm(1234, 9); Bin(Opcode.ICVTWC, 9, 10);
        b.Emit(Opcode.IMOVL, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 64, O(12));
        b.Emit(Opcode.ICVTLC, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(12), O(14));
        b.Emit(Opcode.IMOVF, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 72, O(16));
        b.Emit(Opcode.ICVTFC, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(16), O(18));
        MovpMp(16, 20); Bin(Opcode.ICVTCW, 20, 21);
        MovpMp(24, 22); Bin(Opcode.ICVTCW, 22, 23);
        Imm(-1, 24); Bin(Opcode.ICVTCW, 24, 25);
        MovpMp(32, 26); Bin(Opcode.ICVTCL, 26, 28);
        MovpMp(48, 30); Bin(Opcode.ICVTCF, 30, 32);
        MovpMp(40, 34); Bin(Opcode.ICVTCF, 34, 36);
        Imm(2, 38);
        b.Emit(Opcode.IINDC, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), O(38), O(3), O(39));
        // IINSC append and negative/short string.
        Imm(0x21, 40); Imm(4, 41); Movp(3, 42);
        b.Emit(Opcode.IINSC, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), O(41), O(40), O(42));
        // inserted beyond length should zero/extend? Index > len error; use len append 4 fine.
        // ISLICEC on "abcd" start 1 end 3 -> "bc".
        Imm(1, 44); Imm(3, 45); Movp(3, 46);
        b.Emit(Opcode.ISLICEC, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), O(45), O(44), O(46));
        // Empty slice becomes nil.
        Imm(2, 47); Imm(2, 48); Movp(46, 49);
        b.Emit(Opcode.ISLICEC, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), O(48), O(47), O(49));
        // Nil 0..0 slice stays nil.
        Imm(0, 50); Imm(0, 51); Imm(-1, 52);
        b.Emit(Opcode.ISLICEC, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), O(51), O(50), O(52));
        // ISLICEA on byte array 4 start 1 end 3 -> "bc".
        Imm(1, 53); Imm(3, 54); Movp(4, 55);
        b.Emit(Opcode.ISLICEA, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), O(54), O(53), O(55));
        Bin(Opcode.ILENA, 55, 56);
        // Nil 0..0 array slice leaves nil.
        Imm(0, 57); Imm(0, 58); Imm(-1, 59);
        b.Emit(Opcode.ISLICEA, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), O(58), O(57), O(59));
        // ISLICELA: copy "XY" slice into "abcd" at offset 1.
        MovpMp(56, 62); Bin(Opcode.ICVTCA, 62, 63);
        Imm(1, 64);
        b.Emit(Opcode.ISLICELA, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), O(64), O(63), O(4));
        Bin(Opcode.ICVTAC, 4, 65);
        b.Ret();

        var vm = RunVm(b, f, 160, ws, out var r);
        Assert.Equal(0, r.ExitCode);
        var ly = vm.Layout;
        var d = r.EntryFrame.Data;
        Assert.Equal(2, ly.ReadWord(d, O(2)));
        Assert.Equal("abcd", StrAt(ly, r, O(3), vm.Heap));
        Assert.Equal(4, ly.ReadWord(d, O(5)));
        Assert.Equal("abcd", StrAt(ly, r, O(6), vm.Heap));
        Assert.Equal(-1, ly.ReadHandle(d, O(8)));
        Assert.Equal("1234", StrAt(ly, r, O(10), vm.Heap));
        Assert.Equal("-5", StrAt(ly, r, O(14), vm.Heap));
        Assert.Equal("2.5", StrAt(ly, r, O(18), vm.Heap));
        Assert.Equal(42, ly.ReadWord(d, O(21)));
        Assert.Equal(0, ly.ReadWord(d, O(23)));
        Assert.Equal(0, ly.ReadWord(d, O(25)));
        Assert.Equal(-77L, ly.ReadBig(d, O(28)));
        Assert.Equal(0.0, ly.ReadReal(d, O(32)));
        Assert.Equal(2.5, ly.ReadReal(d, O(36)));
        Assert.Equal((int)'c', ly.ReadWord(d, O(39)));
        Assert.Equal("abcd!", StrAt(ly, r, O(42), vm.Heap));
        Assert.Equal("bc", StrAt(ly, r, O(46), vm.Heap));
        Assert.Equal(-1, ly.ReadHandle(d, O(49)));
        Assert.Equal(-1, ly.ReadHandle(d, O(52)));
        Assert.Equal(2, ly.ReadWord(d, O(56)));
        Assert.Equal(-1, ly.ReadHandle(d, O(59)));
        Assert.Equal("aXYd", StrAt(ly, r, O(65), vm.Heap));
        // The out-of-bounds IINDC should have raised before Ret.
    }
}

public sealed class DisVmListOpcodeTests
{
    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Lists_construct_tail_head_and_raw_struct_ops(WordSize ws)
    {
        var b = new TestModuleBuilder(ws);
        b.AddType(128);
        for (int i = 0; i < 4; i++) b.AddDefB((byte)(0x11 + i * 0x11), i);
        b.AddDefS("hi", 8);
        for (int i = 0; i < 8; i++) b.AddDefB((byte)(i + 1), 16 + i);
        byte[] realBytes = BitConverter.GetBytes(2.5);
        for (int i = 0; i < 8; i++) b.AddDefB(realBytes[i], 24 + i);
        b.AddDefL(0x1122334455667788L, 32);
        b.AddDefF(2.5, 40);
        int adtType = b.AddType(8); // type 1
        int f = b.AddFrameType(80);
        int O(int i) => b.LocalOffset(i);
        void Imm(int v, int dst) => b.MovwImm(v, O(dst));
        void Bin(Opcode op, int src, int dst) => b.Emit(op, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(src), O(dst));

        Imm(-1, 0); // list slot
        Imm(0x12345678, 1);
        b.Emit(Opcode.ICONSW, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(1), O(0));
        Imm(0x7f, 2);
        b.Emit(Opcode.ICONSB, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(2), O(0));
        b.Emit(Opcode.IMOVL, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 32, O(4));
        b.Emit(Opcode.ICONSL, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(4), O(0));
        b.Emit(Opcode.IMOVF, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 40, O(6));
        b.Emit(Opcode.ICONSF, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(6), O(0));
        b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 8, O(8));
        b.Emit(Opcode.ICONSP, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(8), O(0));

        Bin(Opcode.ILENL, 0, 10);
        Bin(Opcode.IHEADP, 0, 11);
        Bin(Opcode.ITAIL, 0, 12);
        Bin(Opcode.IHEADF, 12, 14);
        Bin(Opcode.ITAIL, 12, 16);
        Bin(Opcode.IHEADL, 16, 18);
        Bin(Opcode.ITAIL, 16, 20);
        Bin(Opcode.IHEADB, 20, 21);
        Bin(Opcode.ITAIL, 20, 22);
        Bin(Opcode.IHEADW, 22, 23);
        Bin(Opcode.ITAIL, 22, 24);
        Imm(-1, 25);
        Bin(Opcode.ILENL, 25, 26);
        // Raw byte/list and struct lists.
        b.Emit(Opcode.ICONSM, VmOp.Add(VmOp.AXIMM, VmOp.AMP, VmOp.AFP), 8, 0, O(30));
        Bin(Opcode.IHEADB, 30, 31);
        b.Emit(Opcode.IHEADM, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 4, O(30), O(32));
        b.Emit(Opcode.IHEADW, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(30), O(40));
        b.Emit(Opcode.ICONSM, VmOp.Add(VmOp.AXIMM, VmOp.AMP, VmOp.AFP), 8, 16, O(42));
        b.Emit(Opcode.IHEADL, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(42), O(44));
        b.Emit(Opcode.IHEADM, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 8, O(42), O(46));
        b.Emit(Opcode.ICONSM, VmOp.Add(VmOp.AXIMM, VmOp.AMP, VmOp.AFP), 8, 24, O(54));
        b.Emit(Opcode.IHEADF, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(54), O(56));
        // Typed struct list via ICONSMP / IHEADMP.
        b.Emit(Opcode.ICONSMP, VmOp.Add(VmOp.AXIMM, VmOp.AMP, VmOp.AFP), adtType, 16, O(60));
        b.Emit(Opcode.IHEADMP, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), adtType, O(60), O(62));
        b.Ret();

        var module = DisModule.Load(b.Build(0, f, 128), ws);
        var vm = new DisVm(ws);
        var r = vm.Run(module, 1_000_000, []);
        Assert.Equal(0, r.ExitCode);
        var ly = vm.Layout;
        var d = r.EntryFrame.Data;
        Assert.Equal(5, ly.ReadWord(d, O(10)));
        Assert.Equal("hi", ((DisString)vm.Heap.Resolve(ly.ReadHandle(d, O(11)))!).ToString());
        Assert.Equal(2.5, ly.ReadReal(d, O(14)));
        Assert.Equal(0x1122334455667788L, ly.ReadBig(d, O(18)));
        Assert.Equal(0x7f, ly.ReadWord(d, O(21)));
        Assert.Equal(0x12345678, ly.ReadWord(d, O(23)));
        Assert.Equal(-1, ly.ReadHandle(d, O(24)));
        Assert.Equal(0, ly.ReadWord(d, O(26)));
        Assert.Equal(0x11, ly.ReadWord(d, O(31)));
        Assert.Equal(0x11, ly.ReadByte(d, O(32)));
        Assert.Equal(0x22, ly.ReadByte(d, O(32) + 1));
        Assert.Equal(0x33, ly.ReadByte(d, O(32) + 2));
        Assert.Equal(0x44, ly.ReadByte(d, O(32) + 3));
        Assert.Equal(0x44332211, ly.ReadWord(d, O(40)));
        Assert.Equal(0x0807060504030201L, ly.ReadBig(d, O(44)));
        Assert.Equal(0x0807060504030201L, ly.ReadBig(d, O(46)));
        Assert.Equal(2.5, ly.ReadReal(d, O(56)));
        Assert.Equal(0x0807060504030201L, ly.ReadBig(d, O(62)));
    }
}

public sealed class DisVmSwitchOpcodeTests
{
    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Case_word_goto_and_jmp_tables(WordSize ws)
    {
        int w = (int)ws / 8;
        int EvalCase(int value)
        {
            var b = new TestModuleBuilder(ws);
            b.AddType(192);
            b.AddDefW(2, 0);
            b.AddDefW(10, w); b.AddDefW(20, 2 * w); b.AddDefW(4, 3 * w);
            b.AddDefW(20, 4 * w); b.AddDefW(30, 5 * w); b.AddDefW(6, 6 * w);
            b.AddDefW(3, 7 * w);
            b.AddDefW(100, 8 * w); b.AddDefW(77, 9 * w); // catches an i <= n over-run
            int f = b.AddFrameType(4);
            int O(int i) => b.LocalOffset(i);
            b.MovwImm(0, O(0));
            b.MovwImm(value, O(1));
            b.Emit(Opcode.ICASE, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AMP), O(1), 0);
            b.Ret();
            b.MovwImm(10, O(0)); b.Ret();
            b.MovwImm(20, O(0)); b.Ret();
            var module = DisModule.Load(b.Build(0, f, 192), ws);
            var vm = new DisVm(ws);
            var r = vm.Run(module, 100000, []);
            Assert.Equal(0, r.ExitCode);
            return vm.Layout.ReadWord(r.EntryFrame.Data, O(0));
        }
        Assert.Equal(0, EvalCase(9));
        Assert.Equal(10, EvalCase(10));
        Assert.Equal(10, EvalCase(19));
        Assert.Equal(20, EvalCase(20));
        Assert.Equal(20, EvalCase(29));
        Assert.Equal(0, EvalCase(30));

        int EvalGoto(int index)
        {
            var b = new TestModuleBuilder(ws);
            b.AddType(32);
            b.AddDefW(4, 0); b.AddDefW(6, w);
            int f = b.AddFrameType(4);
            int O(int i) => b.LocalOffset(i);
            b.MovwImm(0, O(1));
            b.MovwImm(index, O(0));
            b.Emit(Opcode.IGOTO, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AMP), O(0), 0);
            b.Ret();
            b.MovwImm(7, O(1)); b.Ret();
            b.MovwImm(9, O(1)); b.Ret();
            var module = DisModule.Load(b.Build(0, f, 32), ws);
            var vm = new DisVm(ws);
            var r = vm.Run(module, 100000, []);
            Assert.Equal(0, r.ExitCode);
            return vm.Layout.ReadWord(r.EntryFrame.Data, O(1));
        }
        Assert.Equal(7, EvalGoto(0));
        Assert.Equal(9, EvalGoto(1));

        var j = new TestModuleBuilder(ws);
        int jf = j.AddFrameType(4);
        int JO(int i) => j.LocalOffset(i);
        j.MovwImm(0, JO(0));
        j.Emit(Opcode.IJMP, VmOp.Add(VmOp.AXNON, VmOp.AIMM, VmOp.AIMM), 0, 3);
        j.Ret();
        j.MovwImm(77, JO(0));
        j.Ret();
        var jm = DisModule.Load(j.Build(0, jf, 0), ws);
        var jvm = new DisVm(ws);
        var jr = jvm.Run(jm, 100000, []);
        Assert.Equal(0, jr.ExitCode);
        Assert.Equal(77, jvm.Layout.ReadWord(jr.EntryFrame.Data, JO(0)));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Case_string_ranges_exact_and_nil_entry(WordSize ws)
    {
        int w = (int)ws / 8;
        int Eval(string input, int tableOff, string kind)
        {
            var b = new TestModuleBuilder(ws);
            b.AddType(320);
            b.AddDefS(input, 280);
            if (kind == "nil")
            {
                b.AddDefW(1, tableOff);
                b.AddDefW(-1, tableOff + w);
                b.AddDefW(-1, tableOff + 2 * w);
                b.AddDefW(4, tableOff + 3 * w);
                b.AddDefW(3, tableOff + 4 * w);
            }
            else if (kind == "exact")
            {
                b.AddDefW(1, tableOff);
                b.AddDefS("exact", tableOff + w);
                b.AddDefW(-1, tableOff + 2 * w);
                b.AddDefW(4, tableOff + 3 * w);
                b.AddDefW(3, tableOff + 4 * w);
            }
            else
            {
                b.AddDefW(1, tableOff);
                b.AddDefS("b", tableOff + w);
                b.AddDefS("d", tableOff + 2 * w);
                b.AddDefW(4, tableOff + 3 * w);
                b.AddDefW(3, tableOff + 4 * w);
            }
            int f = b.AddFrameType(4);
            int O(int i) => b.LocalOffset(i);
            b.MovwImm(0, O(1));
            b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 280, O(0));
            b.Emit(Opcode.ICASEC, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AMP), O(0), tableOff);
            b.Ret();
            b.MovwImm(1, O(1)); b.Ret();
            var module = DisModule.Load(b.Build(0, f, 320), ws);
            var vm = new DisVm(ws);
            var r = vm.Run(module, 100000, []);
            Assert.Equal(0, r.ExitCode);
            return vm.Layout.ReadWord(r.EntryFrame.Data, O(1));
        }
        Assert.Equal(0, Eval("a", 0, "range"));
        Assert.Equal(1, Eval("b", 0, "range"));
        Assert.Equal(1, Eval("c", 0, "range"));
        Assert.Equal(1, Eval("d", 0, "range"));
        Assert.Equal(0, Eval("e", 0, "range"));
        Assert.Equal(1, Eval("exact", 80, "exact"));
        Assert.Equal(0, Eval("exactx", 80, "exact"));
        Assert.Equal(0, Eval("anything", 160, "nil"));
    }
}

public sealed class DisVmArrayAddressOpcodeTests
{
    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Arrays_adt_memory_copy_lea_and_indirection(WordSize ws)
    {
        int w = (int)ws / 8;
        var b = new TestModuleBuilder(ws);
        b.AddType(64);
        b.AddDefS("abc", 0);
        int wordElem = b.AddType(w);
        int adtType = b.AddType(8);
        int fourType = b.AddType(4);
        int f = b.AddFrameType(36);
        int O(int i) => b.LocalOffset(i);
        void Imm(int v, int i) => b.MovwImm(v, O(i));
        void Bin(Opcode op, int s, int d) => b.Emit(op, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(s), O(d));

        // INEWA/INEWZ/INEW and UNEW? negative size path separate.
        Imm(3, 1);
        b.Emit(Opcode.INEWA, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), wordElem, O(1), O(2));
        Bin(Opcode.ILENA, 2, 3);
        Imm(0, 4);
        b.Emit(Opcode.INEWAZ, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), wordElem, O(4), O(5));
        Bin(Opcode.ILENA, 5, 6);
        Imm(adtType, 7);
        b.Emit(Opcode.INEW, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(7), O(8));
        b.Emit(Opcode.INEWZ, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(7), O(9));

        // IMOVM / IMOVMP copy exact byte counts.
        Imm(unchecked((int)0x11223344), 10);
        Imm(0, 11);
        b.Emit(Opcode.IMOVM, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 2, O(10), O(11));
        Imm(unchecked((int)0x11223344), 12);
        Imm(0, 13);
        b.Emit(Opcode.IMOVMP, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), fourType, O(12), O(13));

        // LEA and indirect read/write (AIND|AFP).
        Imm(0x15667788, 14);
        b.Emit(Opcode.ILEA, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(14), O(15));
        b.Emit(Opcode.IMOVW, VmOp.Add(VmOp.AXNON, VmOp.AIND_AFP, VmOp.AFP), O(15), 0, O(16));
        Imm(unchecked((int)0x1234), 17);
        b.Emit(Opcode.IMOVW, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AIND_AFP), O(17), O(15), 0);

        // IINDW + indirect element read/write.
        Imm(0, 18);
        b.Emit(Opcode.IINDW, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(2), O(18));
        Imm(unchecked((int)0xaaaa), 19);
        b.Emit(Opcode.IMOVW, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AIND_AFP), O(19), O(18), 0);
        Imm(1, 20);
        b.Emit(Opcode.IINDW, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(2), O(20));
        Imm(unchecked((int)0xbbbb), 21);
        b.Emit(Opcode.IMOVW, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AIND_AFP), O(21), O(20), 0);
        b.Emit(Opcode.IMOVW, VmOp.Add(VmOp.AXNON, VmOp.AIND_AFP, VmOp.AFP), O(20), 0, O(22));

        // IINDB on a byte array converted from string.
        b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, O(23));
        Bin(Opcode.ICVTCA, 23, 24);
        Imm(1, 25);
        b.Emit(Opcode.IINDB, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(24), O(25));
        b.Emit(Opcode.IMOVB, VmOp.Add(VmOp.AXNON, VmOp.AIND_AFP, VmOp.AFP), O(25), 0, O(26));
        // IINDX dynamic element size on the same byte array.
        Imm(2, 27);
        b.Emit(Opcode.IINDX, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(24), O(27));
        b.Emit(Opcode.IMOVB, VmOp.Add(VmOp.AXNON, VmOp.AIND_AFP, VmOp.AFP), O(27), 0, O(28));
        b.Ret();

        var module = DisModule.Load(b.Build(0, f, 64), ws);
        var vm = new DisVm(ws);
        var r = vm.Run(module, 1_000_000, []);
        Assert.Equal(0, r.ExitCode);
        var ly = vm.Layout;
        var d = r.EntryFrame.Data;
        Assert.Equal(3, ly.ReadWord(d, O(3)));
        Assert.Equal(0, ly.ReadWord(d, O(6)));
        Assert.Equal(8, ((DisAdt)vm.Heap.Resolve(ly.ReadHandle(d, O(8)))!).Type.Size);
        Assert.Equal(8, ((DisAdt)vm.Heap.Resolve(ly.ReadHandle(d, O(9)))!).Type.Size);
        Assert.Equal(0x3344, ly.ReadWord(d, O(11)));
        Assert.Equal(unchecked((int)0x11223344), ly.ReadWord(d, O(13)));
        Assert.Equal(0x15667788, ly.ReadWord(d, O(16)));
        Assert.Equal(unchecked((int)0x1234), ly.ReadWord(d, O(14)));
        Assert.Equal(unchecked((int)0xbbbb), ly.ReadWord(d, O(22)));
        Assert.Equal((int)'b', ly.ReadByte(d, O(26)));
        Assert.Equal((int)'c', ly.ReadByte(d, O(28)));

        // Nil array indexing and negative INEWA sizes raise typed errors.
        var eb = new TestModuleBuilder(ws);
        int ef = eb.AddFrameType(4);
        int EO(int i) => eb.LocalOffset(i);
        eb.MovwImm(-1, EO(0));
        eb.MovwImm(0, EO(1));
        eb.Emit(Opcode.IINDB, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), EO(0), EO(1));
        eb.Ret();
        var m2 = DisModule.Load(eb.Build(0, ef, 0), ws);
        var ex = new DisVm(ws).Run(m2, 100000, []);
        Assert.Equal("array bounds error", ex.Status);

        var nb = new TestModuleBuilder(ws);
        nb.AddType(4);
        int nf = nb.AddFrameType(4);
        int NO(int i) => nb.LocalOffset(i);
        nb.MovwImm(-1, NO(0));
        nb.Emit(Opcode.INEWA, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 0, NO(0), NO(1));
        nb.Ret();
        var nm = DisModule.Load(nb.Build(0, nf, 4), ws);
        var nex = new DisVm(ws).Run(nm, 100000, []);
        Assert.Equal("negative array size", nex.Status);
    }
}

public sealed class DisVmLongSwitchOpcodeTests
{

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Case_long_range_table_both_word_sizes(WordSize ws)
    {
        int w = (int)ws / 8;
        int Eval(long value)
        {
            var b = new TestModuleBuilder(ws);
            b.AddType(160);
            b.AddDefW(2, 0); // n=2
            b.AddDefL(10, 2 * w); b.AddDefL(20, 2 * w + 8); b.AddDefW(4, 2 * w + 4 * w);
            b.AddDefL(30, 8 * w); b.AddDefL(40, 8 * w + 8); b.AddDefW(6, 8 * w + 4 * w);
            b.AddDefW(3, 14 * w); // default pc
            b.AddDefW(100, 15 * w); b.AddDefW(77, 18 * w); // fake entry after default
            b.AddDefL(value, 120);
            int f = b.AddFrameType(8);
            int O(int i) => b.LocalOffset(i);
            b.MovwImm(0, O(2));
            b.Emit(Opcode.IMOVL, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 120, O(0));
            b.Emit(Opcode.ICASEL, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AMP), O(0), 0);
            b.Ret();
            b.MovwImm(1, O(2)); b.Ret();
            b.MovwImm(2, O(2)); b.Ret();
            var m = DisModule.Load(b.Build(0, f, 160), ws);
            var vm = new DisVm(ws);
            var r = vm.Run(m, 100000, []);
            Assert.Equal(0, r.ExitCode);
            return vm.Layout.ReadWord(r.EntryFrame.Data, O(2));
        }
        Assert.Equal(0, Eval(9));
        Assert.Equal(1, Eval(10));
        Assert.Equal(1, Eval(19));
        Assert.Equal(0, Eval(20));
        Assert.Equal(2, Eval(35));
        Assert.Equal(0, Eval(50));
    }
}

public sealed class DisVmChannelCreateOpcodeTests
{
    [Theory]
    [InlineData(WordSize.Bits32, Opcode.INEWCB, 1)]
    [InlineData(WordSize.Bits32, Opcode.INEWCW, 4)]
    [InlineData(WordSize.Bits32, Opcode.INEWCF, 8)]
    [InlineData(WordSize.Bits32, Opcode.INEWCL, 8)]
    [InlineData(WordSize.Bits32, Opcode.INEWCP, 4)]
    [InlineData(WordSize.Bits64, Opcode.INEWCB, 1)]
    [InlineData(WordSize.Bits64, Opcode.INEWCW, 8)]
    [InlineData(WordSize.Bits64, Opcode.INEWCF, 8)]
    [InlineData(WordSize.Bits64, Opcode.INEWCL, 8)]
    [InlineData(WordSize.Bits64, Opcode.INEWCP, 8)]
    public void New_channel_builtin_types_and_capacity(WordSize ws, Opcode op, int elemSize)
    {
        foreach (int cap in new[] { 0, 3 })
        {
            var b = new TestModuleBuilder(ws);
            int f = b.AddFrameType(4);
            int O(int i) => b.LocalOffset(i);
            // Source mode 3 consumes no operand; destination mode AFP is the channel slot.
            int add = (cap == 0 ? VmOp.AXNON : VmOp.AXIMM) | (3 << 3) | VmOp.AFP;
            b.MovwImm(7, O(0)); // stale destination value must not become capacity
            if (cap == 0) b.Emit(op, add, O(0));
            else b.Emit(op, add, cap, O(0));
            b.Ret();
            var m = DisModule.Load(b.Build(0, f, 0), ws);
            var vm = new DisVm(ws);
            var r = vm.Run(m, 100000, []);
            Assert.Equal(0, r.ExitCode);
            var c = (DisChannel)vm.Heap.Resolve(vm.Layout.ReadHandle(r.EntryFrame.Data, O(0)))!;
            Assert.Equal(elemSize, c.ElementType!.Size);
            Assert.Equal(-1, c.ElementType.Id);
            Assert.Equal(op == Opcode.INEWCP ? new byte[] { 0x80 } : Array.Empty<byte>(), c.ElementType.PointerMap);
            Assert.Equal(cap, c.Capacity);
        }
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void New_channel_raw_and_prototype_memory(WordSize ws)
    {
        var b = new TestModuleBuilder(ws);
        int type8 = b.AddType(8);
        int f = b.AddFrameType(8);
        int O(int i) => b.LocalOffset(i);
        // INEWCM: source is word byte size, middle immediate capacity when present.
        b.MovwImm(12, O(1)); b.MovwImm(7, O(0));
        b.Emit(Opcode.INEWCM, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(1), O(0));
        b.MovwImm(16, O(2)); b.MovwImm(7, O(3));
        b.Emit(Opcode.INEWCM, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 2, O(2), O(3));
        // INEWCMP: source is type index, middle capacity.
        b.MovwImm(type8, O(4)); b.MovwImm(7, O(5));
        b.Emit(Opcode.INEWCMP, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(4), O(5));
        b.MovwImm(type8, O(6)); b.MovwImm(7, O(7));
        b.Emit(Opcode.INEWCMP, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 4, O(6), O(7));
        b.Ret();
        var m = DisModule.Load(b.Build(0, f, 0), ws);
        var vm = new DisVm(ws);
        var r = vm.Run(m, 100000, []);
        Assert.Equal(0, r.ExitCode);
        var ly = vm.Layout; var d = r.EntryFrame.Data;
        var c0 = (DisChannel)vm.Heap.Resolve(ly.ReadHandle(d, O(0)))!;
        Assert.Equal(12, c0.ElementType!.Size); Assert.Equal(0, c0.Capacity);
        var c1 = (DisChannel)vm.Heap.Resolve(ly.ReadHandle(d, O(3)))!;
        Assert.Equal(16, c1.ElementType!.Size); Assert.Equal(2, c1.Capacity);
        var c2 = (DisChannel)vm.Heap.Resolve(ly.ReadHandle(d, O(5)))!;
        Assert.Equal(8, c2.ElementType!.Size); Assert.Equal(0, c2.Capacity);
        var c3 = (DisChannel)vm.Heap.Resolve(ly.ReadHandle(d, O(7)))!;
        Assert.Equal(8, c3.ElementType!.Size); Assert.Equal(4, c3.Capacity);
    }
}

public sealed class DisVmChannelSendRecvTests
{
    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Buffered_send_recv_fifo_and_non_channel_error(WordSize ws)
    {
        var b = new TestModuleBuilder(ws);
        int f = b.AddFrameType(8);
        int O(int i) => b.LocalOffset(i);
        int addCap = VmOp.AXIMM | (3 << 3) | VmOp.AFP;
        b.Emit(Opcode.INEWCW, addCap, 2, O(0));
        b.MovwImm(11, O(1));
        b.Emit(Opcode.ISEND, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(1), O(0));
        b.MovwImm(22, O(2));
        b.Emit(Opcode.ISEND, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(2), O(0));
        b.Emit(Opcode.IRECV, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(0), O(3));
        b.Emit(Opcode.IRECV, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(0), O(4));
        b.Ret();
        var m = DisModule.Load(b.Build(0, f, 0), ws);
        var vm = new DisVm(ws);
        var r = vm.Run(m, 100000, []);
        Assert.Equal(0, r.ExitCode);
        Assert.Equal(11, vm.Layout.ReadWord(r.EntryFrame.Data, O(3)));
        Assert.Equal(22, vm.Layout.ReadWord(r.EntryFrame.Data, O(4)));

        var bad = new TestModuleBuilder(ws);
        int bf = bad.AddFrameType(4);
        int BO(int i) => bad.LocalOffset(i);
        bad.MovwImm(-1, BO(0)); bad.MovwImm(7, BO(1));
        bad.Emit(Opcode.ISEND, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), BO(1), BO(0));
        bad.Ret();
        var bm = DisModule.Load(bad.Build(0, bf, 0), ws);
        var ex = Assert.Throws<DisRuntimeException>(() => new DisVm(ws).Run(bm, 100000, []));
        Assert.Equal("operand is not a channel", ex.Message);

        var bad2 = new TestModuleBuilder(ws);
        int bf2 = bad2.AddFrameType(4);
        int B2(int i) => bad2.LocalOffset(i);
        bad2.MovwImm(-1, B2(0)); bad2.MovwImm(7, B2(1));
        bad2.Emit(Opcode.IRECV, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), B2(0), B2(1));
        bad2.Ret();
        var bm2 = DisModule.Load(bad2.Build(0, bf2, 0), ws);
        var ex2 = Assert.Throws<DisRuntimeException>(() => new DisVm(ws).Run(bm2, 100000, []));
        Assert.Equal("operand is not a channel", ex2.Message);
    }
}


public sealed class DisVmStringBranchTests
{
    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void String_comparison_branches_equality_order_and_nil(WordSize ws)
    {
        bool Eval(Opcode op, string? left, string? right)
        {
            var b = new TestModuleBuilder(ws);
            b.AddType(32);
            b.AddDefS(left ?? "", 0);
            b.AddDefS(right ?? "", 8);
            int f = b.AddFrameType(4);
            int O(int i) => b.LocalOffset(i);
            b.MovwImm(0, O(2));
            if (left is null) b.MovwImm(-1, O(0));
            else b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, O(0));
            if (right is null) b.MovwImm(-1, O(1));
            else b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 8, O(1));
            b.Emit(op, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AIMM), O(1), O(0), 5);
            b.Ret();
            b.MovwImm(1, O(2)); b.Ret();
            var m = DisModule.Load(b.Build(0, f, 32), ws);
            var vm = new DisVm(ws);
            var r = vm.Run(m, 100000, []);
            Assert.Equal(0, r.ExitCode);
            return vm.Layout.ReadWord(r.EntryFrame.Data, O(2)) != 0;
        }
        Assert.True(Eval(Opcode.IBEQC, "a", "a"));
        Assert.False(Eval(Opcode.IBEQC, "a", "b"));
        Assert.True(Eval(Opcode.IBNEC, "a", "b"));
        Assert.False(Eval(Opcode.IBNEC, "a", "a"));
        Assert.True(Eval(Opcode.IBLTC, "a", "b"));
        Assert.False(Eval(Opcode.IBLTC, "a", "a"));
        Assert.False(Eval(Opcode.IBLTC, "b", "a"));
        Assert.True(Eval(Opcode.IBLEC, "a", "a"));
        Assert.True(Eval(Opcode.IBLEC, "a", "b"));
        Assert.False(Eval(Opcode.IBLEC, "b", "a"));
        Assert.True(Eval(Opcode.IBGTC, "b", "a"));
        Assert.False(Eval(Opcode.IBGTC, "a", "a"));
        Assert.False(Eval(Opcode.IBGTC, "a", "b"));
        Assert.True(Eval(Opcode.IBGEC, "a", "a"));
        Assert.True(Eval(Opcode.IBGEC, "b", "a"));
        Assert.False(Eval(Opcode.IBGEC, "a", "b"));
        Assert.True(Eval(Opcode.IBEQC, null, null));
        Assert.True(Eval(Opcode.IBEQC, null, ""));
        Assert.True(Eval(Opcode.IBEQC, "", null));
        Assert.True(Eval(Opcode.IBLTC, null, "a"));
        Assert.True(Eval(Opcode.IBGTC, "a", null));
    }
}


public sealed class DisVmAltOpcodeTests
{
    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Nonblocking_alt_receive_and_send_ready_and_not_ready(WordSize ws)
    {
        int w = (int)ws / 8;
        int RunReceive(bool sendValue, bool nonBlocking)
        {
            var b = new TestModuleBuilder(ws);
            int f = b.AddFrameType(24);
            int O(int i) => b.LocalOffset(i);
            b.Newcw(1, O(0));
            if (sendValue) { b.MovwImm(7, O(1)); b.Send(O(1), O(0)); }
            int t = 10;
            b.MovwImm(0, O(t)); b.MovwImm(1, O(t + 1));
            b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(0), O(t + 2));
            b.Emit(Opcode.ILEA, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(14), O(t + 3));
            b.MovwImm(99, O(14));
            b.MovwImm(9, O(15));
            b.Emit(nonBlocking ? Opcode.INBALT : Opcode.IALT,
                VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(t), O(15));
            b.Ret();
            var m = DisModule.Load(b.Build(0, f, 0), ws);
            var vm = new DisVm(ws);
            var r = vm.Run(m, 100000, []);
            Assert.Equal(0, r.ExitCode);
            Assert.Equal(sendValue ? 0 : 1, vm.Layout.ReadWord(r.EntryFrame.Data, O(15)));
            Assert.Equal(sendValue ? 7 : 99, vm.Layout.ReadWord(r.EntryFrame.Data, O(14)));
            return 0;
        }
        RunReceive(true, true);
        RunReceive(false, true);

        int RunSend(int cap, bool nonBlocking)
        {
            var b = new TestModuleBuilder(ws);
            int f = b.AddFrameType(24);
            int O(int i) => b.LocalOffset(i);
            b.Newcw(cap, O(0));
            int t = 10;
            b.MovwImm(1, O(t)); b.MovwImm(0, O(t + 1));
            b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(0), O(t + 2));
            b.Emit(Opcode.ILEA, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(14), O(t + 3));
            b.MovwImm(42, O(14));
            b.MovwImm(9, O(15));
            b.Emit(nonBlocking ? Opcode.INBALT : Opcode.IALT,
                VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(t), O(15));
            if (cap == 1)
                b.Emit(Opcode.IRECV, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(0), O(16));
            b.Ret();
            var m = DisModule.Load(b.Build(0, f, 0), ws);
            var vm = new DisVm(ws);
            var r = vm.Run(m, 100000, []);
            Assert.Equal(0, r.ExitCode);
            // cap=1 send case is ready (case index 0); cap=0 unbuffered send is not ready (total=1).
            Assert.Equal(cap == 1 ? 0 : 1, vm.Layout.ReadWord(r.EntryFrame.Data, O(15)));
            if (cap == 1) Assert.Equal(42, vm.Layout.ReadWord(r.EntryFrame.Data, O(16)));
            else Assert.Equal(0, vm.Layout.ReadWord(r.EntryFrame.Data, O(16)));
            return 0;
        }
        RunSend(1, true);
        RunSend(0, true);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Alt_array_of_channels_writes_selected_index(WordSize ws)
    {
        var b = new TestModuleBuilder(ws);
        int w = b.Word;
        int elem = b.AddType(w);
        int f = b.AddFrameType(32);
        int O(int i) => b.LocalOffset(i);
        b.Newcw(1, O(0));
        b.Newcw(1, O(1));
        b.MovwImm(23, O(2)); b.Send(O(2), O(1)); // second channel ready
        // Array of the two channel handles.
        b.Newa(elem, 2, O(3));
        b.Emit(Opcode.IMOVW, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AIND_AFP), O(0), O(3), 0);
        b.Emit(Opcode.IMOVW, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AIND_AFP), O(1), O(3), w);
        int t = 10;
        b.MovwImm(0, O(t)); b.MovwImm(1, O(t + 1));
        b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(3), O(t + 2));
        // For an array case the value token points to [index word, value word].
        b.Emit(Opcode.ILEA, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(20), O(t + 3));
        b.MovwImm(77, O(21));
        b.Emit(Opcode.INBALT, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(t), O(15));
        b.Ret();
        var m = DisModule.Load(b.Build(0, f, 0), ws);
        var vm = new DisVm(ws);
        var r = vm.Run(m, 100000, []);
        Assert.Equal(0, r.ExitCode);
        var ly = vm.Layout; var d = r.EntryFrame.Data;
        Assert.Equal(0, ly.ReadWord(d, O(15))); // case index (single ALT case)
        Assert.Equal(1, ly.ReadWord(d, O(20))); // selected channel array index
        Assert.Equal(23, ly.ReadWord(d, O(21))); // received value
    }
}

public sealed class DisVmBlockingAltTests
{
    [Theory]
    [InlineData(WordSize.Bits32, false)]
    [InlineData(WordSize.Bits64, false)]
    [InlineData(WordSize.Bits64, true)]
    public async Task Blocking_alt_parks_then_accepts_spawned_sender_value(WordSize ws, bool async)
    {
        var b = new TestModuleBuilder(ws);
        int w = b.Word;
        int entry = b.AddFrameType(24);
        int child = b.AddFrameType(4);
        int e0 = b.LocalOffset(0), e1 = b.LocalOffset(1);
        int c0 = b.LocalOffset(0), c1 = b.LocalOffset(1);
        int O(int i) => b.LocalOffset(i);
        int t = 10;
        // Parent: channel O0, spawn child sender, then blocking IALT receive.
        b.Newcw(0, O(0));
        b.Frame(child, O(1));
        b.MovwFpToIndirect(O(0), O(1), c0);
        b.Spawn(O(1), 12);
        b.MovwImm(0, O(t)); b.MovwImm(1, O(t + 1));
        b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(0), O(t + 2));
        b.Emit(Opcode.ILEA, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(14), O(t + 3));
        b.MovwImm(99, O(14));
        b.MovwImm(9, O(15));
        b.Emit(Opcode.IALT, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(t), O(15));
        b.Ret();
        Assert.Equal(12, b.InstructionCount);
        // Child at pc 12: send 42 then return.
        b.MovwImm(42, c1);
        b.Send(c1, c0);
        b.Ret();
        var m = DisModule.Load(b.Build(0, entry, 0), ws);
        var vm = new DisVm(ws);
        var r = async ? await vm.RunAsync(m, 200000, []) : vm.Run(m, 200000, []);
        Assert.Equal(0, r.ExitCode);
        Assert.Equal(42, vm.Layout.ReadWord(r.EntryFrame.Data, O(14)));
        Assert.Equal(0, vm.Layout.ReadWord(r.EntryFrame.Data, O(15)));
        Assert.Empty(vm.Faults);
        var alts = (System.Collections.IList)typeof(DisVm).GetField("_alts",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(vm)!;
        Assert.Empty(alts.Cast<object>());
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Inbalt_errors_and_non_channel_cases(WordSize ws)
    {
        // Invalid value address token.
        var b = new TestModuleBuilder(ws);
        int f = b.AddFrameType(16);
        int O(int i) => b.LocalOffset(i);
        // Need a valid channel handle for table channel token.
        b.Newcw(0, O(0));
        int t = 4;
        b.MovwImm(0, O(t)); b.MovwImm(1, O(t + 1));
        b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(0), O(t + 2));
        b.MovwImm(1234, O(t + 3)); // not an encoded address token
        b.Emit(Opcode.INBALT, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(t), O(12));
        b.Ret();
        var m = DisModule.Load(b.Build(0, f, 0), ws);
        var ex = Assert.Throws<DisRuntimeException>(() => new DisVm(ws).Run(m, 100000, []));
        Assert.Equal("ALT table has an invalid value address", ex.Message);

        // Negative case count.
        var b2 = new TestModuleBuilder(ws); int f2 = b2.AddFrameType(16);
        int O2(int i) => b2.LocalOffset(i);
        t = 4;
        b2.MovwImm(-1, O2(t)); b2.MovwImm(0, O2(t + 1));
        b2.Emit(Opcode.INBALT, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O2(t), O2(12));
        b2.Ret();
        var m2 = DisModule.Load(b2.Build(0, f2, 0), ws);
        var ex2 = Assert.Throws<DisRuntimeException>(() => new DisVm(ws).Run(m2, 100000, []));
        Assert.Equal("ALT has a negative case count", ex2.Message);

        // Case channel not a channel (single or array element).
        var b3 = new TestModuleBuilder(ws); int f3 = b3.AddFrameType(16);
        int O3(int i) => b3.LocalOffset(i);
        t = 4;
        b3.MovwImm(0, O3(t)); b3.MovwImm(1, O3(t + 1));
        b3.MovwImm(-1, O3(t + 2)); // nil channel handle
        b3.Emit(Opcode.ILEA, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O3(8), O3(t + 3));
        b3.Emit(Opcode.INBALT, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O3(t), O3(12));
        b3.Ret();
        var m3 = DisModule.Load(b3.Build(0, f3, 0), ws);
        var ex3 = Assert.Throws<DisRuntimeException>(() => new DisVm(ws).Run(m3, 100000, []));
        Assert.Equal("ALT case is not a channel", ex3.Message);
    }
}

public sealed class DisVmConversionAndMoveBoundsTests
{
    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void String_to_numeric_nil_invalid_and_valid(WordSize ws)
    {
        var b = new TestModuleBuilder(ws);
        b.AddType(80);
        b.AddDefS("-42", 0);
        b.AddDefS("3.25", 8);
        b.AddDefS("nope", 16);
        int f = b.AddFrameType(24);
        int O(int i) => b.LocalOffset(i);
        b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, O(0));
        b.Emit(Opcode.ICVTCL, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(0), O(2));
        b.MovwImm(-1, O(4));
        b.Emit(Opcode.ICVTCL, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(4), O(6));
        b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 8, O(8));
        b.Emit(Opcode.ICVTCF, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(8), O(10));
        b.MovwImm(-1, O(12));
        b.Emit(Opcode.ICVTCF, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(12), O(14));
        b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 16, O(16));
        b.Emit(Opcode.ICVTCL, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(16), O(18));
        b.Emit(Opcode.ICVTCF, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(16), O(20));
        b.Ret();
        var m = DisModule.Load(b.Build(0, f, 80), ws);
        var vm = new DisVm(ws);
        var r = vm.Run(m, 100000, []);
        Assert.Equal(0, r.ExitCode);
        var ly = vm.Layout; var d = r.EntryFrame.Data;
        Assert.Equal(-42L, ly.ReadBig(d, O(2)));
        Assert.Equal(0L, ly.ReadBig(d, O(6)));
        Assert.Equal(3.25, ly.ReadReal(d, O(10)));
        Assert.Equal(0.0, ly.ReadReal(d, O(14)));
        Assert.Equal(0L, ly.ReadBig(d, O(18)));
        Assert.Equal(0.0, ly.ReadReal(d, O(20)));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Movmp_bounds_and_slice_copy_bounds(WordSize ws)
    {
        // Source frame slot near the end cannot supply a 16-byte record.
        var b = new TestModuleBuilder(ws);
        b.AddType(16);
        int f = b.AddFrameType(2);
        int O(int i) => b.LocalOffset(i);
        b.Emit(Opcode.IMOVMP, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 0, O(1), O(0));
        b.Ret();
        var m = DisModule.Load(b.Build(0, f, 16), ws);
        var ex = Assert.Throws<DisRuntimeException>(() => new DisVm(ws).Run(m, 100000, []));
        Assert.Equal("MOVMP out of bounds", ex.Message);

        // Destination frame slot near the end cannot receive a 16-byte record.
        var b2 = new TestModuleBuilder(ws);
        b2.AddType(16);
        int f2 = b2.AddFrameType(2);
        int O2(int i) => b2.LocalOffset(i);
        b2.Emit(Opcode.IMOVMP, VmOp.Add(VmOp.AXIMM, VmOp.AMP, VmOp.AFP), 0, 0, O2(1));
        b2.Ret();
        var m2 = DisModule.Load(b2.Build(0, f2, 16), ws);
        var ex2 = Assert.Throws<DisRuntimeException>(() => new DisVm(ws).Run(m2, 100000, []));
        Assert.Equal("MOVMP out of bounds", ex2.Message);
    }
}

public sealed class DisVmHandleZeroOpcodeTests
{
    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Handle_zero_is_valid_not_nil_for_arrays_strings_and_lists(WordSize ws)
    {
        int w = (int)ws / 8;
        // Module data allocates the byte array first, giving it handle 0.
        var b = new TestModuleBuilder(ws);
        b.AddType(w);
        int byteType = b.AddType(1);
        b.AddDefA(byteType, 3, 0);
        int f = b.AddFrameType(8);
        int O(int i) => b.LocalOffset(i);
        b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, O(0));
        b.Emit(Opcode.ILENA, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(0), O(1));
        b.MovwImm(0, O(2)); b.MovwImm(2, O(3));
        b.Emit(Opcode.ISLICEA, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), O(3), O(2), O(0));
        b.Emit(Opcode.ILENA, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(0), O(4));
        b.Emit(Opcode.ICVTAC, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(0), O(5));
        b.Ret();
        var m = DisModule.Load(b.Build(0, f, w), ws);
        var vm = new DisVm(ws);
        var r = vm.Run(m, 100000, []);
        Assert.Equal(0, r.ExitCode);
        Assert.Equal(3, vm.Layout.ReadWord(r.EntryFrame.Data, O(1)));
        Assert.Equal(2, vm.Layout.ReadWord(r.EntryFrame.Data, O(4)));
        Assert.True(vm.Layout.ReadHandle(r.EntryFrame.Data, O(5)) >= 0);

        // First heap object is a string handle 0.
        var sb = new TestModuleBuilder(ws);
        sb.AddType(w);
        sb.AddDefS("xy", 0);
        int sf = sb.AddFrameType(4);
        int SO(int i) => sb.LocalOffset(i);
        sb.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, SO(0));
        sb.Emit(Opcode.ILENC, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), SO(0), SO(1));
        sb.Ret();
        var sm = DisModule.Load(sb.Build(0, sf, w), ws);
        var svm = new DisVm(ws);
        var sr = svm.Run(sm, 100000, []);
        Assert.Equal(2, svm.Layout.ReadWord(sr.EntryFrame.Data, SO(1)));

        // First heap object is a list handle 0; ITAIL and ICONSP treat it as live.
        var lb = new TestModuleBuilder(ws);
        int lf = lb.AddFrameType(8);
        int LO(int i) => lb.LocalOffset(i);
        lb.MovwImm(-1, LO(0));
        lb.MovwImm(7, LO(1));
        lb.Emit(Opcode.ICONSW, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), LO(1), LO(0));
        lb.Emit(Opcode.ITAIL, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), LO(0), LO(2));
        lb.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), LO(0), LO(3));
        lb.Emit(Opcode.ICONSP, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), LO(3), LO(0));
        lb.Emit(Opcode.ITAIL, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), LO(0), LO(4));
        lb.Emit(Opcode.IHEADP, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), LO(0), LO(5));
        lb.Ret();
        var lm = DisModule.Load(lb.Build(0, lf, 0), ws);
        var lvm = new DisVm(ws);
        var lr = lvm.Run(lm, 100000, []);
        Assert.Equal(0, lr.ExitCode);
        Assert.Equal(-1, lvm.Layout.ReadHandle(lr.EntryFrame.Data, LO(2)));
        Assert.Equal(0, lvm.Layout.ReadHandle(lr.EntryFrame.Data, LO(4)));
        Assert.Equal(0, lvm.Layout.ReadHandle(lr.EntryFrame.Data, LO(5)));
    }
}

public sealed class DisVmAltArrayIndexZeroTests
{
    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Alt_array_selected_index_zero_is_written(WordSize ws)
    {
        var b = new TestModuleBuilder(ws);
        int w = b.Word;
        int elem = b.AddType(w);
        int f = b.AddFrameType(32);
        int O(int i) => b.LocalOffset(i);
        b.Newcw(1, O(0));
        b.MovwImm(31, O(2)); b.Send(O(2), O(0));
        b.Newa(elem, 1, O(3));
        b.Emit(Opcode.IMOVW, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AIND_AFP), O(0), O(3), 0);
        int t = 10;
        b.MovwImm(0, O(t)); b.MovwImm(1, O(t + 1));
        b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(3), O(t + 2));
        b.Emit(Opcode.ILEA, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(20), O(t + 3));
        b.MovwImm(7, O(20)); b.MovwImm(77, O(21)); b.MovwImm(9, O(15));
        b.Emit(Opcode.INBALT, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(t), O(15));
        b.Ret();
        var m = DisModule.Load(b.Build(0, f, 0), ws);
        var vm = new DisVm(ws);
        var r = vm.Run(m, 100000, []);
        Assert.Equal(0, r.ExitCode);
        var ly = vm.Layout; var d = r.EntryFrame.Data;
        Assert.Equal(0, ly.ReadWord(d, O(15)));
        Assert.Equal(0, ly.ReadWord(d, O(20)));
        Assert.Equal(31, ly.ReadWord(d, O(21)));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Alt_array_element_not_channel_error(WordSize ws)
    {
        var b = new TestModuleBuilder(ws);
        int w = b.Word;
        int elem = b.AddType(w);
        int f = b.AddFrameType(16);
        int O(int i) => b.LocalOffset(i);
        b.Newa(elem, 1, O(0));
        int t = 4;
        b.MovwImm(0, O(t)); b.MovwImm(1, O(t + 1));
        b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(0), O(t + 2));
        b.Emit(Opcode.ILEA, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(8), O(t + 3));
        b.Emit(Opcode.INBALT, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(t), O(12));
        b.Ret();
        var m = DisModule.Load(b.Build(0, f, 0), ws);
        var ex = Assert.Throws<DisRuntimeException>(() => new DisVm(ws).Run(m, 100000, []));
        Assert.Equal("ALT array element is not a channel", ex.Message);
    }
}

public sealed class DisVmAltBlockingVariantsTests
{
    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Blocking_alt_recv_wakes_sender_to_send_done_marker(WordSize ws)
    {
        var b = new TestModuleBuilder(ws);
        int w = b.Word;
        int entry = b.AddFrameType(24);
        int child = b.AddFrameType(4);
        int E(int i) => b.LocalOffset(i);
        int c0 = b.LocalOffset(0), c1 = b.LocalOffset(1), c2 = b.LocalOffset(2), c3 = b.LocalOffset(3);
        b.Newcw(0, E(0)); // value channel
        b.Newcw(0, E(1)); // done channel
        b.Frame(child, E(2));
        b.MovwFpToIndirect(E(0), E(2), c0);
        b.MovwFpToIndirect(E(1), E(2), c1);
        b.Spawn(E(2), 15);
        int t = 10;
        b.MovwImm(0, E(t)); b.MovwImm(1, E(t + 1));
        b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), E(0), E(t + 2));
        b.Emit(Opcode.ILEA, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), E(14), E(t + 3));
        b.MovwImm(99, E(14));
        b.MovwImm(9, E(15));
        b.Emit(Opcode.IALT, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), E(t), E(15));
        b.Emit(Opcode.IRECV, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), E(1), E(16));
        b.Ret();
        Assert.Equal(15, b.InstructionCount);
        b.MovwImm(42, c2);
        b.Send(c2, c0);
        b.MovwImm(99, c3);
        b.Send(c3, c1);
        b.Ret();
        var m = DisModule.Load(b.Build(0, entry, 0), ws);
        var vm = new DisVm(ws);
        var r = vm.Run(m, 200000, []);
        Assert.Equal(0, r.ExitCode);
        var ly = vm.Layout; var d = r.EntryFrame.Data;
        Assert.Equal(42, ly.ReadWord(d, E(14)));
        Assert.Equal(0, ly.ReadWord(d, E(15)));
        Assert.Equal(99, ly.ReadWord(d, E(16)));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Blocking_alt_send_wakes_blocked_receiver_with_value(WordSize ws)
    {
        var b = new TestModuleBuilder(ws);
        int w = b.Word;
        int entry = b.AddFrameType(24);
        int child = b.AddFrameType(4);
        int E(int i) => b.LocalOffset(i);
        int c0 = b.LocalOffset(0), c1 = b.LocalOffset(1), c2 = b.LocalOffset(2);
        b.Newcw(0, E(0));
        b.Newcw(0, E(1));
        b.Frame(child, E(2));
        b.MovwFpToIndirect(E(0), E(2), c0);
        b.MovwFpToIndirect(E(1), E(2), c1);
        b.Spawn(E(2), 15);
        int t = 10;
        b.MovwImm(1, E(t)); b.MovwImm(0, E(t + 1));
        b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), E(0), E(t + 2));
        b.Emit(Opcode.ILEA, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), E(14), E(t + 3));
        b.MovwImm(42, E(14));
        b.MovwImm(9, E(15));
        b.Emit(Opcode.IALT, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), E(t), E(15));
        b.Emit(Opcode.IRECV, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), E(1), E(16));
        b.Ret();
        Assert.Equal(15, b.InstructionCount);
        b.Emit(Opcode.IRECV, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), c0, c2);
        b.Send(c2, c1);
        b.Ret();
        var m = DisModule.Load(b.Build(0, entry, 0), ws);
        var vm = new DisVm(ws);
        var r = vm.Run(m, 200000, []);
        Assert.Equal(0, r.ExitCode);
        var ly = vm.Layout; var d = r.EntryFrame.Data;
        Assert.Equal(0, ly.ReadWord(d, E(15)));
        Assert.Equal(42, ly.ReadWord(d, E(16)));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Alternate_buffered_receive_leaves_next_value(WordSize ws)
    {
        var b = new TestModuleBuilder(ws);
        int f = b.AddFrameType(24);
        int O(int i) => b.LocalOffset(i);
        b.Newcw(2, O(0));
        b.MovwImm(11, O(1)); b.Send(O(1), O(0));
        b.MovwImm(22, O(2)); b.Send(O(2), O(0));
        int t = 10;
        b.MovwImm(0, O(t)); b.MovwImm(1, O(t + 1));
        b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(0), O(t + 2));
        b.Emit(Opcode.ILEA, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(14), O(t + 3));
        b.MovwImm(9, O(15));
        b.Emit(Opcode.INBALT, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(t), O(15));
        b.Emit(Opcode.IRECV, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(0), O(16));
        b.Ret();
        var m = DisModule.Load(b.Build(0, f, 0), ws);
        var vm = new DisVm(ws);
        var r = vm.Run(m, 100000, []);
        Assert.Equal(0, r.ExitCode);
        var ly = vm.Layout; var d = r.EntryFrame.Data;
        Assert.Equal(0, ly.ReadWord(d, O(15)));
        Assert.Equal(11, ly.ReadWord(d, O(14)));
        Assert.Equal(22, ly.ReadWord(d, O(16)));
    }
}

public sealed class DisVmChannelCopyBoundaryTests
{
    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Zero_size_and_mp_offset_zero_channel_values(WordSize ws)
    {
        int w = (int)ws / 8;
        // Zero-size raw channel send/recv is allowed (size 0 is not negative).
        var zb = new TestModuleBuilder(ws);
        int zf = zb.AddFrameType(8);
        int Z(int i) => zb.LocalOffset(i);
        zb.MovwImm(0, Z(1)); // size 0
        zb.MovwImm(7, Z(0));
        zb.Emit(Opcode.INEWCM, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 1, Z(1), Z(0));
        zb.MovwImm(123, Z(2));
        zb.Send(Z(2), Z(0));
        zb.Emit(Opcode.IRECV, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), Z(0), Z(3));
        zb.Ret();
        var zm = DisModule.Load(zb.Build(0, zf, 0), ws);
        Assert.Equal(0, new DisVm(ws).Run(zm, 100000).ExitCode);

        // Send from MP offset 0 and receive into MP offset 0.
        var b = new TestModuleBuilder(ws);
        b.AddType(w);
        for (int i = 0; i < w; i++) b.AddDefB((byte)(0x11 * (i + 1)), i);
        int f = b.AddFrameType(10);
        int O(int i) => b.LocalOffset(i);
        b.MovwImm(w, O(1)); b.MovwImm(7, O(0));
        b.Emit(Opcode.INEWCM, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 1, O(1), O(0));
        // ISEND source mode AMP offset 0, dest AFP channel slot.
        b.Emit(Opcode.ISEND, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, O(0));
        b.Ret();
        var m = DisModule.Load(b.Build(0, f, w), ws);
        var vm = new DisVm(ws);
        var r = vm.Run(m, 100000);
        Assert.Equal(0, r.ExitCode);
        // Receive that buffered value into MP offset 0 (destination AMP offset 0).
        var rb = new TestModuleBuilder(ws);
        rb.AddType(w);
        int rf = rb.AddFrameType(8);
        int R(int i) => rb.LocalOffset(i);
        rb.MovwImm(w, R(1)); rb.MovwImm(7, R(0));
        rb.Emit(Opcode.INEWCM, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 1, R(1), R(0));
        rb.MovwImm(0x1234abcd, R(2)); // will be overwritten? send value from R2 into channel
        rb.Send(R(2), R(0));
        rb.Emit(Opcode.IRECV, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AMP), R(0), 0);
        rb.Ret();
        var rm = DisModule.Load(rb.Build(0, rf, w), ws);
        var rvm = new DisVm(ws);
        var rr = rvm.Run(rm, 100000);
        Assert.Equal(0, rr.ExitCode);
        Assert.Equal(0x1234abcd, rvm.Layout.ReadWord(rr.ModuleData, 0));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Channel_copy_and_store_exact_fit_and_overflow(WordSize ws)
    {
        int w = (int)ws / 8;
        // Exact fit source is the last word slot of a two-local frame.
        var b = new TestModuleBuilder(ws);
        int f = b.AddFrameType(2);
        int O(int i) => b.LocalOffset(i);
        b.MovwImm(w, O(1)); b.MovwImm(7, O(0));
        b.Emit(Opcode.INEWCM, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 1, O(1), O(0));
        b.MovwImm(0x1357, O(1)); // last slot fills exactly to frame end
        b.Send(O(1), O(0));
        b.Emit(Opcode.IRECV, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(0), O(1));
        b.Ret();
        var m = DisModule.Load(b.Build(0, f, 0), ws);
        var vm = new DisVm(ws);
        var r = vm.Run(m, 100000);
        Assert.Equal(0, r.ExitCode);
        Assert.Equal(0x1357, vm.Layout.ReadWord(r.EntryFrame.Data, O(1)));

        // Source overflow by one word.
        var ob = new TestModuleBuilder(ws);
        int of = ob.AddFrameType(2);
        int OB(int i) => ob.LocalOffset(i);
        ob.MovwImm(2 * w, OB(1)); ob.MovwImm(7, OB(0));
        ob.Emit(Opcode.INEWCM, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 1, OB(1), OB(0));
        ob.Send(OB(1), OB(0));
        ob.Ret();
        var om = DisModule.Load(ob.Build(0, of, 0), ws);
        var oex = Assert.Throws<DisRuntimeException>(() => new DisVm(ws).Run(om, 100000));
        Assert.Equal("channel value out of range", oex.Message);

        // Destination overflow by one word.
        var db = new TestModuleBuilder(ws);
        int df = db.AddFrameType(4);
        int DB(int i) => db.LocalOffset(i);
        db.MovwImm(2 * w, DB(1)); db.MovwImm(7, DB(0));
        db.Emit(Opcode.INEWCM, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 1, DB(1), DB(0));
        db.MovwImm(5, DB(2));
        db.Send(DB(2), DB(0)); // channel has 2*w bytes
        // Last local slot is only w bytes from the end.
        db.Emit(Opcode.IRECV, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), DB(0), DB(3));
        db.Ret();
        var dm = DisModule.Load(db.Build(0, df, 0), ws);
        var dex = Assert.Throws<DisRuntimeException>(() => new DisVm(ws).Run(dm, 100000));
        Assert.Equal("channel destination out of range", dex.Message);
    }
}
