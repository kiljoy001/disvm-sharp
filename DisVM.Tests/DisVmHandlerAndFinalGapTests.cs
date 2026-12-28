using System.Collections;
using System.Reflection;
using DisVM;

namespace DisVM.Tests;

public sealed class DisVmHandlerCoverageTests
{
    private static (DisModule Module, int Frame, Func<int, int> O) RaiseWithHandler(
        WordSize ws, int eoff, int defaultPc, params (string Name, int Pc)[] cases)
    {
        int w = (int)ws / 8;
        var b = new TestModuleBuilder(ws);
        b.AddType(w, 0x80);
        b.AddDefS("boom", 0);
        int f = b.AddFrameType(6, 0, 10); // slots 0 and 10 are pointer slots
        int O(int i) => b.LocalOffset(i);
        b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, O(0)); // pc 0
        b.Raise(O(0)); // pc 1
        b.Ret(); // pc 2
        b.MovwImm(7, O(2)); // pc 3
        b.Ret(); // pc 4
        b.AddHandler(eoff, 1, 2, defaultPc, cases);
        return (DisModule.Load(b.Build(0, f, w), ws), f, O);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Handler_lower_upper_boundaries_and_target_zero(WordSize ws)
    {
        int w = (int)ws / 8;
        DisModule BoundaryModule(int pc1, int pc2, int defaultPc)
        {
            var b = new TestModuleBuilder(ws);
            b.AddType(w, 0x80);
            b.AddDefS("boom", 0);
            int f = b.AddFrameType(4);
            int O(int i) => b.LocalOffset(i);
            b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, O(0)); // pc 0
            b.Raise(O(0)); // pc 1
            b.Ret(); // pc 2
            b.MovwImm(1, O(1)); // pc 3
            b.Ret(); // pc 4
            b.AddHandler(-1, pc1, pc2, defaultPc);
            return DisModule.Load(b.Build(0, f, w), ws);
        }
        // Lower boundary is inclusive: pc1 == raise pc catches.
        var lower = new DisVm(ws).Run(BoundaryModule(1, 2, 3), 10000, []);
        Assert.Null(lower.ExitMessage);
        Assert.Equal(1, new DisVm(ws).Layout.ReadWord(lower.EntryFrame.Data, (5 + 1) * w));
        // Upper boundary is exclusive: raise at pc == pc2 is not caught.
        var upper = new DisVm(ws).Run(BoundaryModule(0, 1, 3), 10000, []);
        Assert.Equal("boom", upper.ExitMessage);
        // target pc 0 is valid: catch jumps to the Ret at pc 0.
        var tb = new TestModuleBuilder(ws);
        tb.AddType(w, 0x80);
        tb.AddDefS("boom", 0);
        int tf = tb.AddFrameType(4);
        int TO(int i) => tb.LocalOffset(i);
        tb.Ret(); // pc 0
        tb.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, TO(0)); // pc 1
        tb.Raise(TO(0)); // pc 2
        tb.Ret(); // pc 3
        tb.AddHandler(-1, 2, 3, 3, ("boom", 0));
        var target0 = new DisVm(ws).Run(DisModule.Load(tb.Build(1, tf, w), ws), 10000, []);
        Assert.Null(target0.ExitMessage);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Handler_cases_break_and_invalid_targets_continue(WordSize ws)
    {
        int w = (int)ws / 8;
        var b = new TestModuleBuilder(ws);
        b.AddType(w, 0x80);
        b.AddDefS("boom", 0);
        int f = b.AddFrameType(4);
        int O(int i) => b.LocalOffset(i);
        b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, O(0)); // pc 0
        b.Raise(O(0)); // pc 1
        b.Ret(); // pc 2
        b.MovwImm(1, O(1)); b.Ret(); // 3,4
        b.MovwImm(2, O(1)); b.Ret(); // 5,6
        b.MovwImm(3, O(1)); b.Ret(); // 7,8
        b.AddHandler(-1, 1, 2, 7, ("boom", 3), ("*", 5));
        var m = DisModule.Load(b.Build(0, f, w), ws);
        var vm = new DisVm(ws);
        var r = vm.Run(m, 10000, []);
        Assert.Null(r.ExitMessage);
        Assert.Equal(1, vm.Layout.ReadWord(r.EntryFrame.Data, O(1)));

        // Invalid default target continues searching and leaves the raise uncaught.
        foreach (int bad in new[] { -1 })
        {
            var (um, _, _) = RaiseWithHandler(ws, -1, bad);
            var ur = new DisVm(ws).Run(um, 10000, []);
            Assert.Equal("boom", ur.ExitMessage);
        }
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Handler_eoff_bounds_write_exception_string(WordSize ws)
    {
        int w = (int)ws / 8;
        int frameSize = 11 * w;
        int local2 = (5 + 2) * w;
        // Start boundary Eoff == 0 writes over slot 0.
        var (m0, _, _) = RaiseWithHandler(ws, 0, 3);
        var vm0 = new DisVm(ws);
        var r0 = vm0.Run(m0, 10000, []);
        Assert.Null(r0.ExitMessage);
        int h0 = vm0.Layout.ReadHandle(r0.EntryFrame.Data, 0);
        Assert.NotEqual(-1, h0);
        Assert.Equal("boom", ((DisString)vm0.Heap.Resolve(h0)!).ToString());
        Assert.Equal(7, vm0.Layout.ReadWord(r0.EntryFrame.Data, local2));

        // Exact last-slot boundary Eoff == frameSize - word.
        var (ml, _, _) = RaiseWithHandler(ws, frameSize - w, 3);
        var vml = new DisVm(ws);
        var rl = vml.Run(ml, 10000, []);
        int hl = vml.Layout.ReadHandle(rl.EntryFrame.Data, frameSize - w);
        Assert.NotEqual(-1, hl);
        Assert.Equal("boom", ((DisString)vml.Heap.Resolve(hl)!).ToString());

        // Negative and just-outside offsets are ignored without throwing.
        foreach (int bad in new[] { -1, frameSize - w + 1 })
        {
            var (mb, _, _) = RaiseWithHandler(ws, bad, 3);
            var vmb = new DisVm(ws);
            var rb = vmb.Run(mb, 10000, []);
            Assert.Null(rb.ExitMessage);
            Assert.Equal(7, vmb.Layout.ReadWord(rb.EntryFrame.Data, local2));
        }
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Handler_unwinds_to_caller_frame_and_restores_caller_mp(WordSize ws)
    {
        int w = (int)ws / 8;
        // B raises.
        var bb = new TestModuleBuilder(ws);
        bb.AddType(w, 0x80);
        bb.AddDefS("fail:b", 0);
        int bf = bb.AddFrameType(2);
        int BO(int i) => bb.LocalOffset(i);
        bb.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, BO(0));
        bb.Raise(BO(0));
        bb.Ret();
        bb.AddExternalLink(0, bf, 0, "run");
        var bmod = DisModule.Load(bb.Build(0, bf, w), ws);

        // A calls B and has a handler covering the call instruction.
        var ab = new TestModuleBuilder(ws);
        ab.AddType(3 * w, 0x80);
        ab.AddDefS("B", 0);
        ab.AddDefW(42, w);
        int af = ab.AddFrameType(4);
        int AO(int i) => ab.LocalOffset(i);
        ab.AddLinkage("run");
        ab.Iload(0, 0, AO(0)); // pc 0
        ab.Mframe(AO(0), 0, AO(1)); // pc 1
        ab.Mcall(AO(1), 0, AO(0)); // pc 2
        ab.Ret(); // pc 3
        ab.MovwMpToFp(w, AO(2)); // pc 4 handler target reads A's MP
        ab.Ret(); // pc 5
        ab.AddExternalLink(0, af, 0, "run");
        ab.AddHandler(-1, 2, 3, 4);
        var amod = DisModule.Load(ab.Build(0, af, 3 * w), ws);

        // Main calls A.
        var mb = new TestModuleBuilder(ws);
        mb.AddType(w, 0x80);
        mb.AddDefS("A", 0);
        int mf = mb.AddFrameType(4);
        int MO(int i) => mb.LocalOffset(i);
        mb.AddLinkage("run");
        mb.Iload(0, 0, MO(0));
        mb.Mframe(MO(0), 0, MO(1));
        mb.Mcall(MO(1), 0, MO(0));
        mb.Ret();
        var main = DisModule.Load(mb.Build(0, mf, w), ws);

        var vm = new DisVm(ws);
        vm.RegisterModule("B", bmod);
        vm.RegisterModule("A", amod);
        var r = vm.Run(main, 200000, []);
        Assert.Equal(0, r.ExitCode);
        Assert.Null(r.ExitMessage);
        var aframe = r.Frames.Values.Single(f => ReferenceEquals(f.Module, amod));
        var layout = vm.Layout;
        Assert.Equal(42, layout.ReadWord(aframe.Data, AO(2)));
    }
}

