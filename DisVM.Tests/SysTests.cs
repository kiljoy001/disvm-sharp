using DisVM;

namespace DisVM.Tests;

public class SysTests
{
    private static string FixtureRoot => Path.Combine(AppContext.BaseDirectory, "fixtures");

    private static string NewSandbox()
    {
        var dir = Path.Combine(Path.GetTempPath(), "disvm-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Theory]
    [InlineData(WordSize.Bits32, "purgatorio32")]
    [InlineData(WordSize.Bits64, "purgatorio64")]
    public void Real_cat_copies_a_sandboxed_file(WordSize wordSize, string fixtures)
    {
        var sandbox = NewSandbox();
        try
        {
            const string content = "hello from dis\nsecond line\n";
            File.WriteAllText(Path.Combine(sandbox, "input.txt"), content);
            var output = new StringWriter();
            var vm = new DisVm(wordSize, output);
            vm.RegisterNativeModule(SysNative.Create(output, sandbox));

            var module = DisModule.Load(Path.Combine(FixtureRoot, fixtures, "cat.dis"), wordSize);
            var result = vm.Run(module, 100_000, new[] { "cat", "/input.txt" });

            Assert.Equal(0, result.ExitCode);
            Assert.Equal(content, output.ToString());
            Assert.True(result.InstructionsExecuted > 20);
        }
        finally
        {
            Directory.Delete(sandbox, recursive: true);
        }
    }

    [Theory]
    [InlineData(WordSize.Bits32, "purgatorio32")]
    [InlineData(WordSize.Bits64, "purgatorio64")]
    public void Real_echo_builds_and_writes_a_string(WordSize wordSize, string fixtures)
    {
        var output = new StringWriter();
        var vm = new DisVm(wordSize, output);
        vm.RegisterNativeModule(SysNative.Create(output, Path.GetTempPath()));

        var module = DisModule.Load(Path.Combine(FixtureRoot, fixtures, "echo.dis"), wordSize);
        var result = vm.Run(module, 100_000, new[] { "echo", "hello", "world" });

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("hello world\n", output.ToString());
    }

    [Fact]
    public void Native_sys_binds_through_the_real_import_tables()
    {
        // cat's only module import group is Sys; the VM must bind all five
        // imported names (fildes, fprint, open, read, write) for the run above.
        var module = DisModule.Load(Path.Combine(FixtureRoot, "purgatorio64", "cat.dis"), WordSize.Bits64);
        Assert.Single(module.LinkageDescriptors);
        Assert.Equal(
            new[] { "fildes", "fprint", "open", "read", "write" },
            module.LinkageDescriptors[0].Imports.Select(i => i.Name).ToArray());
    }

}
