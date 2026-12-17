using System.Net;
using System.Reflection;
using DisVM;
using DisVM.Tests;
using DisVM.Web;

namespace DisVM.Web.Tests;

public sealed class JsvmSandboxTests
{
    private static string FixtureRoot => Path.Combine(AppContext.BaseDirectory, "fixtures", "jsvm");

    private sealed class FixtureHandler : HttpMessageHandler
    {
        public List<string> Requests { get; } = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string path = request.RequestUri!.AbsolutePath.TrimStart('/');
            Requests.Add(path);
            if (!path.StartsWith("jsvm/", StringComparison.Ordinal))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            string rel = path["jsvm/".Length..];
            string file = Path.Combine(FixtureRoot, rel.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(file))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(File.ReadAllBytes(file)),
            });
        }
    }

    private static JsvmSandbox CreateSandbox(out FixtureHandler handler)
    {
        handler = new FixtureHandler();
        return new JsvmSandbox(new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") });
    }

    private static void InjectAssets(JsvmSandbox sandbox, Dictionary<string, DisModule> modules)
    {
        var type = typeof(JsvmSandbox).GetNestedType("Assets", BindingFlags.NonPublic)!;
        object assets = Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null, [modules, Array.Empty<byte>(), Array.Empty<byte>(), Array.Empty<byte>()], null)!;
        var task = typeof(Task).GetMethod("FromResult")!.MakeGenericMethod(type).Invoke(null, [assets]);
        typeof(JsvmSandbox).GetField("_assets", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(sandbox, task);
    }

    private static DisModule SimpleModule(Action<TestModuleBuilder> emit, int dataSize = 0, WordSize ws = WordSize.Bits64)
    {
        var b = new TestModuleBuilder(ws);
        if (dataSize > 0) b.AddType(dataSize);
        emit(b);
        int f = b.AddFrameType(5);
        b.Ret();
        return DisModule.Load(b.Build(0, f, dataSize), ws);
    }

    private static DisModule RaisingModule(string value)
    {
        var b = new TestModuleBuilder(WordSize.Bits64);
        b.AddType(8, 0x80);
        b.AddDefS(value, 0);
        int f = b.AddFrameType(5);
        b.MovwMpToFp(0, b.LocalOffset(0));
        b.Raise(b.LocalOffset(0));
        b.Ret();
        return DisModule.Load(b.Build(0, f, 8), WordSize.Bits64);
    }

    private static DisModule PrintingModule(string text)
    {
        int w = 8;
        var b = new TestModuleBuilder(WordSize.Bits64);
        b.AddType(2 * w, 0xC0);
        b.AddDefS("Sys", 0);
        b.AddDefS(text, w);
        int f = b.AddFrameType(6);
        int O(int i) => b.LocalOffset(i);
        b.AddLinkage("print");
        b.Iload(0, 0, O(0));
        b.Mframe(O(0), 0, O(1));
        b.Emit(Opcode.IMOVP, VmOp.Add(VmOp.AXNON, VmOp.AMP, VmOp.AFP), w, O(2));
        b.MovwFpToIndirect(O(2), O(1), 8 * w);
        b.Mcall(O(1), 0, O(0));
        b.Ret();
        return DisModule.Load(b.Build(0, f, 2 * w), WordSize.Bits64);
    }

    private static DisModule ArgPresentModule()
    {
        var b = new TestModuleBuilder(WordSize.Bits64);
        int f = b.AddFrameType(5);
        int L0 = b.LocalOffset(0), L1 = b.LocalOffset(1);
        // Entry argv list is at slot 9; require argv[0] to have nonzero length.
        b.Emit(Opcode.IHEADP, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), 9 * 8, L0);
        b.Emit(Opcode.ILENC, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), L0, L1);
        b.BeqwImm(0, L1, 4);
        b.Ret();
        b.Emit((Opcode)250, 0x3b);
        return DisModule.Load(b.Build(0, f, 0), WordSize.Bits64);
    }

    private static void SetTimeouts(int ms)
    {
        foreach (string name in new[] { "s_compileTimeoutMs", "s_runTimeoutMs", "s_disTimeoutMs" })
            typeof(JsvmSandbox).GetField(name, BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, ms);
    }

    private static void RestoreTimeouts()
    {
        typeof(JsvmSandbox).GetField("s_compileTimeoutMs", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, 10_000);
        typeof(JsvmSandbox).GetField("s_runTimeoutMs", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, 20_000);
        typeof(JsvmSandbox).GetField("s_disTimeoutMs", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, 10_000);
    }

    private static async Task<(DisExecutionResult Result, bool TimedOut)> InvokeRunLimited(
        DisVm vm, DisModule module, long budget, string[] args, int timeoutMs)
    {
        var method = typeof(JsvmSandbox).GetMethod("RunLimited", BindingFlags.Static | BindingFlags.NonPublic)!;
        var task = (Task)method.Invoke(null, [vm, module, budget, args, timeoutMs])!;
        await task;
        var tuple = task.GetType().GetProperty("Result")!.GetValue(task)!;
        var tt = tuple.GetType();
        return ((DisExecutionResult)tt.GetField("Item1")!.GetValue(tuple)!,
            (bool)tt.GetField("Item2")!.GetValue(tuple)!);
    }

    private static DisExecutionResult ResultWith(int exitCode, string? message, bool killed = false)
    {
        var ctor = typeof(DisExecutionResult).GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null,
            [typeof(DisFrame), typeof(int), typeof(string), typeof(long), typeof(byte[]),
             typeof(IReadOnlyDictionary<int, DisFrame>), typeof(bool)], null)!;
        return (DisExecutionResult)ctor.Invoke(
            [null!, exitCode, message, 0L, Array.Empty<byte>(), new Dictionary<int, DisFrame>(), killed]);
    }

    [Fact]
    public async Task Preload_fetches_every_asset_once_and_caches()
    {
        var sandbox = CreateSandbox(out var handler);
        await sandbox.PreloadAsync();
        await sandbox.PreloadAsync();
        var expected = new[]
        {
            "jsvm/jsvm.dis", "jsvm/jsmeta.dis", "jsvm/jsread.dis", "jsvm/jscomp.dis",
            "jsvm/jsbc.dis", "jsvm/daytime.dis", "jsvm/echo.dis", "jsvm/cat.dis",
            "jsvm/lib/regexprops", "jsvm/lib/tzdata", "jsvm/lib/tzdata.links",
        };
        Assert.Equal(expected.OrderBy(x => x), handler.Requests.OrderBy(x => x));

        var task = (Task)typeof(JsvmSandbox).GetField("_assets", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(sandbox)!;
        object assets = task.GetType().GetProperty("Result")!.GetValue(task)!;
        var modules = (Dictionary<string, DisModule>)assets.GetType().GetProperty("Modules")!.GetValue(assets)!;
        Assert.Equal(8, modules.Count);
        foreach (var (name, module) in modules)
            Assert.Equal(name + ".dis", module.Source);
        var baseFiles = (Dictionary<string, byte[]>)typeof(JsvmSandbox)
            .GetMethod("BaseFiles", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [assets])!;
        Assert.Equal(new[]
        {
            "/lib/regexprops", "/lib/tzdata", "/lib/tzdata.links", "/hello.txt",
        }.OrderBy(x => x), baseFiles.Keys.OrderBy(x => x));
        Assert.Equal("Hello from an in-memory Dis file!\n", System.Text.Encoding.UTF8.GetString(baseFiles["/hello.txt"]));
    }

    [Fact]
    public async Task RunDis_unknown_cat_and_failure_paths()
    {
        var sandbox = CreateSandbox(out _);
        var unknown = await sandbox.RunDisAsync("missing", "");
        Assert.False(unknown.Ok);
        Assert.Equal("unknown module missing", unknown.Detail);
        Assert.Equal("", unknown.Output);
        Assert.Equal(0, unknown.Instructions);
        Assert.Equal(0, unknown.ElapsedMs);

        var cat = await sandbox.RunDisAsync("cat", "  /hello.txt  ");
        Assert.True(cat.Ok, cat.Output + cat.Detail);
        Assert.Equal("Hello from an in-memory Dis file!\n", cat.Output);
        Assert.True(cat.Instructions > 0);
        Assert.StartsWith("ok · ", cat.Detail);

        // Synthetic failure result: raise fail:x makes ok false and reports exit detail.
        var tb = new TestModuleBuilder(WordSize.Bits64);
        tb.AddType(8, 0x80);
        tb.AddDefS("fail:x", 0);
        int frame = tb.AddFrameType(5);
        tb.MovwMpToFp(0, tb.LocalOffset(0));
        tb.Raise(tb.LocalOffset(0));
        tb.Ret();
        var failMod = DisModule.Load(tb.Build(0, frame, 8), WordSize.Bits64);
        var sb = CreateSandbox(out _);
        InjectAssets(sb, new Dictionary<string, DisModule> { ["boom"] = failMod });
        var failRes = await sb.RunDisAsync("boom", "");
        Assert.False(failRes.Ok);
        Assert.StartsWith("exit 1: fail:x · ", failRes.Detail);
        Assert.True(failRes.Instructions > 0);

        // A runtime exception reaches the catch branch.
        var badMod = SimpleModule(b => b.Emit((Opcode)250, 0x3b));
        var eb = CreateSandbox(out _);
        InjectAssets(eb, new Dictionary<string, DisModule> { ["bad"] = badMod });
        var exRes = await eb.RunDisAsync("bad", "");
        Assert.False(exRes.Ok);
        Assert.StartsWith("\n", exRes.Output);
        Assert.EndsWith("\n", exRes.Output);
        Assert.Contains("opcode 250 is not implemented", exRes.Output);
        Assert.StartsWith("fault: pc 0 opcode 250", exRes.Detail);
        Assert.Equal(0, exRes.Instructions);

        // Non-fail uncaught raise has exit 1? It is uncaught; test normal message path.
        var nonFail = CreateSandbox(out _);
        InjectAssets(nonFail, new Dictionary<string, DisModule> { ["plain"] = RaisingModule("boom") });
        var plainRes = await nonFail.RunDisAsync("plain", "");
        Assert.False(plainRes.Ok);
        Assert.StartsWith("exit 0: boom · ", plainRes.Detail);
    }

    [Fact]
    public async Task RunJavaScript_real_success_and_synthetic_compile_and_exception_paths()
    {
        var sandbox = CreateSandbox(out _);
        var ok = await sandbox.RunJavaScriptAsync("console.log('sandbox', 1 + 2);");
        Assert.True(ok.Ok, ok.Output + ok.Detail);
        Assert.Contains("sandbox 3", ok.Output);
        Assert.DoesNotContain("jsbc timed out", ok.Output);
        Assert.True(ok.Instructions > 0);
        Assert.StartsWith("ok · ", ok.Detail);

        // Synthetic compile failure exits non-zero and returns detail without running jsvm.
        var tb = new TestModuleBuilder(WordSize.Bits64);
        tb.AddType(8, 0x80);
        tb.AddDefS("fail:compile", 0);
        int tf = tb.AddFrameType(5);
        tb.MovwMpToFp(0, tb.LocalOffset(0));
        tb.Raise(tb.LocalOffset(0));
        tb.Ret();
        var badCompile = DisModule.Load(tb.Build(0, tf, 8), WordSize.Bits64);
        var okJsvm = SimpleModule(_ => { });
        var compileFail = CreateSandbox(out _);
        InjectAssets(compileFail, new Dictionary<string, DisModule>
        {
            ["jsbc"] = badCompile, ["jsvm"] = okJsvm,
        });
        var cf = await compileFail.RunJavaScriptAsync("x");
        Assert.False(cf.Ok);
        Assert.StartsWith("exit 1: fail:compile · ", cf.Detail);
        Assert.True(cf.Instructions > 0);

        // Synthetic exception inside compile reaches the catch branch.
        var badOp = SimpleModule(b => b.Emit((Opcode)250, 0x3b));
        var except = CreateSandbox(out _);
        InjectAssets(except, new Dictionary<string, DisModule>
        {
            ["jsbc"] = badOp, ["jsvm"] = okJsvm,
        });
        var ex = await except.RunJavaScriptAsync("x");
        Assert.False(ex.Ok);
        Assert.Contains("opcode 250 is not implemented", ex.Output);
        Assert.StartsWith("\n", ex.Output);
        Assert.EndsWith("\n", ex.Output);
        Assert.Contains("opcode 250 is not implemented", ex.Output);
        Assert.StartsWith("fault after 0 instructions, ", ex.Detail);
        Assert.Equal(0, ex.Instructions);
    }

    [Fact]
    public async Task RunJavaScript_argument_arrays_are_passed_to_compile_and_run_modules()
    {
        var echo = DisModule.Load(Path.Combine(FixtureRoot, "echo.dis"), WordSize.Bits64);
        var simple = SimpleModule(_ => { });
        var compileArgs = CreateSandbox(out _);
        InjectAssets(compileArgs, new Dictionary<string, DisModule> { ["jsbc"] = echo, ["jsvm"] = simple });
        var cr = await compileArgs.RunJavaScriptAsync("x");
        Assert.True(cr.Ok, cr.Output + cr.Detail);
        Assert.Equal("/src/main.js /src/main.bc\n", cr.Output);

        var runArgs = CreateSandbox(out _);
        InjectAssets(runArgs, new Dictionary<string, DisModule> { ["jsbc"] = simple, ["jsvm"] = echo });
        var rr = await runArgs.RunJavaScriptAsync("x");
        Assert.True(rr.Ok, rr.Output + rr.Detail);
        Assert.Equal("/src/main.bc\n", rr.Output);
    }

    [Fact]
    public async Task RunJavaScript_requires_nonempty_jsbc_and_jsvm_program_names()
    {
        var simple = SimpleModule(_ => { });
        var argChecked = ArgPresentModule();
        var compile = CreateSandbox(out _);
        InjectAssets(compile, new Dictionary<string, DisModule> { ["jsbc"] = argChecked, ["jsvm"] = simple });
        var cr = await compile.RunJavaScriptAsync("x");
        Assert.True(cr.Ok, cr.Output + cr.Detail);

        var run = CreateSandbox(out _);
        InjectAssets(run, new Dictionary<string, DisModule> { ["jsbc"] = simple, ["jsvm"] = argChecked });
        var rr = await run.RunJavaScriptAsync("x");
        Assert.True(rr.Ok, rr.Output + rr.Detail);
    }

    [Theory]
    [InlineData("test: uncaught x\n")]
    [InlineData("test: failed at x\n")]
    [InlineData("jsvm: x\n")]
    public async Task RunJavaScript_detects_runtime_failure_markers_in_output(string marker)
    {
        var simple = SimpleModule(_ => { });
        var sb = CreateSandbox(out _);
        InjectAssets(sb, new Dictionary<string, DisModule>
        {
            ["jsbc"] = simple, ["jsvm"] = PrintingModule(marker),
        });
        var res = await sb.RunJavaScriptAsync("x");
        Assert.False(res.Ok);
        Assert.Equal(marker, res.Output);
        Assert.StartsWith("ok · ", res.Detail);
    }

    [Fact]
    public async Task RunJavaScript_nonzero_run_exit_is_not_ok()
    {
        var simple = SimpleModule(_ => { });
        var sb = CreateSandbox(out _);
        InjectAssets(sb, new Dictionary<string, DisModule>
        {
            ["jsbc"] = simple, ["jsvm"] = RaisingModule("fail:run"),
        });
        var res = await sb.RunJavaScriptAsync("x");
        Assert.False(res.Ok);
        Assert.StartsWith("exit 1: fail:run · ", res.Detail);
    }

    [Fact]
    public async Task RunLimited_timeout_kills_blocked_host_call_and_reports_status()
    {
        var simple = SimpleModule(_ => { });
        var quick = await InvokeRunLimited(new DisVm(WordSize.Bits64), simple, 10000, ["x"], 1000);
        Assert.False(quick.TimedOut);
        Assert.Equal(0, quick.Result.ExitCode);

        // A module blocked on pending host I/O yields RunAsync, allowing the timeout to kill it.
        var b = new TestModuleBuilder(WordSize.Bits64);
        b.AddType(8, 0x80);
        b.AddDefS("Host", 0);
        int f = b.AddFrameType(6);
        int O(int i) => b.LocalOffset(i);
        b.AddLinkage("block");
        b.Iload(0, 0, O(0));
        b.Mframe(O(0), 0, O(1));
        b.Mcall(O(1), 0, O(0));
        b.Ret();
        var blockedModule = DisModule.Load(b.Build(0, f, 8), WordSize.Bits64);
        var vm = new DisVm(WordSize.Bits64);
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.RegisterNativeModule(new DisNativeModule("Host")
            .Export("block", (v, frame) => v.BlockCurrentOn(pending.Task, () => { })));
        var slow = await InvokeRunLimited(vm, blockedModule, 100000, ["x"], 5);
        Assert.True(slow.TimedOut);
        Assert.True(slow.Result.Killed);
        Assert.Equal("timeout", slow.Result.Status);
    }

    [Fact]
    public async Task Case_detail_covers_timeout_and_status_variants()
    {
        var sandbox = CreateSandbox(out _);
        var mod = SimpleModule(_ => { });
        var vm = new DisVm(WordSize.Bits64);
        var okResult = await vm.RunAsync(mod, 1000, []);
        var detail = typeof(JsvmSandbox).GetMethod("CaseDetail", BindingFlags.Static | BindingFlags.NonPublic)!;
        Assert.Equal("timed out · 1 instructions · 2 ms",
            (string)detail.Invoke(null, [true, okResult, 1L, 2L])!);
        Assert.StartsWith("ok · ", (string)detail.Invoke(null, [false, okResult, 1L, 2L])!);

        var tb = new TestModuleBuilder(WordSize.Bits64);
        tb.AddType(8, 0x80);
        tb.AddDefS("fail:y", 0);
        int f = tb.AddFrameType(5);
        tb.MovwMpToFp(0, tb.LocalOffset(0));
        tb.Raise(tb.LocalOffset(0));
        tb.Ret();
        var failMod = DisModule.Load(tb.Build(0, f, 8), WordSize.Bits64);
        var failResult = await new DisVm(WordSize.Bits64).RunAsync(failMod, 1000, []);
        Assert.StartsWith("exit 1: fail:y · ", (string)detail.Invoke(null, [false, failResult, 1L, 2L])!);

        Assert.Equal("exit 0: boom · 0 instructions · 2 ms",
            (string)detail.Invoke(null, [false, ResultWith(0, "boom"), 0L, 2L])!);
        Assert.Equal("exit 1:  · 0 instructions · 2 ms",
            (string)detail.Invoke(null, [false, ResultWith(1, ""), 0L, 2L])!);
        Assert.Equal("ok · 0 instructions · 2 ms",
            (string)detail.Invoke(null, [false, ResultWith(0, ""), 0L, 2L])!);

        var succeeded = typeof(JsvmSandbox).GetMethod("RunSucceeded", BindingFlags.Static | BindingFlags.NonPublic)!;
        Assert.True((bool)succeeded.Invoke(null, [false, ResultWith(0, null)])!);
        Assert.False((bool)succeeded.Invoke(null, [true, ResultWith(0, null)])!);
        Assert.False((bool)succeeded.Invoke(null, [false, ResultWith(1, null)])!);
        Assert.False((bool)succeeded.Invoke(null, [false, ResultWith(0, "fail:")])!);
        Assert.False((bool)succeeded.Invoke(null, [false, ResultWith(0, "boom")])!);
    }
}
