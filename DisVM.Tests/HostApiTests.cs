using DisVM;

namespace DisVM.Tests;

/// <summary>
/// Executable copy of the host example in README.md. If the example stops
/// compiling or running, this test fails.
/// </summary>
public class HostApiTests
{
    private static string FixtureRoot => Path.Combine(AppContext.BaseDirectory, "fixtures");

    [Fact]
    public void Readme_host_example_compiles_and_runs()
    {
        var sandbox = Path.Combine(Path.GetTempPath(), "disvm-readme-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(sandbox);
        try
        {
            File.WriteAllText(Path.Combine(sandbox, "input.txt"), "host example\n");

            // --- snippet starts here (paths adapted to the test fixtures) ---
            var output = new StringWriter();
            var vm = new DisVm(WordSize.Bits64, output);
            vm.RegisterNativeModule(SysNative.Create(output, sandbox));

            var module = DisModule.Load(Path.Combine(FixtureRoot, "purgatorio64", "cat.dis"), WordSize.Bits64);
            var result = vm.Run(module, instructionBudget: 100_000,
                                args: new[] { "cat", "/input.txt" });

            Assert.Equal(0, result.ExitCode);
            Assert.Null(result.ExitMessage);
            Assert.Equal("host example\n", output.ToString());
            // --- snippet ends here ---
        }
        finally
        {
            Directory.Delete(sandbox, recursive: true);
        }
    }
}
