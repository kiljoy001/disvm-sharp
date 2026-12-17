using System.Collections;
using System.Reflection;
using DisVM;

namespace DisVM.Tests;

public sealed class DisVmCoreApiCoverageTests
{
    private static object? Field(DisVm vm, string name)
        => typeof(DisVm).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(vm);
    private static void SetField(DisVm vm, string name, object value)
        => typeof(DisVm).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(vm, value);

    private static TestModuleBuilder SimpleRet(WordSize ws, out int frame, int locals = 4)
    {
        var b = new TestModuleBuilder(ws);
        frame = b.AddFrameType(locals);
        b.Ret();
        return b;
    }

    [Fact]
    public void LoadModule_registers_name_and_path_and_alias_registration()
    {
        string root = Directory.CreateTempSubdirectory("disvm-loadmod-").FullName;
        try
        {
            var b = new TestModuleBuilder(WordSize.Bits32);
            int frame = b.AddFrameType(4);
            b.Ret();
            string path = Path.Combine(root, "Test.dis");
            File.WriteAllBytes(path, b.Build(0, frame));
            var vm = new DisVm(WordSize.Bits32);
            var module = vm.LoadModule(path);
            Assert.True(vm.TryResolveModule("Test", out var byName));
            Assert.Same(module, byName);
            Assert.Same(module, vm.Modules[path]);
            var other = DisModule.Load(b.Build(0, frame), WordSize.Bits32, "other");
            vm.RegisterModule("/alias/Test.dis", other);
            Assert.True(vm.TryResolveModule("/alias/Test.dis", out var alias));
            Assert.Same(other, alias);
            Assert.True(vm.TryResolveModule("Test", out var named));
            Assert.Same(other, named);
        }
        finally { Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public async Task Entry_frame_errors_and_argument_layout_sync_and_async(WordSize ws)
    {
        int w = (int)ws / 8;
        // Missing entry frame type.
        var nb = new TestModuleBuilder(ws);
        var nm = DisModule.Load(nb.Build(0, -1), ws);
        var ex = Assert.Throws<DisRuntimeException>(() => new DisVm(ws).Run(nm));
        Assert.Equal("module Test has no entry frame type", ex.Message);
        var exa = await Assert.ThrowsAsync<DisRuntimeException>(() => new DisVm(ws).RunAsync(nm));
        Assert.Equal("module Test has no entry frame type", exa.Message);

        // Entry frame too small for args.
        var sb = new TestModuleBuilder(ws);
        int sf = sb.AddFrameType(4);
        sb.Ret();
        var sm = DisModule.Load(sb.Build(0, sf), ws);
        string syncMsg = $"entry frame {9 * w} bytes is too small for a {ws}-bit VM " +
            "(the .dis image was probably compiled for the other word size)";
        var exs = Assert.Throws<DisRuntimeException>(() => new DisVm(ws).Run(sm, 1000, ["prog"]));
        Assert.Equal(syncMsg, exs.Message);
        string asyncMsg = $"entry frame {9 * w} bytes is too small for a {ws}-bit VM";
        var exasync = await Assert.ThrowsAsync<DisRuntimeException>(() => new DisVm(ws).RunAsync(sm, 1000, ["prog"]));
        Assert.Equal(asyncMsg, exasync.Message);

        // Exactly 10 words is enough; slots 8 and 9 get context nil and the argv list.
        var b = new TestModuleBuilder(ws);
        int f = b.AddFrameType(5, 8, 9);
        b.Ret();
        var m = DisModule.Load(b.Build(0, f), ws);
        var evm = new DisVm(ws);
        var r = evm.Run(m, 1000, ["prog", "a", "b"]);
        Assert.Equal(0, r.ExitCode);
        Assert.Equal(-1, new WordLayout(ws).ReadHandle(r.EntryFrame.Data, 8 * w));
        var list = (DisList)evm.Heap.Resolve(new WordLayout(ws).ReadHandle(r.EntryFrame.Data, 9 * w))!;
        Assert.Equal("prog", list.Head.AsString.ToString());
        Assert.Equal("a", list.Tail!.Head.AsString.ToString());
        Assert.Equal("b", list.Tail.Tail!.Head.AsString.ToString());
        var eevm = new DisVm(ws);
        var empty = eevm.Run(m, 1000, []);
        Assert.Equal(-1, new WordLayout(ws).ReadHandle(empty.EntryFrame.Data, 9 * w));
        var aevm = new DisVm(ws);
        var arun = await aevm.RunAsync(m, 1000, ["prog", "z"]);
        Assert.Equal(0, arun.ExitCode);
        Assert.Equal(-1, new WordLayout(ws).ReadHandle(arun.EntryFrame.Data, 8 * w));
        var alist = (DisList)aevm.Heap.Resolve(new WordLayout(ws).ReadHandle(arun.EntryFrame.Data, 9 * w))!;
        Assert.Equal("prog", alist.Head.AsString.ToString());
        var aempty = await new DisVm(ws).RunAsync(m, 1000, []);
        Assert.Equal(-1, new WordLayout(ws).ReadHandle(aempty.EntryFrame.Data, 9 * w));

        // Minimal 5-word frame (no args) does not touch slots.
        var tb = new TestModuleBuilder(ws);
        int tf = tb.AddFrameType(1);
        tb.Ret();
        var tm = DisModule.Load(tb.Build(0, tf), ws);
        Assert.Equal(0, new DisVm(ws).Run(tm).ExitCode);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public async Task Budget_pc_and_reuse_cleanup_sync_and_async(WordSize ws)
    {
        var b = SimpleRet(ws, out int frame);
        var m = DisModule.Load(b.Build(0, frame), ws);
        var oneSync = new DisVm(ws).Run(m, 10);
        Assert.Equal(0, oneSync.ExitCode);
        Assert.Equal(1, oneSync.InstructionsExecuted);
        var oneAsync = await new DisVm(ws).RunAsync(m, 10);
        Assert.Equal(0, oneAsync.ExitCode);
        Assert.Equal(1, oneAsync.InstructionsExecuted);
        var bex = Assert.Throws<DisRuntimeException>(() => new DisVm(ws).Run(m, 0));
        Assert.Equal("instruction budget exceeded", bex.Message);
        var bexa = await Assert.ThrowsAsync<DisRuntimeException>(() => new DisVm(ws).RunAsync(m, 0));
        Assert.Equal("instruction budget exceeded", bexa.Message);

        // Out-of-range pcs after a jump.
        foreach (int target in new[] { -1, 5 })
        {
            var jb = new TestModuleBuilder(ws);
            int jf = jb.AddFrameType(2);
            jb.Build(0, jf); // silence unused warning? no
            var code = new TestModuleBuilder(ws);
            int cf = code.AddFrameType(2);
            code.Jmp(target);
            var jm = DisModule.Load(code.Build(0, cf), ws);
            string msg = $"pc {target} outside module code";
            var je = Assert.Throws<DisRuntimeException>(() => new DisVm(ws).Run(jm));
            Assert.Equal(msg, je.Message);
            var jea = await Assert.ThrowsAsync<DisRuntimeException>(() => new DisVm(ws).RunAsync(jm));
            Assert.Equal(msg, jea.Message);
        }

        // Faults and events in main Prog (raise and runtime fault).
        var rb = new TestModuleBuilder(ws);
        rb.AddType(w(ws));
        rb.AddDefS("fail:boom", 0);
        int rf = rb.AddFrameType(2);
        rb.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, rb.LocalOffset(0));
        rb.Raise(rb.LocalOffset(0));
        var rm = DisModule.Load(rb.Build(0, rf, w(ws)), ws);
        var rvm = new DisVm(ws);
        int events = 0; rvm.ProgFaulted += (_, _) => events++;
        var rr = rvm.Run(rm);
        Assert.Equal(1, rr.ExitCode); Assert.Equal("boom", rr.Status); Assert.Equal("fail:boom", rr.ExitMessage);
        Assert.Single(rvm.Faults); Assert.Equal(1, events);
        var avm = new DisVm(ws);
        int aevents = 0; avm.ProgFaulted += (_, _) => aevents++;
        var ar = await avm.RunAsync(rm);
        Assert.Equal(1, ar.ExitCode); Assert.Equal("boom", ar.Status);
        Assert.Single(avm.Faults); Assert.Equal(1, aevents);
        // Async non-fail raise keeps exit code 0.
        var nf = new TestModuleBuilder(ws);
        nf.AddType(w(ws));
        nf.AddDefS("boom", 0);
        int nff = nf.AddFrameType(2);
        nf.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), 0, nf.LocalOffset(0));
        nf.Raise(nf.LocalOffset(0));
        var nfr = await new DisVm(ws).RunAsync(DisModule.Load(nf.Build(0, nff, w(ws)), ws));
        Assert.Equal(0, nfr.ExitCode);
        Assert.Equal("boom", nfr.Status);

        var ub = new TestModuleBuilder(ws);
        int uf = ub.AddFrameType(4);
        int UO(int i) => ub.LocalOffset(i);
        ub.MovwImm(99, UO(0));
        ub.Emit(Opcode.INEW, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), UO(0), UO(1));
        var um = DisModule.Load(ub.Build(0, uf), ws);
        var uvm = new DisVm(ws);
        int uevents = 0; uvm.ProgFaulted += (_, _) => uevents++;
        var uex = Assert.Throws<DisRuntimeException>(() => uvm.Run(um));
        Assert.Equal("NEW unknown type 99", uex.Message);
        var ufault = Assert.Single(uvm.Faults);
        Assert.Equal("NEW unknown type 99", ufault.Message); Assert.Equal(1, uevents);
        var uavm = new DisVm(ws);
        int uaevents = 0; uavm.ProgFaulted += (_, _) => uaevents++;
        var uaex = await Assert.ThrowsAsync<DisRuntimeException>(() => uavm.RunAsync(um));
        Assert.Equal("NEW unknown type 99", uaex.Message);
        Assert.Single(uavm.Faults); Assert.Equal(1, uaevents);

