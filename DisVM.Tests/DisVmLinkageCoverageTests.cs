using DisVM;

namespace DisVM.Tests;

public sealed class DisVmLinkageCoverageTests
{
    private const int RunSig = 0x13579bdf;

    private static TestModuleBuilder TargetModule(WordSize ws, out int frameType, bool link = true,
        int descriptorIndex = 1, int sig = RunSig, bool raise = true)
    {
        int w = (int)ws / 8;
        var t = new TestModuleBuilder(ws);
        t.AddType(w, 0x80);
        t.AddDefS("fail:target", 0);
        frameType = t.AddFrameType(2);
        if (raise)
        {
            t.MovwMpToFp(0, t.LocalOffset(0));
            t.Raise(t.LocalOffset(0));
        }
        else t.Ret();
        if (link) t.AddExternalLink(0, descriptorIndex, sig, "run");
        return t;
    }

    private static byte[] CallerModule(WordSize ws, string name, int importSig, int group = 0,
        bool addLinkage = true, bool badFrameIndex = false, bool badCallIndex = false, bool badCallSource = false)
    {
        var c = new TestModuleBuilder(ws);
        int w = (int)ws / 8;
        c.AddType(w, 0x80);
        c.AddDefS(name, 0);
        int f = c.AddFrameType(4);
        if (addLinkage)
            c.AddLinkageWithSignatures(("run", importSig));
        int L(int i) => c.LocalOffset(i);
        c.Iload(0, group, L(0));
        if (badCallSource)
        {
            c.MovwImm(-1, L(1));
            c.Mcall(L(1), 0, L(0));
        }
        else
        {
            c.Mframe(L(0), badFrameIndex ? 1 : 0, L(1));
            c.Mcall(L(1), badCallIndex ? 1 : 0, L(0));
        }
        c.Ret();
        return c.Build(0, f, w);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Registered_target_module_links_and_runs(WordSize ws)
    {
        var t = TargetModule(ws, out _);
        int w = (int)ws / 8;
        var target = DisModule.Load(t.Build(0, 1, w), ws);
        var vm = new DisVm(ws);
        vm.RegisterModule("Target", target);
        var caller = DisModule.Load(CallerModule(ws, "Target", RunSig), ws);
        var r = vm.Run(caller, 100_000);
        Assert.Equal(1, r.ExitCode);
        Assert.Equal("fail:target", r.ExitMessage);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void ModuleRoot_loads_absolute_path_module(WordSize ws)
    {
        string root = Directory.CreateTempSubdirectory("disvm-modroot-").FullName;
        try
        {
            int w = (int)ws / 8;
            var t = TargetModule(ws, out _);
            File.WriteAllBytes(Path.Combine(root, "Target.dis"), t.Build(0, 1, w));
            var vm = new DisVm(ws) { ModuleRoot = root };
            var caller = DisModule.Load(CallerModule(ws, "/Target.dis", RunSig), ws);
            var r = vm.Run(caller, 100_000);
            Assert.Equal(1, r.ExitCode);
            Assert.Equal("fail:target", r.ExitMessage);
            Assert.True(vm.TryResolveModule("/Target.dis", out _));
        }
        finally { Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Link_failures_missing_export_and_missing_frame_type(WordSize ws)
    {
        int w = (int)ws / 8;
        var t = TargetModule(ws, out _, link: false);
        var target = DisModule.Load(t.Build(0, 1, w), ws);
        var vm = new DisVm(ws);
        vm.RegisterModule("Target", target);
        var caller = DisModule.Load(CallerModule(ws, "Target", RunSig), ws);
        var ex = Assert.Throws<DisRuntimeException>(() => vm.Run(caller, 100_000));
        Assert.Equal("link failed Test->run() not implemented", ex.Message);

        var t2 = TargetModule(ws, out _, descriptorIndex: 99);
        var target2 = DisModule.Load(t2.Build(0, 1, w), ws);
        var vm2 = new DisVm(ws);
        vm2.RegisterModule("Target", target2);
        var caller2 = DisModule.Load(CallerModule(ws, "Target", RunSig), ws);
        var ex2 = Assert.Throws<DisRuntimeException>(() => vm2.Run(caller2, 100_000));
        Assert.Equal("link run has no frame type", ex2.Message);
    }

    [Fact]
    public void Native_signature_mismatch_and_match_and_zero_import()
    {
        var ws = WordSize.Bits64;
        int w = 8;
        int nativeSig = SysNative.Signatures["print"];
        int wrong = nativeSig ^ 0x55;
        var mismatch = new TestModuleBuilder(ws);
        mismatch.AddType(w, 0x80);
        mismatch.AddDefS("Sys", 0);
        int mf = mismatch.AddFrameType(3);
        mismatch.AddLinkageWithSignatures(("print", wrong));
        mismatch.Iload(0, 0, mismatch.LocalOffset(0));
        mismatch.Ret();
        var vm = new DisVm(ws);
        vm.RegisterNativeModule(SysNative.Create(TextWriter.Null, Path.GetTempPath()));
        var ex = Assert.Throws<DisRuntimeException>(() =>
            vm.Run(DisModule.Load(mismatch.Build(0, mf, w), ws), 100_000));
        Assert.Equal($"link typecheck Sys->print(): {nativeSig:x}/{wrong:x}", ex.Message);

        var match = new TestModuleBuilder(ws);
        match.AddType(w, 0x80);
        match.AddDefS("Sys", 0);
        int mf2 = match.AddFrameType(3);
        match.AddLinkageWithSignatures(("print", nativeSig));
        match.Iload(0, 0, match.LocalOffset(0));
        match.Ret();
        var r = vm.Run(DisModule.Load(match.Build(0, mf2, w), ws), 100_000);
        Assert.Equal(0, r.ExitCode);

        // Zero import signature bypasses the typecheck.
        var zero = new TestModuleBuilder(ws);
        zero.AddType(w, 0x80);
        zero.AddDefS("Sys", 0);
        int zf = zero.AddFrameType(3);
        zero.AddLinkage("print");
        zero.Iload(0, 0, zero.LocalOffset(0));
        zero.Ret();
        Assert.Equal(0, vm.Run(DisModule.Load(zero.Build(0, zf, w), ws), 100_000).ExitCode);
    }

    [Fact]
    public void ILOAD_bad_group_IMFRAME_and_MCALL_errors()
    {
        var ws = WordSize.Bits64;
        int w = 8;
        var badGroup = new TestModuleBuilder(ws);
        badGroup.AddType(w, 0x80);
        badGroup.AddDefS("Sys", 0);
        int bgf = badGroup.AddFrameType(3);
        badGroup.Iload(0, 0, badGroup.LocalOffset(0));
        badGroup.Ret();
        var ex = Assert.Throws<DisRuntimeException>(() =>
            new DisVm(ws).Run(DisModule.Load(badGroup.Build(0, bgf, w), ws)));
        Assert.Equal("ILOAD Sys: bad linkage descriptor index 0", ex.Message);

        var negGroup = new TestModuleBuilder(ws);
        negGroup.AddType(w, 0x80);
        negGroup.AddDefS("Sys", 0);
        int nf = negGroup.AddFrameType(3);
        negGroup.Iload(0, -1, negGroup.LocalOffset(0));
        negGroup.Ret();
        var mex = Assert.Throws<DisRuntimeException>(() =>
            new DisVm(ws).Run(DisModule.Load(negGroup.Build(0, nf, w), ws)));
        Assert.Equal("ILOAD Sys: bad linkage descriptor index -1", mex.Message);

        var host = new DisNativeModule("Host")
            .Export("nap", (vm, frame) => vm.SleepCurrent(vm.ReadArgWord(frame, 0)));
        var mk = (Func<bool, bool, bool, TestModuleBuilder>)((badFrame, badCall, badSource) =>
        {
            var b = new TestModuleBuilder(ws);
            b.AddType(w, 0x80);
            b.AddDefS("Host", 0);
            int f = b.AddFrameType(4);
            b.AddLinkage("nap");
            int L(int i) => b.LocalOffset(i);
            b.Iload(0, 0, L(0));
            if (badSource)
            {
                b.MovwImm(-1, L(1));
                b.Mcall(L(1), 0, L(0));
            }
            else
            {
                b.Mframe(L(0), badFrame ? 1 : 0, L(1));
                b.Mcall(L(1), badCall ? 1 : 0, L(0));
            }
            b.Ret();
            return b;
        });
        var vm = new DisVm(ws);
        vm.RegisterNativeModule(host);
        // bad frame index
        var b1 = mk(true, false, false);
        var ex1 = Assert.Throws<DisRuntimeException>(() => vm.Run(DisModule.Load(b1.Build(0, 1, w), ws)));
        Assert.Equal("IMFRAME bad link index", ex1.Message);
        var b2 = mk(false, true, false);
        var ex2 = Assert.Throws<DisRuntimeException>(() => vm.Run(DisModule.Load(b2.Build(0, 1, w), ws)));
        Assert.Equal("MCALL bad link index", ex2.Message);
        var b3 = mk(false, false, true);
        var ex3 = Assert.Throws<DisRuntimeException>(() => vm.Run(DisModule.Load(b3.Build(0, 1, w), ws)));
        Assert.Equal("MCALL source is not a frame", ex3.Message);
    }
}

public sealed class DisVmModuleRefSpawnTests
{
    private static TestModuleBuilder Target(WordSize ws, out int frameType, out int extraType)
    {
        int w = (int)ws / 8;
        var t = new TestModuleBuilder(ws);
        t.AddType(w, 0x80);
        t.AddDefS("fail:spawned", 0);
        frameType = t.AddFrameType(2);
        extraType = t.AddType(16);
        t.MovwMpToFp(0, t.LocalOffset(0));
        t.Raise(t.LocalOffset(0));
        t.AddExternalLink(0, frameType, 0, "run");
        return t;
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void IMNEWZ_allocates_module_type_and_errors(WordSize ws)
    {
        int w = (int)ws / 8;
        var t = Target(ws, out _, out int extraType);
        var target = DisModule.Load(t.Build(0, 1, w), ws);
        var vm = new DisVm(ws);
        vm.RegisterModule("Target", target);

        TestModuleBuilder Caller(int ti)
        {
            var c = new TestModuleBuilder(ws);
            c.AddType(w, 0x80);
            c.AddDefS("Target", 0);
            int f = c.AddFrameType(4);
            c.AddLinkage("run");
            int L(int i) => c.LocalOffset(i);
            c.Iload(0, 0, L(0));
            c.Emit(Opcode.IMNEWZ, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), ti, L(0), L(1));
            c.Ret();
            return c;
        }
        int f1 = 1;
        var okb = Caller(extraType);
        var okm = DisModule.Load(okb.Build(0, f1, w), ws);
        var r = vm.Run(okm, 100000);
        Assert.Equal(0, r.ExitCode);
        var adt = Assert.IsType<DisAdt>(vm.Heap.Resolve(vm.Layout.ReadHandle(r.EntryFrame.Data, okb.LocalOffset(1))));
        Assert.Equal(16, adt.Type.Size);

        var badb = Caller(99);
        var badex = Assert.Throws<DisRuntimeException>(() =>
            vm.Run(DisModule.Load(badb.Build(0, 1, w), ws), 100000));
        Assert.Equal("IMNEWZ unknown type 99", badex.Message);

        // ISELF creates a module ref with no ModuleInstance.
        var ub = new TestModuleBuilder(ws);
        ub.AddType(w, 0x80);
        ub.AddDefS("Target", 0);
        int uf = ub.AddFrameType(4);
        int U(int i) => ub.LocalOffset(i);
        ub.Emit(Opcode.ISELF, (3 << 3) | VmOp.AFP, U(0));
        ub.Emit(Opcode.IMNEWZ, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 0, U(0), U(1));
        ub.Ret();
        var uex = Assert.Throws<DisRuntimeException>(() =>
            new DisVm(ws).Run(DisModule.Load(ub.Build(0, uf, w), ws), 100000));
        Assert.Equal("IMNEWZ module is not loaded", uex.Message);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void IMSPAWN_spawns_module_functions_and_errors(WordSize ws)
    {
        int w = (int)ws / 8;
        var t = Target(ws, out _, out _);
        var target = DisModule.Load(t.Build(0, 1, w), ws);
        var vm = new DisVm(ws) { EndWithLastProg = true };
        vm.RegisterModule("Target", target);

        TestModuleBuilder Caller(string name, params int[] linkIndices)
        {
            var c = new TestModuleBuilder(ws);
            c.AddType(w, 0x80);
            c.AddDefS(name, 0);
            int f = c.AddFrameType(4);
            c.AddLinkage("run");
            int L(int i) => c.LocalOffset(i);
            c.Iload(0, 0, L(0));
            foreach (int idx in linkIndices)
                c.Emit(Opcode.IMSPAWN, VmOp.Add(VmOp.AXIMM, VmOp.AFP, 3), idx, L(0));
            c.Ret();
            return c;
        }
        var cb = Caller("Target", 0, 0);
        var r = vm.Run(DisModule.Load(cb.Build(0, 1, w), ws), 100000);
        Assert.Equal(0, r.ExitCode);
        Assert.Equal(new[] { 1, 2 }, vm.Faults.Select(f => f.ProgId).ToArray());
        Assert.All(vm.Faults, f => Assert.Equal("fail:spawned", f.Message));

        var bad = Caller("Target", 1);
        var bvm = new DisVm(ws) { EndWithLastProg = true };
        bvm.RegisterModule("Target", target);
        var bex = Assert.Throws<DisRuntimeException>(() =>
            bvm.Run(DisModule.Load(bad.Build(0, 1, w), ws), 100000));
        Assert.Equal("IMSPAWN bad link index", bex.Message);

        var nvm = new DisVm(ws) { EndWithLastProg = true };
        nvm.RegisterNativeModule(SysNative.Create(TextWriter.Null, Path.GetTempPath()));
        var nb = new TestModuleBuilder(ws);
        nb.AddType(w, 0x80);
        nb.AddDefS("Sys", 0);
        int nf = nb.AddFrameType(4);
        nb.AddLinkage("print");
        int N(int i) => nb.LocalOffset(i);
        nb.Iload(0, 0, N(0));
        nb.Emit(Opcode.IMSPAWN, VmOp.Add(VmOp.AXIMM, VmOp.AFP, 3), 0, N(0));
        nb.Ret();
        var nex = Assert.Throws<DisRuntimeException>(() =>
            nvm.Run(DisModule.Load(nb.Build(0, nf, w), ws), 100000));
        Assert.Equal("IMSPAWN target is not a Dis function", nex.Message);
    }
}
