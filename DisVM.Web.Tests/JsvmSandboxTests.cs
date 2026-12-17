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
    }

    [Fact]
    public async Task RunDis_unknown_cat_and_failure_paths()
    {
        var sandbox = CreateSandbox(out _);
        var unknown = await sandbox.RunDisAsync("missing", "");
        Assert.False(unknown.Ok);
        Assert.Equal("unknown module missing", unknown.Detail);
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
        Assert.Contains("opcode 250 is not implemented", exRes.Output);
        Assert.StartsWith("fault: pc 0 opcode 250", exRes.Detail);
        Assert.Equal(0, exRes.Instructions);
    }

    [Fact]
    public async Task RunJavaScript_real_success_and_synthetic_compile_and_exception_paths()
    {
        var sandbox = CreateSandbox(out _);
        var ok = await sandbox.RunJavaScriptAsync("console.log('sandbox', 1 + 2);");
        Assert.True(ok.Ok, ok.Output + ok.Detail);
        Assert.Contains("sandbox 3", ok.Output);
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
        Assert.StartsWith("fault after 0 instructions, ", ex.Detail);
        Assert.Equal(0, ex.Instructions);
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
    }
}
