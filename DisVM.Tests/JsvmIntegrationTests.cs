using System.Text;
using DisVM;

namespace DisVM.Tests;

/// <summary>
/// End-to-end check for browser-hosted jsvm: the Limbo jsbc compiler and
/// jsvm interpreter run on DisVM with SysMemoryNative, MathNative's
/// export/import_real32 (Math.fround), and no host filesystem.
/// </summary>
public class JsvmIntegrationTests
{
    private static string FixtureRoot => Path.Combine(AppContext.BaseDirectory, "fixtures", "jsvm");

    [Fact]
    public void Real_jsbc_compiles_source_and_jsvm_runs_it_in_memory()
    {
        var bytes = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (string path in Directory.GetFiles(FixtureRoot, "*.dis"))
            bytes[Path.GetFileNameWithoutExtension(path)] = File.ReadAllBytes(path);
        bytes["/lib/regexprops"] = File.ReadAllBytes(Path.Combine(FixtureRoot, "lib", "regexprops"));
        bytes["/lib/tzdata"] = File.ReadAllBytes(Path.Combine(FixtureRoot, "lib", "tzdata"));
        bytes["/lib/tzdata.links"] = File.ReadAllBytes(Path.Combine(FixtureRoot, "lib", "tzdata.links"));
        const string source = """
            console.log('jsvm says', [1, 2, 3].map(x => x * x).join(','));
            console.log('fround', Math.fround(1.337), Math.fround(1.5));
            """;
        var seed = new Dictionary<string, byte[]>(bytes)
        {
            ["/src/main.js"] = Encoding.UTF8.GetBytes(source),
        };

        var output = new StringWriter();
        var vm = new DisVm(WordSize.Bits64, output);
        vm.RegisterNativeModule(SysMemoryNative.Create(output, seed));
        vm.RegisterNativeModule(MathNative.Create());

        var modules = new Dictionary<string, DisModule>(StringComparer.Ordinal);
        foreach (string name in new[] { "jsvm", "jsmeta", "jsread", "jscomp", "jsbc", "daytime" })
            modules[name] = DisModule.Load(Path.Combine(FixtureRoot, name + ".dis"), WordSize.Bits64);
        foreach (var (name, module) in modules)
        {
            vm.RegisterModule(module);
            string path = name == "daytime" ? "/dis/lib/daytime.dis" : $"/dis/{name}.dis";
            vm.RegisterModule(path, module);
        }

        var compiled = vm.Run(modules["jsbc"], 30_000_000, ["jsbc", "/src/main.js", "/src/main.bc"]);
        Assert.True(compiled.ExitCode == 0, compiled.ExitMessage + output.ToString());

        var ran = vm.Run(modules["jsvm"], 120_000_000, ["jsvm", "/src/main.bc"]);
        Assert.True(ran.ExitCode == 0, ran.ExitMessage + output.ToString());
        string text = output.ToString();
        Assert.Contains("jsvm says 1,4,9", text);
        Assert.Contains("fround 1.3370000123977661 1.5", text);
        Assert.DoesNotContain("test:", text);
    }

    [Fact]
    public void In_memory_sys_runs_cat_and_echo_without_a_host_file()
    {
        var output = new StringWriter();
        var files = new Dictionary<string, byte[]>
        {
            ["/hello.txt"] = Encoding.UTF8.GetBytes("hello from memory\n"),
        };
        var vm = new DisVm(WordSize.Bits64, output);
        vm.RegisterNativeModule(SysMemoryNative.Create(output, files));
        var cat = DisModule.Load(Path.Combine(AppContext.BaseDirectory, "fixtures", "purgatorio64", "cat.dis"), WordSize.Bits64);
        var run = vm.Run(cat, 100_000, ["cat", "/hello.txt"]);

        Assert.Equal(0, run.ExitCode);
        Assert.Equal("hello from memory\n", output.ToString());
    }
}