public sealed class DisVmPollAltAndFinalGapTests
{
    private static DisProcess MakeProcess(WordSize ws, DisVm vm, out DisModule module, ProcessState state)
    {
        int w = (int)ws / 8;
        var b = new TestModuleBuilder(ws);
        int f = b.AddFrameType(1);
        b.Ret();
        module = DisModule.Load(b.Build(0, f), ws);
        var type = module.GetType(f)!;
        var frame = new DisFrame(0x20000000, type, new byte[type.Size], module);
        return new DisProcess(0, module, Array.Empty<byte>(), frame, 0) { State = state };
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Poll_alts_removes_done_and_null_alt_processes(WordSize ws)
    {
        var poll = typeof(DisVm).GetMethod("PollAlts", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var field = typeof(DisVm).GetField("_alts", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var vm = new DisVm(ws);
        var alts = (IList)field.GetValue(vm)!;
        alts.Add(MakeProcess(ws, vm, out _, ProcessState.Done));
        Assert.False((bool)poll.Invoke(vm, null)!);
        Assert.Empty(alts.Cast<object>());

        var p = MakeProcess(ws, vm, out _, ProcessState.Alt);
        p.Alt = null;
        alts.Add(p);
        Assert.False((bool)poll.Invoke(vm, null)!);
        Assert.Empty(alts.Cast<object>());
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public async Task Async_run_covers_entry_args_jump_pc_and_frame_gc(WordSize ws)
    {
        int w = (int)ws / 8;
        // Empty args are allowed for a 9-word frame in async mode too.
        var sb = new TestModuleBuilder(ws);
        int sf = sb.AddFrameType(4);
        sb.Ret();
        var sm = DisModule.Load(sb.Build(0, sf), ws);
        var ar = await new DisVm(ws).RunAsync(sm, 1000, []);
        Assert.Equal(0, ar.ExitCode);
        var aex = await Assert.ThrowsAsync<DisRuntimeException>(() =>
            new DisVm(ws).RunAsync(sm, 1000, ["prog"]));
        Assert.StartsWith($"entry frame {9 * w} bytes is too small", aex.Message);

        // Jump to exact instruction count in async mode.
        var jb = new TestModuleBuilder(ws);
        int jf = jb.AddFrameType(2);
        jb.Jmp(1);
        var jm = DisModule.Load(jb.Build(0, jf), ws);
        var jex = await Assert.ThrowsAsync<DisRuntimeException>(() => new DisVm(ws).RunAsync(jm));
        Assert.Equal("pc 1 outside module code", jex.Message);

        // Exact 4096-frame GC threshold in async mode.
        var b = new TestModuleBuilder(ws);
        b.AddType(w, 0x80);
        b.AddDefS("Host", 0);
        int entry = b.AddFrameType(4);
        int childType = b.AddFrameType(1);
        int group = b.AddLinkage("fill");
        int E(int i) => b.LocalOffset(i);
        b.Iload(0, group, E(0));
        b.Mframe(E(0), 0, E(1));
        b.Mcall(E(1), 0, E(0));
        b.Ret();
        var module = DisModule.Load(b.Build(0, entry, w), ws);
        var host = new DisNativeModule("Host").Export("fill", (vm, frame) =>
        {
            var frames = (IDictionary)typeof(DisVm).GetField("_frames",
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(vm)!;
            var dt = module.GetType(childType)!;
            int need = 4096 - frames.Count;
            for (int i = 0; i < need; i++)
            {
                int h = 0x30000000 + i;
                frames[h] = new DisFrame(h, dt, new byte[dt.Size], module);
            }
        });
        var gvm = new DisVm(ws);
        gvm.RegisterNativeModule(host);
        typeof(DisVm).GetField("_nextGcLive", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(gvm, int.MaxValue);
        var gr = await gvm.RunAsync(module, 100000, []);
        Assert.Equal(0, gr.ExitCode);
        Assert.True(gvm.Heap.CollectionCount >= 1);
        Assert.True(gr.Frames.Count < 10);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Entry_context_slot_is_nil_even_without_pointer_map(WordSize ws)
    {
        int w = (int)ws / 8;
        var b = new TestModuleBuilder(ws);
        int f = b.AddFrameType(5); // no pointer map: slots start at zero
        b.Ret();
        var m = DisModule.Load(b.Build(0, f), ws);
        var vm = new DisVm(ws);
        var r = vm.Run(m, 1000, ["prog"]);
        Assert.Equal(0, r.ExitCode);
        Assert.Equal(-1, vm.Layout.ReadHandle(r.EntryFrame.Data, 8 * w));
        var list = (DisList)vm.Heap.Resolve(vm.Layout.ReadHandle(r.EntryFrame.Data, 9 * w))!;
        Assert.Equal("prog", list.Head.AsString.ToString());
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Allocate_frame_uses_incrementing_handles_and_native_size(WordSize ws)
    {
        int w = (int)ws / 8;
        var b = new TestModuleBuilder(ws);
        int f = b.AddFrameType(2);
        int O(int i) => b.LocalOffset(i);
        b.Frame(f, O(0));
        b.Frame(f, O(1));
        b.Ret();
        var vm = new DisVm(ws);
        var r = vm.Run(DisModule.Load(b.Build(0, f), ws), 1000, []);
        int h0 = vm.Layout.ReadHandle(r.EntryFrame.Data, O(0));
        int h1 = vm.Layout.ReadHandle(r.EntryFrame.Data, O(1));
        Assert.Equal(h0 + 1, h1);
        var nf = typeof(DisVm).GetMethod("NativeFrameType", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var type = (DisTypeDescriptor)nf.Invoke(vm, ["Host", "park"])!;
        Assert.Equal(Math.Max(256, 128 * w), type.Size);
        Assert.Equal(-1, type.Id);
        Assert.Empty(type.PointerMap);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Imframe_unloaded_and_negative_link_indices(WordSize ws)
    {
        int w = (int)ws / 8;
        var ub = new TestModuleBuilder(ws);
        ub.AddType(w, 0x80);
        ub.AddDefS("Target", 0);
        int uf = ub.AddFrameType(4);
        int U(int i) => ub.LocalOffset(i);
        ub.Emit(Opcode.ISELF, (3 << 3) | VmOp.AFP, U(0));
        ub.Emit(Opcode.IMFRAME, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 0, U(0), U(1));
        ub.Ret();
        var uex = Assert.Throws<DisRuntimeException>(() =>
            new DisVm(ws).Run(DisModule.Load(ub.Build(0, uf, w), ws), 100000, []));
        Assert.Equal("IMFRAME bad link index", uex.Message);

        var tb = new TestModuleBuilder(ws);
        tb.AddType(w, 0x80);
        int tf = tb.AddFrameType(2);
        tb.Ret();
        tb.AddExternalLink(0, tf, 0, "run");
        var target = DisModule.Load(tb.Build(0, tf, w), ws);
        var cb = new TestModuleBuilder(ws);
        cb.AddType(w, 0x80);
        cb.AddDefS("Target", 0);
        int cf = cb.AddFrameType(4);
        cb.AddLinkage("run");
        int C(int i) => cb.LocalOffset(i);
        cb.Iload(0, 0, C(0));
        cb.Emit(Opcode.IMFRAME, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), -1, C(0), C(1));
        cb.Ret();
        var vm = new DisVm(ws);
        vm.RegisterModule("Target", target);
        var bex = Assert.Throws<DisRuntimeException>(() =>
            vm.Run(DisModule.Load(cb.Build(0, cf, w), ws), 100000, []));
        Assert.Equal("IMFRAME bad link index", bex.Message);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void IcvtxX0_zero_writes_zero_and_shift_word_is_arithmetic(WordSize ws)
    {
        var b = new TestModuleBuilder(ws);
        int f = b.AddFrameType(4);
        int O(int i) => b.LocalOffset(i);
        b.MovwImm(3, O(0)); // a at TempWord(5) = local 0
        b.MovwImm(0, O(1)); // x
        b.MovwImm(-1, O(2)); // destination pre-set so a missing write is visible
        b.Emit(Opcode.ICVTXX0, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 2, O(1), O(2));
        b.Ret();
        var vm = new DisVm(ws);
        var r = vm.Run(DisModule.Load(b.Build(0, f, 0), ws), 1000, []);
        Assert.Equal(0, vm.Layout.ReadWord(r.EntryFrame.Data, O(2)));

        var sw = typeof(DisVm).GetMethod("ShiftWord", BindingFlags.Static | BindingFlags.NonPublic)!;
        Assert.Equal(-4, (int)sw.Invoke(null, [-8L, -1])!);
        var sl = typeof(DisVm).GetMethod("ShiftLong", BindingFlags.Static | BindingFlags.NonPublic)!;
        Assert.Equal(-4L, (long)sl.Invoke(null, [-8L, -1])!);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Negative_exponent_rounding_cases(WordSize ws)
    {
        var b = new TestModuleBuilder(ws);
        int f = b.AddFrameType(6);
        int O(int i) => b.LocalOffset(i);
        b.MovwImm(-2, O(0));
        b.MovwImm(-1, O(1));
        b.Emit(Opcode.IEXPW, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), O(0), O(1), O(2));
        b.Ret();
        var vm = new DisVm(ws);
        var r = vm.Run(DisModule.Load(b.Build(0, f, 0), ws), 1000, []);
        Assert.Equal(0, vm.Layout.ReadWord(r.EntryFrame.Data, O(2)));

        var lb = new TestModuleBuilder(ws);
        lb.AddType(8);
        lb.AddDefL(-2, 0);
        int lf = lb.AddFrameType(12);
        int L(int i) => lb.LocalOffset(i);
        lb.Emit(Opcode.IMOVL, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, L(2));
        lb.MovwImm(-1, L(1));
        lb.Emit(Opcode.IEXPL, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AFP), L(2), L(1), L(4));
        lb.Ret();
        var lvm = new DisVm(ws);
        var lr = lvm.Run(DisModule.Load(lb.Build(0, lf, 8), ws), 1000, []);
        Assert.Equal(0L, lvm.Layout.ReadBig(lr.EntryFrame.Data, L(4)));
    }
}

public sealed class DisVmFinalCoverageTests
{
    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Defs_out_of_range_and_ensure_zero_size_boundaries(WordSize ws)
    {
        int w = (int)ws / 8;
        var b = new TestModuleBuilder(ws);
        b.AddType(w, 0x80);
        b.AddDefS("x", 100);
        var m = DisModule.Load(b.Build(0, -1, w), ws);
        var ex = Assert.Throws<DisFormatException>(() => new DisVm(ws).CreateModuleData(m));
        Assert.Equal("module data initialiser out of range", ex.Message);

        var ensure = typeof(DisVm).GetMethod("Ensure", BindingFlags.Static | BindingFlags.NonPublic)!;
        foreach (var (off, size) in new[] { (-1, 4), (0, -1), (1, 8) })
        {
            var tie = Assert.Throws<TargetInvocationException>(() =>
                ensure.Invoke(null, [new byte[8], off, size]));
            var fex = Assert.IsType<DisFormatException>(tie.InnerException);
            Assert.Equal("module data initialiser out of range", fex.Message);
        }
        ensure.Invoke(null, [new byte[8], 0, 0]);
        ensure.Invoke(null, [new byte[8], 8, 0]);
        ensure.Invoke(null, [new byte[8], 0, 8]);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Mcall_unloaded_module_and_negative_link_errors(WordSize ws)
    {
        int w = (int)ws / 8;
        var ub = new TestModuleBuilder(ws);
        ub.AddType(w, 0x80);
        ub.AddDefS("Target", 0);
        int uf = ub.AddFrameType(6);
        int U(int i) => ub.LocalOffset(i);
        ub.Frame(uf, U(1));
        ub.Emit(Opcode.ISELF, (3 << 3) | VmOp.AFP, U(0));
        ub.Emit(Opcode.IMCALL, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 0, U(1), U(0));
        ub.Ret();
        var uex = Assert.Throws<DisRuntimeException>(() =>
            new DisVm(ws).Run(DisModule.Load(ub.Build(0, uf, w), ws), 100000, []));
        Assert.Equal("MCALL bad link index", uex.Message);

        var tb = new TestModuleBuilder(ws);
        tb.AddType(w, 0x80);
        int tf = tb.AddFrameType(2);
        tb.Ret();
        tb.AddExternalLink(0, tf, 0, "run");
        var target = DisModule.Load(tb.Build(0, tf, w), ws);

        var cb = new TestModuleBuilder(ws);
        cb.AddType(w, 0x80);
        cb.AddDefS("Target", 0);
        int cf = cb.AddFrameType(6);
        cb.AddLinkage("run");
        int C(int i) => cb.LocalOffset(i);
        cb.Iload(0, 0, C(0));
        cb.Frame(cf, C(1));
        cb.Emit(Opcode.IMCALL, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), -1, C(1), C(0));
        cb.Ret();
        var vm = new DisVm(ws);
        vm.RegisterModule("Target", target);
        var bex = Assert.Throws<DisRuntimeException>(() =>
            vm.Run(DisModule.Load(cb.Build(0, cf, w), ws), 100000, []));
        Assert.Equal("MCALL bad link index", bex.Message);
    }

    [Fact]
    public void Shift_word_logical_difference_at_33_bits()
    {
        var sw = typeof(DisVm).GetMethod("ShiftWord", BindingFlags.Static | BindingFlags.NonPublic)!;
        Assert.Equal(-1, (int)sw.Invoke(null, [-8L, -33])!);
    }
}