        // Sync Run clears prior faults/frames/processes on repeated runs.
        var plain = DisModule.Load(SimpleRet(ws, out int pf).Build(0, pf), ws);
        var reuse = new DisVm(ws);
        reuse.Run(rm); // leaves one fault and frames
        var syncClean = reuse.Run(plain);
        Assert.Empty(reuse.Faults);
        Assert.Single(syncClean.Frames);
        reuse.Run(rm);
        var first = await reuse.RunAsync(plain);
        Assert.Empty(reuse.Faults);
        Assert.Single(first.Frames);
        Assert.Single((ICollection)Field(reuse, "_processes")!);
        // A main that spawns a child then returns leaves a Ready process queued.
        var spawn = new TestModuleBuilder(ws);
        int spChild = spawn.AddFrameType(2);
        int spEntry = spawn.AddFrameType(4);
        int S(int i) => spawn.LocalOffset(i);
        spawn.Frame(spChild, S(0));
        spawn.Spawn(S(0), 3);
        spawn.Ret();
        spawn.MovwImm(1, spawn.LocalOffset(0));
        spawn.Ret();
        var spawnM = DisModule.Load(spawn.Build(0, spEntry), ws);
        reuse.Run(spawnM);
        var afterSpawn = reuse.Run(plain);
        Assert.Equal(0, afterSpawn.ExitCode);
        Assert.Single(afterSpawn.Frames);
        // Add a pending task manually; the next run must clear it.
        var pending = (IDictionary)Field(reuse, "_pendingIo")!;
        pending[new TaskCompletionSource().Task] = (Action)(() => { });
        var second = await reuse.RunAsync(plain);
        Assert.Empty((ICollection)Field(reuse, "_pendingIo")!);
        Assert.Single(second.Frames);
        Assert.Single((ICollection)Field(reuse, "_processes")!);
    }

    private static int w(WordSize ws) => (int)ws / 8;

    [Fact]
    public void Exception_match_exact_wildcard_empty_and_nonmatching()
    {
        var mi = typeof(DisVm).GetMethod("ExceptionMatch", BindingFlags.Static | BindingFlags.NonPublic)!;
        bool Match(string p, string v) => (bool)mi.Invoke(null, [p, v])!;
        Assert.True(Match("boom", "boom"));
        Assert.True(Match("fail:*", "fail:any"));
        Assert.True(Match("*", "anything"));
        Assert.False(Match("", "nonempty"));
        Assert.False(Match("ab", "abc"));
        Assert.False(Match("fail:*", "other"));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public async Task Garbage_collection_thresholds_sync_and_async(WordSize ws)
    {
        var b = SimpleRet(ws, out int frame);
        var m = DisModule.Load(b.Build(0, frame), ws);
        var vm = new DisVm(ws);
        SetField(vm, "_nextGcLive", 0);
        var r = vm.Run(m);
        Assert.Equal(0, r.ExitCode);
        Assert.True(vm.Heap.CollectionCount >= 1);
        Assert.Equal(32768, (int)Field(vm, "_nextGcLive")!);

        var avm = new DisVm(ws);
        SetField(avm, "_nextGcLive", 0);
        var ar = await avm.RunAsync(m);
        Assert.Equal(0, ar.ExitCode);
        Assert.True(avm.Heap.CollectionCount >= 1);
        Assert.Equal(32768, (int)Field(avm, "_nextGcLive")!);

        // Force the frames >= 4096 branch while keeping the heap threshold high.
        // Loop 4095 times making a fresh frame; entry frame makes 4096.
        var fb = new TestModuleBuilder(ws);
        int child = fb.AddFrameType(1);
        int ef = fb.AddFrameType(4);
        int O(int i) => fb.LocalOffset(i);
        fb.MovwImm(0, O(0)); // counter
        // 0,1: start
        int loopStart = fb.InstructionCount;
        fb.Frame(child, O(1)); // frame slot
        fb.AddwImm(O(0), 1, O(0));
        fb.MovwImm(4095, O(2));
        fb.Emit(Opcode.IBLTW, VmOp.Add(VmOp.AXINF, VmOp.AFP, VmOp.AIMM), O(2), O(0), loopStart);
        fb.Ret();
        var fm = DisModule.Load(fb.Build(0, ef), ws);
        var fvm = new DisVm(ws);
        SetField(fvm, "_nextGcLive", int.MaxValue);
        var fr = fvm.Run(fm, 100_000);
        Assert.Equal(0, fr.ExitCode);
        Assert.True(fvm.Heap.CollectionCount >= 1);
    }
}
