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

    [Theory]
    [InlineData(WordSize.Bits32, "pipewrite32.dis")]
    [InlineData(WordSize.Bits64, "pipewrite64.dis")]
    public void Pipe_write_and_readn_cross_the_native_pipe(WordSize wordSize, string fixture)
    {
        var output = new StringWriter();
        var vm = new DisVm(wordSize, output);
        vm.RegisterNativeModule(SysNative.Create(output, Path.GetTempPath()));

        var module = DisModule.Load(Path.Combine(FixtureRoot, "sys", fixture), wordSize);
        var result = vm.Run(module, 100_000, new[] { "pipewrite" });

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("pipe-ok\n", output.ToString());
    }

    [Theory]
    [InlineData(WordSize.Bits32, "alttest32.dis")]
    [InlineData(WordSize.Bits64, "alttest64.dis")]
    public void Alt_selects_a_ready_receive_and_a_wildcard(WordSize wordSize, string fixture)
    {
        var output = new StringWriter();
        var vm = new DisVm(wordSize, output);
        vm.RegisterNativeModule(SysNative.Create(output, Path.GetTempPath()));

        var module = DisModule.Load(Path.Combine(FixtureRoot, "sys", fixture), wordSize);
        var result = vm.Run(module, 100_000, new[] { "alttest" });

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("alt-ok\n", output.ToString());
    }

    [Theory]
    [InlineData(WordSize.Bits32, "mathtest32.dis")]
    [InlineData(WordSize.Bits64, "mathtest64.dis")]
    public void Math_module_answers_scalar_and_array_calls(WordSize wordSize, string fixture)
    {
        var output = new StringWriter();
        var vm = new DisVm(wordSize, output);
        vm.RegisterNativeModule(SysNative.Create(output, Path.GetTempPath()));
        vm.RegisterNativeModule(MathNative.Create());

        var module = DisModule.Load(Path.Combine(FixtureRoot, "sys", fixture), wordSize);
        var result = vm.Run(module, 100_000, new[] { "mathtest" });

        Assert.True(result.ExitCode == 0, result.ExitMessage + output.ToString());
        Assert.Equal("math-ok\n", output.ToString());
    }

    // DEFF items, as load.c's canontod reads them: the first word is the double's high half.
    [Theory]
    [InlineData(WordSize.Bits32, "realtest32.dis")]
    [InlineData(WordSize.Bits64, "realtest64.dis")]
    public void Real_constants_load_with_their_high_word_first(WordSize wordSize, string fixture)
    {
        var output = new StringWriter();
        var vm = new DisVm(wordSize, output);
        vm.RegisterNativeModule(SysNative.Create(output, Path.GetTempPath()));
        vm.RegisterNativeModule(MathNative.Create());

        var result = vm.Run(DisModule.Load(Path.Combine(FixtureRoot, "sys", fixture), wordSize), 100_000, ["realtest"]);

        Assert.True(result.ExitCode == 0, result.ExitMessage + output.ToString());
        Assert.Equal("16 -3 100 4\n", output.ToString());
    }

    [Theory]
    [InlineData(WordSize.Bits32, "chartest32.dis")]
    [InlineData(WordSize.Bits64, "chartest64.dis")]
    public void Byte_and_char_conversion_handle_utf8_and_fd_fields(WordSize wordSize, string fixture)
    {
        var output = new StringWriter();
        var vm = new DisVm(wordSize, output);
        vm.RegisterNativeModule(SysNative.Create(output, Path.GetTempPath()));

        var module = DisModule.Load(Path.Combine(FixtureRoot, "sys", fixture), wordSize);
        var result = vm.Run(module, 100_000, new[] { "chartest" });

        Assert.True(result.ExitCode == 0, result.ExitMessage + output.ToString());
        Assert.Equal("char-ok\n", output.ToString());
    }

    [Theory]
    [InlineData(WordSize.Bits32, "fprinttest32.dis")]
    [InlineData(WordSize.Bits64, "fprinttest64.dis")]
    public void Fprint_writes_through_fildes(WordSize wordSize, string fixture)
    {
        var output = new StringWriter();
        var vm = new DisVm(wordSize, output);
        vm.RegisterNativeModule(SysNative.Create(output, Path.GetTempPath()));

        var module = DisModule.Load(Path.Combine(FixtureRoot, "sys", fixture), wordSize);
        var result = vm.Run(module, 100_000, new[] { "fprinttest" });

        Assert.True(result.ExitCode == 0, result.ExitMessage + output.ToString());
        Assert.Equal("fprint-ok\n", output.ToString());
    }

    [Theory]
    [InlineData(WordSize.Bits32, "runes32.dis")]
    [InlineData(WordSize.Bits64, "runes64.dis")]
    public void Strings_are_rows_of_runes_as_in_inferno(WordSize wordSize, string fixture)
    {
        // runes.expected is what purgatorio's emu printed for runes.b.
        var output = new StringWriter();
        var vm = new DisVm(wordSize, output);
        vm.RegisterNativeModule(SysNative.Create(output, Path.GetTempPath()));
        var result = vm.Run(DisModule.Load(Path.Combine(FixtureRoot, "sys", fixture), wordSize), 1_000_000, ["runes"]);
        Assert.True(result.ExitCode == 0, result.ExitMessage + output.ToString());
        Assert.Equal(File.ReadAllText(Path.Combine(FixtureRoot, "sys", "runes.expected")), output.ToString());
    }

    [Theory]
    [InlineData(WordSize.Bits32, "fmtverbs32.dis")]
    [InlineData(WordSize.Bits64, "fmtverbs64.dis")]
    public void Print_verbs_match_infernos_output(WordSize wordSize, string fixture)
    {
        // fmtverbs32.dis must come from a 32-bit limbo whose x87 runs at double precision:
        // before purgatorio b7c0d99 (lib9/setfcr-Linux-386.S read its argument from AX, not the
        // stack) it compiled real constants to 24 bits, and the real lines here caught that.
        var output = new StringWriter();
        var vm = new DisVm(wordSize, output);
        vm.RegisterNativeModule(SysNative.Create(output, Path.GetTempPath()));

        var result = vm.Run(DisModule.Load(Path.Combine(FixtureRoot, "sys", fixture), wordSize), 1_000_000, ["fmtverbs"]);

        Assert.True(result.ExitCode == 0, result.ExitMessage + output.ToString());
        var expected = File.ReadAllText(Path.Combine(FixtureRoot, "sys", "fmtverbs.expected"));
        var actual = output.ToString();
        var expectedLines = expected.Split('\n');
        var actualLines = actual.Split('\n');
        Assert.True(expectedLines.Length == actualLines.Length,
            $"fmtverbs: {actualLines.Length} lines, expected {expectedLines.Length}");
        for (int i = 0; i < expectedLines.Length; i++)
        {
            string tag = expectedLines[i].Split(' ', 2)[0];
            Assert.True(actualLines[i] == expectedLines[i],
                $"fmtverbs line {i + 1} [{tag}]: expected \"{expectedLines[i]}\", got \"{actualLines[i]}\"");
        }
    }

    [Theory]
    [InlineData(WordSize.Bits32, "fmtargs32.dis")]
    [InlineData(WordSize.Bits64, "fmtargs64.dis")]
    public void Mixed_argument_printing_matches_infernos_output(WordSize wordSize, string fixture)
    {
        var output = new StringWriter();
        var vm = new DisVm(wordSize, output);
        vm.RegisterNativeModule(SysNative.Create(output, Path.GetTempPath()));

        var result = vm.Run(DisModule.Load(Path.Combine(FixtureRoot, "sys", fixture), wordSize), 1_000_000, ["fmtargs"]);

        Assert.True(result.ExitCode == 0, result.ExitMessage + output.ToString());
        var expected = File.ReadAllText(Path.Combine(FixtureRoot, "sys", "fmtargs.expected"));
        var actual = output.ToString();
        var expectedLines = expected.Split('\n');
        var actualLines = actual.Split('\n');
        Assert.True(expectedLines.Length == actualLines.Length,
            $"fmtargs: {actualLines.Length} lines, expected {expectedLines.Length}");
        for (int i = 0; i < expectedLines.Length; i++)
        {
            string tag = expectedLines[i].Split(' ', 2)[0];
            Assert.True(actualLines[i] == expectedLines[i],
                $"fmtargs line {i + 1} [{tag}]: expected \"{expectedLines[i]}\", got \"{actualLines[i]}\"");
        }
    }

    [Theory]
    [InlineData(WordSize.Bits32, "argtest32.dis")]
    [InlineData(WordSize.Bits64, "argtest64.dis")]
    public void Entry_context_stays_nil_and_argv_is_the_second_parameter(WordSize wordSize, string fixture)
    {
        var output = new StringWriter();
        var vm = new DisVm(wordSize, output);
        vm.RegisterNativeModule(SysNative.Create(output, Path.GetTempPath()));

        var module = DisModule.Load(Path.Combine(FixtureRoot, "sys", fixture), wordSize);
        var result = vm.Run(module, 100_000, new[] { "argtest", "x" });

        Assert.True(result.ExitCode == 0, result.ExitMessage + output.ToString());
        Assert.Equal("arg-ok\n", output.ToString());
    }

    [Theory]
    [InlineData(WordSize.Bits32, "casetest32.dis")]
    [InlineData(WordSize.Bits64, "casetest64.dis")]
    public void Int_case_chooses_a_range_or_the_default(WordSize wordSize, string fixture)
    {
        foreach (var (args, expected) in new[]
        {
            (new[] { "casetest" }, "default\n"),
            (new[] { "casetest", "one" }, "one\n"),
            (new[] { "casetest", "one", "two" }, "two\n"),
        })
        {
            var output = new StringWriter();
            var vm = new DisVm(wordSize, output);
            vm.RegisterNativeModule(SysNative.Create(output, Path.GetTempPath()));

            var module = DisModule.Load(Path.Combine(FixtureRoot, "sys", fixture), wordSize);
            var result = vm.Run(module, 100_000, args);

            Assert.True(result.ExitCode == 0, result.ExitMessage + output.ToString());
            Assert.Equal(expected, output.ToString());
        }
    }

    [Theory]
    [InlineData(WordSize.Bits32, "keytest32.dis")]
    [InlineData(WordSize.Bits64, "keytest64.dis")]
    public void Keyring_shares_digests_and_ipints(WordSize wordSize, string fixture)
    {
        var output = new StringWriter();
        var vm = new DisVm(wordSize, output);
        vm.RegisterNativeModule(SysNative.Create(output, Path.GetTempPath()));
        vm.RegisterNativeModule(KeyringNative.Create());

        var module = DisModule.Load(Path.Combine(FixtureRoot, "sys", fixture), wordSize);
        var result = vm.Run(module, 100_000, new[] { "keytest" });

        Assert.True(result.ExitCode == 0, result.ExitMessage + output.ToString());
        Assert.Equal("key-ok\n", output.ToString());
    }

    [Theory]
    [InlineData(WordSize.Bits32, "dirstat32.dis")]
    [InlineData(WordSize.Bits64, "dirstat64.dis")]
    public void Dirread_stat_and_bind_use_the_sandbox(WordSize wordSize, string fixture)
    {
        string root = Directory.CreateTempSubdirectory("disvm-dirstat-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, "hello.txt"), "hello");
            Directory.CreateDirectory(Path.Combine(root, "sub"));
            File.WriteAllText(Path.Combine(root, "sub", "inner.txt"), "inner");

            var output = new StringWriter();
            var vm = new DisVm(wordSize, output);
            vm.RegisterNativeModule(SysNative.Create(output, root));

            var module = DisModule.Load(Path.Combine(FixtureRoot, "sys", fixture), wordSize);
            var result = vm.Run(module, 100_000, new[] { "dirstat" });

            Assert.True(result.ExitCode == 0, result.ExitMessage + output.ToString());
            Assert.Equal("dirstat-ok\n", output.ToString());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData(WordSize.Bits32, "crypttest32.dis")]
    [InlineData(WordSize.Bits64, "crypttest64.dis")]
    public void Crypt_module_hashes_and_rc4s(WordSize wordSize, string fixture)
    {
        var output = new StringWriter();
        var vm = new DisVm(wordSize, output);
        vm.RegisterNativeModule(SysNative.Create(output, Path.GetTempPath()));
        vm.RegisterNativeModule(CryptNative.Create());

        var module = DisModule.Load(Path.Combine(FixtureRoot, "sys", fixture), wordSize);
        var result = vm.Run(module, 100_000, new[] { "crypttest" });

        Assert.True(result.ExitCode == 0, result.ExitMessage + output.ToString());
        Assert.Equal("crypt-ok\n", output.ToString());
    }

    [Theory]
    [InlineData(WordSize.Bits32, "iptest32.dis")]
    [InlineData(WordSize.Bits64, "iptest64.dis")]
    public void IPints_module_carries_big_integers(WordSize wordSize, string fixture)
    {
        var output = new StringWriter();
        var vm = new DisVm(wordSize, output);
        vm.RegisterNativeModule(SysNative.Create(output, Path.GetTempPath()));
        vm.RegisterNativeModule(IPintsNative.Create());

        var module = DisModule.Load(Path.Combine(FixtureRoot, "sys", fixture), wordSize);
        var result = vm.Run(module, 100_000, new[] { "iptest" });

        Assert.True(result.ExitCode == 0, result.ExitMessage + output.ToString());
        Assert.Equal("ip-ok\n", output.ToString());
    }

    [Theory]
    [InlineData(WordSize.Bits32, "exctest32.dis")]
    [InlineData(WordSize.Bits64, "exctest64.dis")]
    public void Exception_handler_catches_the_named_string(WordSize wordSize, string fixture)
    {
        var output = new StringWriter();
        var vm = new DisVm(wordSize, output);
        vm.RegisterNativeModule(SysNative.Create(output, Path.GetTempPath()));

        var module = DisModule.Load(Path.Combine(FixtureRoot, "sys", fixture), wordSize);
        var result = vm.Run(module, 100_000, new[] { "exctest" });

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("caught\nafter\n", output.ToString());
    }

    [Theory]
    [InlineData(WordSize.Bits32, "boundstest32.dis")]
    [InlineData(WordSize.Bits64, "boundstest64.dis")]
    public void Runtime_faults_carry_infernos_exception_texts(WordSize wordSize, string fixture)
    {
        var output = new StringWriter();
        var vm = new DisVm(wordSize, output);
        vm.RegisterNativeModule(SysNative.Create(output, Path.GetTempPath()));

        var result = vm.Run(DisModule.Load(Path.Combine(FixtureRoot, "sys", fixture), wordSize), 1_000_000, ["boundstest"]);

        Assert.True(result.ExitCode == 0, result.ExitMessage + output.ToString());
        Assert.Equal(File.ReadAllText(Path.Combine(FixtureRoot, "sys", "boundstest.expected")), output.ToString());
    }

    [Theory]
    [InlineData(WordSize.Bits32, "boundsfail32.dis")]
    [InlineData(WordSize.Bits64, "boundsfail64.dis")]
    public void Unhandled_bounds_fault_ends_the_run_with_its_text(WordSize wordSize, string fixture)
    {
        var output = new StringWriter();
        var vm = new DisVm(wordSize, output);
        vm.RegisterNativeModule(SysNative.Create(output, Path.GetTempPath()));

        var result = vm.Run(DisModule.Load(Path.Combine(FixtureRoot, "sys", fixture), wordSize), 1_000_000, ["boundsfail"]);

        Assert.Equal("before\n", output.ToString());
        Assert.Equal("array bounds error", result.ExitMessage);
        Assert.Equal("array bounds error", result.Status);
    }

    [Fact]
    public void Unhandled_fail_raise_sets_host_exit_status()
    {
        var b = new TestModuleBuilder(WordSize.Bits64);
        int data = b.AddType(8, 0x80);
        int entry = b.AddFrameType(1);
        b.AddDefS("fail:boom", 0);
        b.MovwMpToFp(0, b.LocalOffset(0));
        b.Raise(b.LocalOffset(0));

        var module = DisModule.Load(b.Build(0, entry, dataSize: 8), WordSize.Bits64);
        var vm = new DisVm(WordSize.Bits64);
        var result = vm.Run(module);

        Assert.Equal(1, result.ExitCode);
        Assert.Equal("fail:boom", result.ExitMessage);
        Assert.Single(vm.Faults);
    }

    [Fact]
    public void Sys_exit_extension_propagates_status_and_message()
    {
        var b = new TestModuleBuilder(WordSize.Bits64);
        int w = b.Word;
        int data = b.AddType(2 * w, 0xc0); // MP0 module name, MP1 status
        int entry = b.AddFrameType(2);
        int mod = b.LocalOffset(0), frame = b.LocalOffset(1);
        b.AddDefS("Sys", 0);
        b.AddDefS("fail:oops", w);
        int group = b.AddLinkage("exit");

        b.Iload(0, group, mod);
        b.Mframe(mod, 0, frame);
        b.MovwMpToFrameIndirect(w, frame, 8 * w); // native arg 0 = status string
        b.Mcall(frame, 0, mod);
        b.Ret();

        var module = DisModule.Load(b.Build(0, entry, dataSize: 2 * w), WordSize.Bits64);
        var vm = new DisVm(WordSize.Bits64);
        vm.RegisterNativeModule(SysNative.Create(TextWriter.Null, Path.GetTempPath()));
        var result = vm.Run(module);

        Assert.Equal(1, result.ExitCode);
        Assert.Equal("fail:oops", result.ExitMessage);
    }

    [Fact]
    public void Missing_Sys_function_faults_with_its_name()
    {
        var b = new TestModuleBuilder(WordSize.Bits64);
        int w = b.Word;
        int data = b.AddType(w, 0x80);
        int entry = b.AddFrameType(1);
        b.AddDefS("Sys", 0);
        int group = b.AddLinkage("nope");
        b.Iload(0, group, b.LocalOffset(0));
        b.Ret();

        var module = DisModule.Load(b.Build(0, entry, dataSize: w), WordSize.Bits64);
        var vm = new DisVm(WordSize.Bits64);
        vm.RegisterNativeModule(SysNative.Create(TextWriter.Null, Path.GetTempPath()));

        var ex = Assert.Throws<DisRuntimeException>(() => vm.Run(module));
        Assert.Contains("Sys->nope", ex.Message);
        Assert.Contains("not implemented in DisVM v1", ex.Message);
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

    [Fact]
    public void Native_sys_exports_dial_stub_for_limbo_imports()
    {
        var output = new StringWriter();
        var sys = SysNative.Create(output, Path.GetTempPath(), new MemoryStream());
        Assert.True(sys.TryGet("dial", out var fn, out _));
        Assert.NotNull(fn);
        Assert.True(sys.TryGet("mount", out _, out _));
        Assert.True(sys.TryGet("unmount", out _, out _));
    }

}
