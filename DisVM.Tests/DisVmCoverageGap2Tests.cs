using System.Collections;
using System.Reflection;
using DisVM;

namespace DisVM.Tests;

public sealed class DisVmSchedulerClockCoverageTests
{
    private sealed class Host
    {
        public readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public DisNativeModule Module() => new DisNativeModule("Host")
            .Export("nap", (vm, frame) => vm.SleepCurrent(vm.ReadArgWord(frame, 0)))
            .Export("park", (vm, frame) => vm.BlockCurrentOn(Release.Task, () => { }))
            .Export("setclock", (vm, frame) =>
                typeof(DisVm).GetField("_clockMs", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(vm, 100000L));
    }

    [Theory]
    [InlineData(WordSize.Bits32, true)]
    [InlineData(WordSize.Bits64, true)]
    [InlineData(WordSize.Bits64, false)]
    public async Task Wait_due_uses_subtraction_and_min_with_large_clock(WordSize ws, bool async)
    {
        var b = new TestModuleBuilder(ws);
        int w = b.Word;
        b.AddType(w, 0x80);
        b.AddDefS("Host", 0);
        int entry = b.AddFrameType(12);
        int child = b.AddFrameType(3);
        int group = b.AddLinkage("nap", "park", "setclock");
        int E(int i) => b.LocalOffset(i);
        void Call(int fn, int arg)
        {
            b.Iload(0, group, E(0));
            b.Mframe(E(0), fn, E(1));
            if (fn == 0) b.MovwImmToIndirect(arg, E(1), 8 * w);
            b.Mcall(E(1), fn, E(0));
        }
        const int Nap = 0, Park = 1, SetClock = 2;
        Call(Park, 0); b.Ret(); // pc 0: child parked with pending host I/O
        int sleepPc = b.InstructionCount;
        Call(Nap, 5000); b.Ret(); // child sleeping until clock 105000
        int parentPc = b.InstructionCount;
        Call(SetClock, 0); // set clock to 100000
        b.Frame(child, E(2));
        b.Spawn(E(2), 0);
        b.Frame(child, E(2));
        b.Spawn(E(2), sleepPc);
        Call(Nap, 10); // main wakes at 100010; Min/Max and +/- clock differ
        b.Ret();
        var module = DisModule.Load(b.Build(parentPc, entry, w), ws);
        var vm = new DisVm(ws);
        var host = new Host();
        vm.RegisterNativeModule(host.Module());
        Task<DisExecutionResult> run = async ? vm.RunAsync(module) : Task.Run(() => vm.Run(module));
        DisExecutionResult r;
        try
        {
            r = await run.WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch (TimeoutException)
        {
            vm.Kill("test-timeout");
            try { await run.WaitAsync(TimeSpan.FromSeconds(1)); } catch { }
            throw;
        }
        Assert.Equal(0, r.ExitCode);
        Assert.Equal(100010, vm.CurrentTimeMs);
    }
}

public sealed class DisVmChannelAndOpcodeGapTests
{
    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Raw_channel_type_id_is_minus_one_and_newcmp_reports_unknown_type(WordSize ws)
    {
        var b = new TestModuleBuilder(ws);
        int f = b.AddFrameType(4);
        int O(int i) => b.LocalOffset(i);
        b.MovwImm(12, O(1));
        b.Emit(Opcode.INEWCM, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(1), O(0));
        b.Ret();
        var m = DisModule.Load(b.Build(0, f, 0), ws);
        var vm = new DisVm(ws);
        var r = vm.Run(m, 100000, []);
        Assert.Equal(0, r.ExitCode);
        var c = (DisChannel)vm.Heap.Resolve(vm.Layout.ReadHandle(r.EntryFrame.Data, O(0)))!;
        Assert.Equal(-1, c.ElementType!.Id);
        Assert.Equal(12, c.ElementType.Size);

        var ub = new TestModuleBuilder(ws);
        int uf = ub.AddFrameType(4);
        int U(int i) => ub.LocalOffset(i);
        ub.MovwImm(99, U(0));
        ub.Emit(Opcode.INEWCMP, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), U(0), U(1));
        ub.Ret();
        var uex = Assert.Throws<DisRuntimeException>(() =>
            new DisVm(ws).Run(DisModule.Load(ub.Build(0, uf, 0), ws)));
        Assert.Equal("NEWCMP unknown type 99", uex.Message);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Alt_array_send_case_is_ready_and_sends_value(WordSize ws)
    {
        var b = new TestModuleBuilder(ws);
        int w = b.Word;
        int elem = b.AddType(w);
        int f = b.AddFrameType(32);
        int O(int i) => b.LocalOffset(i);
        b.Newcw(1, O(0));
        b.Newa(elem, 1, O(1));
        b.Emit(Opcode.IMOVW, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AIND_AFP), O(0), O(1), 0);
        int t = 10;
        b.MovwImm(1, O(t)); b.MovwImm(0, O(t + 1)); // one send, no receive
        b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(1), O(t + 2));
        b.Emit(Opcode.ILEA, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(20), O(t + 3));
        b.MovwImm(0, O(20)); b.MovwImm(42, O(21));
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
        Assert.Equal(0, ly.ReadWord(d, O(20)));
        Assert.Equal(42, ly.ReadWord(d, O(16)));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Imovpc_copies_handle_and_headp_raw_nonzero_handle(WordSize ws)
    {
        int w = (int)ws / 8;
        var b = new TestModuleBuilder(ws);
        b.AddType(2 * w, 0xC0);
        b.AddDefS("a", 0);
        b.AddDefS("b", w);
        int f = b.AddFrameType(8);
        int O(int i) => b.LocalOffset(i);
        b.MovwImm(7, O(0));
        b.MovwImm(-1, O(1));
        b.MovwImm(-1, O(2));
        b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), w, O(3));
        b.Emit(Opcode.IMOVPC, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(0), O(1));
        b.Emit(Opcode.ICONSM, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), w, O(3), O(4));
        b.Emit(Opcode.IHEADP, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), O(4), O(2));
        b.Ret();
        var m = DisModule.Load(b.Build(0, f, 2 * w), ws);
        var vm = new DisVm(ws);
        var r = vm.Run(m, 100000, []);
        Assert.Equal(0, r.ExitCode);
        Assert.Equal(7, vm.Layout.ReadHandle(r.EntryFrame.Data, O(1)));
        Assert.Equal(1, vm.Layout.ReadHandle(r.EntryFrame.Data, O(2)));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Consm_zero_exact_fit_and_negative_size(WordSize ws)
    {
        int w = (int)ws / 8;
        var b = new TestModuleBuilder(ws);
        int f = b.AddFrameType(6);
        int O(int i) => b.LocalOffset(i);
        b.MovwImm(7, O(0));
        b.Emit(Opcode.ICONSM, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 0, O(0), O(1));
        // Last local is exactly the end of the frame data.
        int last = b.LocalOffset(5);
        b.Emit(Opcode.ICONSM, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), w, last, O(2));
        b.Ret();
        var r = new DisVm(ws).Run(DisModule.Load(b.Build(0, f, 0), ws), 100000, []);
        Assert.Equal(0, r.ExitCode);

        foreach (int n in new[] { -1, w + 1 })
        {
            var eb = new TestModuleBuilder(ws);
            int ef = eb.AddFrameType(6);
            int E(int i) => eb.LocalOffset(i);
            eb.MovwImm(7, E(0));
            eb.Emit(Opcode.ICONSM, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), n, E(5), E(1));
            eb.Ret();
            var ex = Assert.Throws<DisRuntimeException>(() =>
                new DisVm(ws).Run(DisModule.Load(eb.Build(0, ef, 0), ws), 100000, []));
            Assert.Equal("CONSM of invalid head", ex.Message);
        }
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Frame_without_source_type_and_unimplemented_opcode(WordSize ws)
    {
        var b = new TestModuleBuilder(ws);
        int f = b.AddFrameType(2);
        int O(int i) => b.LocalOffset(i);
        b.Emit(Opcode.IFRAME, 0x19, O(0)); // source mode 3 has no Source1
        b.Ret();
        var ex = Assert.Throws<DisRuntimeException>(() =>
            new DisVm(ws).Run(DisModule.Load(b.Build(0, f, 0), ws)));
        Assert.Equal("FRAME without type", ex.Message);

        var ub = new TestModuleBuilder(ws);
        int uf = ub.AddFrameType(2);
        ub.Emit((Opcode)250, 0x3b);
        ub.Ret();
        var uex = Assert.Throws<DisExecutionException>(() =>
            new DisVm(ws).Run(DisModule.Load(ub.Build(0, uf, 0), ws)));
        Assert.Equal("pc 0 opcode 250 (250): opcode 250 is not implemented in this build (Test)",
            uex.Message);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Stale_handle_messages_include_nil_fallback(WordSize ws)
    {
        var lb = new TestModuleBuilder(ws);
        int lf = lb.AddFrameType(4);
        int L(int i) => lb.LocalOffset(i);
        lb.MovwImm(999, L(0));
        lb.Emit(Opcode.IHEADB, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), L(0), L(1));
        lb.Ret();
        var lex = Assert.Throws<DisRuntimeException>(() =>
            new DisVm(ws).Run(DisModule.Load(lb.Build(0, lf, 0), ws)));
        Assert.Equal("list operand is not a list (handle 999, nil, pc 1, Test)", lex.Message);

        var sb = new TestModuleBuilder(ws);
        int sf = sb.AddFrameType(4);
        int S(int i) => sb.LocalOffset(i);
        sb.MovwImm(999, S(0));
        sb.MovwImm(-1, S(1));
        sb.Emit(Opcode.IBEQC, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AIMM), S(1), S(0), 5);
        sb.Ret();
        var sex = Assert.Throws<DisRuntimeException>(() =>
            new DisVm(ws).Run(DisModule.Load(sb.Build(0, sf, 0), ws)));
        Assert.Equal("string operand is not a string (handle 999, nil)", sex.Message);
    }
}
