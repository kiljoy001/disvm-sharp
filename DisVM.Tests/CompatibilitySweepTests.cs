using System.Text;
using DisVM;
using DisVM.Draw;

namespace DisVM.Tests;

public class CompatibilitySweepTests
{
    private static string FixtureRoot => Path.Combine(AppContext.BaseDirectory, "fixtures");

    [Fact]
    public void Sweep_purgatorio32_and_purgatorio64_is_classified()
    {
        var rows = new List<string>();
        foreach (var (dir, ws) in new[] { ("sweep32", WordSize.Bits32), ("sweep64", WordSize.Bits64) })
        {
            var root = Path.Combine(FixtureRoot, dir);
            foreach (var path in Directory.GetFiles(root, "*.dis").OrderBy(p => p, StringComparer.Ordinal))
            {
                string file = Path.GetFileName(path);
                string category;
                string detail = "";
                try
                {
                    var module = DisModule.Load(path, ws);
                    var vm = new DisVm(ws, TextWriter.Null);
                    string treeRoot = ws == WordSize.Bits32
                        ? "/home/scott/Repo/purgatorio"
                        : "/home/scott/Repo/purgatorio-64";
                    if (Directory.Exists(treeRoot))
                        vm.ModuleRoot = treeRoot;
                    vm.RegisterNativeModule(SysNative.Create(TextWriter.Null, Path.GetTempPath(), Stream.Null));
                    vm.RegisterNativeModule(MathNative.Create());
                    vm.RegisterNativeModule(CryptNative.Create());
                    vm.RegisterNativeModule(IPintsNative.Create());
                    vm.RegisterNativeModule(KeyringNative.Create());
                    var draw = DrawNative.Create(vm, new HeadlessDisplayHost());
                    draw.FontPath = Path.Combine(FixtureRoot, "fonts", "ascii.6x10.font");
                    vm.RegisterNativeModule(draw.Module);
                    var result = vm.Run(module, 50_000, new[] { Path.GetFileNameWithoutExtension(file) });
                    category = result.ExitCode == 0 ? "clean" : "exit-nonzero";
                    detail = result.ExitCode == 0 ? "" : result.ExitMessage ?? result.ExitCode.ToString();
                }
                catch (DisFormatException ex)
                {
                    category = "load-fault";
                    detail = ex.Message;
                }
                catch (FileNotFoundException ex)
                {
                    category = "missing-module";
                    detail = ex.FileName ?? ex.Message;
                }
                catch (IOException ex)
                {
                    category = "io-fault";
                    detail = ex.Message;
                }
                catch (DisRuntimeException ex)
                {
                    if (ex.Message.Contains("not implemented in DisVM v1", StringComparison.Ordinal))
                    {
                        category = "missing-import";
                        detail = ExtractImport(ex.Message);
                    }
                    else if (ex.Message.Contains("instruction budget", StringComparison.Ordinal) ||
                             ex.Message.Contains("deadlock", StringComparison.Ordinal))
                    {
                        category = "timeout";
                        detail = ex.Message;
                    }
                    else
                    {
                        category = "fault";
                        detail = ex.Message;
                    }
                }
                catch (Exception ex)
                {
                    category = "crash";
                    detail = $"{ex.GetType().Name}: {ex.Message}";
                }
                rows.Add($"{dir}\t{file}\t{category}\t{detail.Replace('\t', ' ')}");
            }
        }
        var outPath = Path.Combine(AppContext.BaseDirectory, "sweep-results.tsv");
        File.WriteAllLines(outPath, rows);
        Assert.True(rows.Count >= 300, $"swept only {rows.Count} modules");
    }

    private static string ExtractImport(string message)
    {
        int i = message.IndexOf("->", StringComparison.Ordinal);
        int j = message.IndexOf("():", StringComparison.Ordinal);
        if (i >= 0 && j > i) return message[(i + 2)..j];
        return message;
    }
}
