using System.Diagnostics;
using System.Text;
using DisVM;

namespace DisVM.Web;

public sealed record SandboxResult(bool Ok, string Output, string Detail, long Instructions, long ElapsedMs);

/// <summary>
/// Runs the native Limbo jsvm compiler/interpreter inside a browser-hosted
/// disvm-sharp instance. All modules and data files are fetched once as static
/// assets and placed in SysMemoryNative's in-memory filesystem, so no host
/// filesystem (and no browser JavaScript eval) is involved.
/// </summary>
public sealed class JsvmSandbox
{
    private readonly HttpClient _http;
    private Task<Assets>? _assets;
    private static int s_compileTimeoutMs = 10_000;
    private static int s_runTimeoutMs = 20_000;
    private static int s_disTimeoutMs = 10_000;

    public JsvmSandbox(HttpClient http) => _http = http;

    public Task PreloadAsync() => LoadAsync();

    private Task<Assets> LoadAsync() => _assets ??= LoadCoreAsync();

    private async Task<Assets> LoadCoreAsync()
    {
        async Task<byte[]> Get(string path) => await _http.GetByteArrayAsync(path);

        var names = new[] { "jsvm", "jsmeta", "jsread", "jscomp", "jsbc", "daytime", "echo", "cat" };
        var bytes = await Task.WhenAll(names.Select(n => Get($"jsvm/{n}.dis")));
        var modules = new Dictionary<string, DisModule>(StringComparer.Ordinal);
        for (int i = 0; i < names.Length; i++)
            modules[names[i]] = DisModule.Load(bytes[i], WordSize.Bits64, $"{names[i]}.dis");

        var lib = await Task.WhenAll(
            Get("jsvm/lib/regexprops"),
            Get("jsvm/lib/tzdata"),
            Get("jsvm/lib/tzdata.links"));

        return new Assets(modules, lib[0], lib[1], lib[2]);
    }

    private sealed record Assets(
        Dictionary<string, DisModule> Modules,
        byte[] RegexProps,
        byte[] TzData,
        byte[] TzDataLinks);

    private static DisVm NewVm(TextWriter output, Assets assets, Dictionary<string, byte[]> files)
    {
        var vm = new DisVm(WordSize.Bits64, output);
        vm.RegisterNativeModule(SysMemoryNative.Create(output, files));
        vm.RegisterNativeModule(MathNative.Create());
        foreach (var (name, module) in assets.Modules)
        {
            string path = name == "daytime" ? "/dis/lib/daytime.dis" : $"/dis/{name}.dis";
            vm.RegisterModule(path, module);
        }
        return vm;
    }

    private static Dictionary<string, byte[]> BaseFiles(Assets assets)
        => new(StringComparer.Ordinal)
        {
            ["/lib/regexprops"] = assets.RegexProps,
            ["/lib/tzdata"] = assets.TzData,
            ["/lib/tzdata.links"] = assets.TzDataLinks,
            ["/hello.txt"] = Encoding.UTF8.GetBytes("Hello from an in-memory Dis file!\n"),
        };

    private static async Task<(DisExecutionResult Result, bool TimedOut)> RunLimited(
        DisVm vm, DisModule module, long budget, string[] args, int timeoutMs)
    {
        var task = vm.RunAsync(module, budget, args);
        var winner = await Task.WhenAny(task, Task.Delay(timeoutMs));
        if (ReferenceEquals(winner, task))
            return (await task, false);
        vm.Kill("timeout");
        return (await task, true);
    }

    public async Task<SandboxResult> RunJavaScriptAsync(string source, int instructionBudget = 120_000_000)
    {
        var assets = await LoadAsync();
        var files = BaseFiles(assets);
        files["/src/main.js"] = Encoding.UTF8.GetBytes(source);
        var output = new StringWriter();
        var vm = NewVm(output, assets, files);
        var sw = Stopwatch.StartNew();
        long ins = 0;
        try
        {
            var compile = await RunLimited(vm, assets.Modules["jsbc"], 30_000_000,
                ["jsbc", "/src/main.js", "/src/main.bc"], s_compileTimeoutMs);
            ins += compile.Result.InstructionsExecuted;
            if (compile.TimedOut || compile.Result.ExitCode != 0)
            {
                return new SandboxResult(false, output.ToString(),
                    CaseDetail(compile.TimedOut, compile.Result, ins, sw.ElapsedMilliseconds), ins, sw.ElapsedMilliseconds);
            }

            var run = await RunLimited(vm, assets.Modules["jsvm"], instructionBudget,
                ["jsvm", "/src/main.bc"], s_runTimeoutMs);
            ins += run.Result.InstructionsExecuted;
            string text = output.ToString();
            bool jsFailed = text.Contains("test: uncaught", StringComparison.Ordinal) ||
                            text.Contains("test: failed at", StringComparison.Ordinal) ||
                            text.Contains("jsvm: ", StringComparison.Ordinal);
            bool ok = !run.TimedOut && run.Result.ExitCode == 0 && !jsFailed;
            return new SandboxResult(ok, text,
                CaseDetail(run.TimedOut, run.Result, ins, sw.ElapsedMilliseconds), ins, sw.ElapsedMilliseconds);
        }
        catch (Exception e)
        {
            output.Write("\n" + e.Message + "\n");
            return new SandboxResult(false, output.ToString(),
                $"fault after {ins} instructions, {sw.ElapsedMilliseconds} ms: {e.Message}", ins, sw.ElapsedMilliseconds);
        }
    }

    public async Task<SandboxResult> RunDisAsync(string moduleName, string argsLine, int instructionBudget = 30_000_000)
    {
        var assets = await LoadAsync();
        if (!assets.Modules.TryGetValue(moduleName, out var module))
            return new SandboxResult(false, "", $"unknown module {moduleName}", 0, 0);
        var output = new StringWriter();
        var vm = NewVm(output, assets, BaseFiles(assets));
        var argv = new List<string> { moduleName };
        argv.AddRange(argsLine.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var sw = Stopwatch.StartNew();
        try
        {
            var run = await RunLimited(vm, module, instructionBudget, argv.ToArray(), s_disTimeoutMs);
            long ins = run.Result.InstructionsExecuted;
            string text = output.ToString();
            bool ok = RunSucceeded(run.TimedOut, run.Result);
            return new SandboxResult(ok, text,
                CaseDetail(run.TimedOut, run.Result, ins, sw.ElapsedMilliseconds), ins, sw.ElapsedMilliseconds);
        }
        catch (Exception e)
        {
            output.Write("\n" + e.Message + "\n");
            return new SandboxResult(false, output.ToString(),
                $"fault: {e.Message}", 0, sw.ElapsedMilliseconds);
        }
    }

    private static bool RunSucceeded(bool timedOut, DisExecutionResult result)
        => !timedOut && result.ExitCode == 0 && result.ExitMessage is null && result.Status.Length == 0;

    private static string CaseDetail(bool timedOut, DisExecutionResult result, long ins, long ms)
    {
        if (timedOut)
            return $"timed out · {ins:N0} instructions · {ms} ms";
        string end = result.ExitCode == 0 && string.IsNullOrEmpty(result.ExitMessage) && result.Status.Length == 0
            ? "ok"
            : $"exit {result.ExitCode}: {result.ExitMessage ?? result.Status}";
        return $"{end} · {ins:N0} instructions · {ms} ms";
    }
}
