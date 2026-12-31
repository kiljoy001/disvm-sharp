using DisVM;

namespace DisVM.Tests;

// docs/HOSTING.md: what a kernel host (Fog) needs from the VM, by requirement number.
public class HostingTests
{
    private static string FixtureRoot => Path.Combine(AppContext.BaseDirectory, "fixtures");

    // The host's natives: nap sleeps in virtual time, mark counts, park waits on the host's task.
    private sealed class Host
    {
        public int Marks;
        public bool Completed;
        public readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly ManualResetEventSlim Parked = new();
        public readonly ManualResetEventSlim Marked = new();

        public DisNativeModule Module() => new DisNativeModule("Host")
            .Export("nap", (vm, frame) => vm.SleepCurrent(vm.ReadArgWord(frame, 0)))
            .Export("mark", (vm, frame) =>
            {
                Marks++;
                Marked.Set();
            })
            .Export("park", (vm, frame) =>
            {
                vm.BlockCurrentOn(Release.Task, () => Completed = true);
                Parked.Set();
            });
    }

    private const int Nap = 0, Mark = 1, Park = 2;

    // MP0 "Host", MP1 a raise string. Calls host function `fn` from a frame whose locals 0 and 1
    // hold the module and the callee frame.
    private sealed class Program
    {
        public readonly TestModuleBuilder B;
        public readonly int W, Group, Entry, Child;

        public Program(WordSize wordSize, string raise = "fail:x")
        {
            B = new TestModuleBuilder(wordSize);
            W = B.Word;
            B.AddType(2 * W, 0xc0);
            Entry = B.AddFrameType(3);
            Child = B.AddFrameType(3);
            B.AddDefS("Host", 0);
            B.AddDefS(raise, W);
            Group = B.AddLinkage("nap", "mark", "park");
        }

        public int L(int i) => B.LocalOffset(i);

        public void Call(int fn, int arg = 0)
        {
            B.Iload(0, Group, L(0));
            B.Mframe(L(0), fn, L(1));
            if (fn == Nap)
                B.MovwImmToIndirect(arg, L(1), 8 * W);
            B.Mcall(L(1), fn, L(0));
        }

        public void Raise()
        {
            B.MovwMpToFp(W, L(2));
            B.Raise(L(2));
        }

        public void Spawn(int pc)
        {
            B.Frame(Child, L(2));
            B.Spawn(L(2), pc);
        }

        public DisModule Build() => DisModule.Load(B.Build(0, Entry, dataSize: 2 * W), B.Word == 8 ? WordSize.Bits64 : WordSize.Bits32);
    }

    // Main spawns a child at `childPc`, then returns or raises; the child naps 10 and marks.
    private static DisModule SpawnNapMark(WordSize ws, bool mainRaises, string raise = "fail:x")
    {
        var p = new Program(ws, raise);
        int childPc = mainRaises ? 5 : 3;
        p.Spawn(childPc);                       // 0, 1
        if (mainRaises) p.Raise();              // 2, 3
        p.B.Ret();                              // 2 or 4
        Assert.Equal(childPc, p.B.InstructionCount);
        p.Call(Nap, 10);
        p.Call(Mark);
        p.B.Ret();
        return p.Build();
    }

    private static DisVm Vm(WordSize ws, Host host, bool endWithLastProg = false)
    {
        var vm = new DisVm(ws) { EndWithLastProg = endWithLastProg };
        vm.RegisterNativeModule(host.Module());
        return vm;
    }

    // ---------- H1: kill from outside ----------

    private static Task<DisExecutionResult> Start(DisVm vm, DisModule m, bool async)
        => async ? Task.Run(() => vm.RunAsync(m, long.MaxValue)) : Task.Run(() => vm.Run(m, long.MaxValue));

    // Runs a program that marks, then loops for ever, and returns once it has marked. A kill or a
    // second run outside a run means something else, so these tests wait for the mark, which
    // proves the run has begun, rather than for a guess at the scheduler.
    private static Task<DisExecutionResult> StartLooping(DisVm vm, Host host, WordSize ws, bool async = false)
    {
        var p = new Program(ws);
        p.Call(Mark);                           // 0, 1, 2
        p.B.Jmp(p.B.InstructionCount);          // 3
        var run = Start(vm, p.Build(), async);
        Assert.True(host.Marked.Wait(TimeSpan.FromSeconds(30)));
        return run;
    }

    [Theory]
    [InlineData(WordSize.Bits32, false, "killed")]
    [InlineData(WordSize.Bits64, false, "killed")]
    [InlineData(WordSize.Bits64, true, "killed")]
    [InlineData(WordSize.Bits64, false, "fail:kept")] // a kill's status is never read as a raise
    public async Task H1_1_H1_2_KillStopsARunningProg(WordSize ws, bool async, string status)
    {
        var host = new Host();
        var vm = Vm(ws, host);
        var run = StartLooping(vm, host, ws, async);
        Assert.False(run.IsCompleted);

        vm.Kill(status);
        var r = await run.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(r.Killed);
        Assert.Equal(status, r.Status);
        Assert.Equal(1, r.ExitCode);
    }

    [Theory]
    [InlineData(WordSize.Bits32, false)]
    [InlineData(WordSize.Bits64, false)]
    [InlineData(WordSize.Bits64, true)]
    public async Task H1_1_H1_3_KillStopsARunWaitingForIoAndNoCompletionRunsAfter(WordSize ws, bool async)
    {
        var p = new Program(ws);
        p.Call(Park);
        p.Call(Mark);
        p.B.Ret();
        var host = new Host();
        var vm = Vm(ws, host);
        var run = Start(vm, p.Build(), async);
        Assert.True(host.Parked.Wait(5000));

        vm.Kill("gone");
        var r = await run.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(r.Killed);
        Assert.Equal("gone", r.Status);

        host.Release.SetResult();
        await Task.Delay(50);
        Assert.False(host.Completed);
        Assert.Equal(0, host.Marks);
    }

    [Fact]
    public async Task H1_1_KillStopsARunWaitingOnASleepersWallClock()
    {
        // A sleeper beside parked I/O waits in wall time; a kill does not wait for it.
        var q = new Program(WordSize.Bits64);
        q.Spawn(6);           // 0, 1
        q.Call(Park);         // 2, 3, 4
        q.B.Ret();            // 5
        Assert.Equal(6, q.B.InstructionCount);
        q.Call(Nap, 60_000);  // child
        q.B.Ret();
        var host = new Host();
        var vm = Vm(WordSize.Bits64, host);
        var run = Start(vm, q.Build(), async: false);
        Assert.True(host.Parked.Wait(5000));
        await Task.Delay(50);

        vm.Kill("k");
        var r = await run.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(r.Killed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASleeperWakesInItsTimeHoweverOftenIoCompletes(bool async)
    {
        // A held key: the host's I/O completes every 10 ms, sooner than the 100 ms the child
        // sleeps. Its wait is not begun again each time.
        const int keys = 60;
        var q = new Program(WordSize.Bits64);
        q.Spawn(2 + 3 * keys + 1);
        for (int i = 0; i < keys; i++) q.Call(Park);
        q.B.Ret();
        Assert.Equal(2 + 3 * keys + 1, q.B.InstructionCount);
        q.Call(Nap, 100);
        q.Call(Mark);
        q.B.Ret();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        int done = 0, doneAtMark = -1;
        long markedAt = -1;
        var host = new DisNativeModule("Host")
            .Export("nap", (vm, frame) => vm.SleepCurrent(vm.ReadArgWord(frame, 0)))
            .Export("mark", (_, _) => (markedAt, doneAtMark) = (clock.ElapsedMilliseconds, done))
            .Export("park", (vm, _) => vm.BlockCurrentOn(Task.Delay(10), () => done++));
        var machine = new DisVm(WordSize.Bits64);
        machine.RegisterNativeModule(host);

        await Start(machine, q.Build(), async).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal(keys, done);
        Assert.InRange(markedAt, 90, long.MaxValue);
        Assert.InRange(doneAtMark, 1, keys - 1);
    }

    [Fact]
    public async Task H1_4_TheFirstKillWins()
    {
        var host = new Host();
        var vm = Vm(WordSize.Bits64, host);
        var run = StartLooping(vm, host, WordSize.Bits64);
        vm.Kill("first");
        vm.Kill("second");
        var r = await run.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("first", r.Status);
    }

    [Fact]
    public void H1_4_AKillOutsideARunDoesNotAffectTheNextRun()
    {
        var p = new Program(WordSize.Bits64);
        p.Call(Mark);
        p.B.Ret();
        var m = p.Build();
        var host = new Host();
        var vm = Vm(WordSize.Bits64, host);

        vm.Kill("early");
        var first = vm.Run(m);
        Assert.False(first.Killed);
        Assert.Equal("", first.Status);

        vm.Kill("late");
        var second = vm.Run(m);
        Assert.False(second.Killed);
        Assert.Equal(2, host.Marks);
    }

    [Fact]
    public async Task H1_5_ASecondRunWhileRunningIsRefused()
    {
        var other = new Program(WordSize.Bits64);
        other.B.Ret();
        var m = other.Build();
        var host = new Host();
        var vm = Vm(WordSize.Bits64, host);
        var run = StartLooping(vm, host, WordSize.Bits64);

        Assert.Contains("already running", Assert.Throws<InvalidOperationException>(() => vm.Run(m)).Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => vm.RunAsync(m));
        Assert.Throws<ArgumentNullException>(() => vm.Kill(null!));
        Assert.False(run.IsCompleted);
        vm.Kill("k");
        Assert.Equal("k", (await run.WaitAsync(TimeSpan.FromSeconds(5))).Status);
    }

    // ---------- H2: the run ends with its last Prog ----------

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void H2_1_ByDefaultTheFirstProgsReturnEndsTheRun(WordSize ws)
    {
        var host = new Host();
        var r = Vm(ws, host).Run(SpawnNapMark(ws, mainRaises: false));
        Assert.Equal(0, host.Marks);
        Assert.Equal("", r.Status);
    }

    [Theory]
    [InlineData(WordSize.Bits32, false)]
    [InlineData(WordSize.Bits64, false)]
    [InlineData(WordSize.Bits64, true)]
    public async Task H2_2_WithEndWithLastProgTheRunWaitsForEveryProg(WordSize ws, bool async)
    {
        var host = new Host();
        var vm = Vm(ws, host, endWithLastProg: true);
        var m = SpawnNapMark(ws, mainRaises: false);
        var r = async ? await vm.RunAsync(m) : vm.Run(m);
        Assert.Equal(1, host.Marks);
        Assert.Equal("", r.Status);
        Assert.False(r.Killed);
        Assert.Equal(10, vm.CurrentTimeMs);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void H2_3_AnUncaughtExceptionInTheFirstProgEndsTheRunAtOnce(bool endWithLastProg)
    {
        var host = new Host();
        var r = Vm(WordSize.Bits64, host, endWithLastProg).Run(SpawnNapMark(WordSize.Bits64, mainRaises: true));
        Assert.Equal(0, host.Marks);
        Assert.Equal("x", r.Status);
        Assert.Equal(1, r.ExitCode);
    }

    [Fact]
    public void H2_3_AnUncaughtExceptionInAnotherProgEndsOnlyThatProg()
    {
        var p = new Program(WordSize.Bits64);
        p.Spawn(6);           // 0, 1: raises
        p.Spawn(9);           // 2, 3: naps and marks
        p.B.Ret();            // 4
        p.B.Ret();            // 5 (unused)
        Assert.Equal(6, p.B.InstructionCount);
        p.Raise();            // 6, 7
        p.B.Ret();            // 8
        Assert.Equal(9, p.B.InstructionCount);
        p.Call(Nap, 5);
        p.Call(Mark);
        p.B.Ret();
        var host = new Host();
        var vm = Vm(WordSize.Bits64, host, endWithLastProg: true);
        var r = vm.Run(p.Build());
        Assert.Equal(1, host.Marks);
        Assert.Equal("", r.Status);
        Assert.Single(vm.Faults);
    }

    [Fact]
    public void H2_4_ProgsLeftBlockedForeverAreADeadlock()
    {
        var p = new Program(WordSize.Bits64);
        p.Spawn(3);              // 0, 1
        p.B.Ret();               // 2
        p.B.Newcw(0, p.L(0));    // 3: child
        p.B.Recv(p.L(0), p.L(1));
        p.B.Ret();
        var vm = Vm(WordSize.Bits64, new Host(), endWithLastProg: true);
        var e = Assert.Throws<DisRuntimeException>(() => vm.Run(p.Build()));
        Assert.Contains("deadlock", e.Message);
    }

    // ---------- H3: status ----------

    [Theory]
    [InlineData("fail:boom", "boom", 1)]
    [InlineData("fail:", "", 1)]
    [InlineData("boom", "boom", 0)]
    public void H3_AnUncaughtRaiseGivesInfernosStatus(string raise, string status, int exitCode)
    {
        var p = new Program(WordSize.Bits64, raise);
        p.Raise();
        var r = Vm(WordSize.Bits64, new Host()).Run(p.Build());
        Assert.Equal(status, r.Status);
        Assert.Equal(exitCode, r.ExitCode);
        Assert.Equal(raise, r.ExitMessage);
        Assert.False(r.Killed);
    }

    [Fact]
    public void H3_ReturningFromInitIsTheEmptyStatus()
    {
        var p = new Program(WordSize.Bits64);
        p.B.Ret();
        var r = Vm(WordSize.Bits64, new Host()).Run(p.Build());
        Assert.Equal("", r.Status);
        Assert.Null(r.ExitMessage);
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("fail:oops", "oops")]
    [InlineData("bye", "bye")]
    public void H3_SysExitIsReadAsAnUncaughtException(string? why, string status)
    {
        var b = new TestModuleBuilder(WordSize.Bits64);
        int w = b.Word;
        b.AddType(2 * w, 0xc0);
        int entry = b.AddFrameType(2);
        int mod = b.LocalOffset(0), frame = b.LocalOffset(1);
        b.AddDefS("Sys", 0);
        if (why is not null)
            b.AddDefS(why, w); // otherwise MP1 stays H, a nil string
        int group = b.AddLinkage("exit");
        b.Iload(0, group, mod);
        b.Mframe(mod, 0, frame);
        b.MovwMpToFrameIndirect(w, frame, 8 * w);
        b.Mcall(frame, 0, mod);
        b.Ret();

        var vm = new DisVm(WordSize.Bits64);
        vm.RegisterNativeModule(SysNative.Create(TextWriter.Null, Path.GetTempPath()));
        var r = vm.Run(DisModule.Load(b.Build(0, entry, dataSize: 2 * w), WordSize.Bits64));
        Assert.Equal(status, r.Status);
    }

    // ---------- H4: Sys building blocks ----------

    private static readonly string[] Pure = ["sprint", "aprint", "byte2char", "char2byte", "utfbytes", "tokenize"];

    [Fact]
    public void H4_1_SignaturesAreSysNativesOwn()
    {
        var sys = SysNative.Create(TextWriter.Null, Path.GetTempPath(), Stream.Null);
        Assert.NotEmpty(SysNative.Signatures);
        foreach (var (name, sig) in SysNative.Signatures)
        {
            Assert.True(sys.TryGet(name, out _, out int exported), name);
            Assert.Equal(sig, exported);
        }
        // spot checks against libinterp/sysmod.h
        Assert.Equal(unchecked((int)0x1478f993), SysNative.Signatures["fildes"]);
        Assert.Equal(unchecked((int)0xac849033), SysNative.Signatures["print"]);
        Assert.Equal(0x7cfef557, SysNative.Signatures["read"]);
        Assert.Equal(0x57338f20, SysNative.Signatures["tokenize"]);
        Assert.False(SysNative.Signatures.ContainsKey("close"));
        Assert.False(SysNative.Signatures.ContainsKey("exit"));
    }

    [Fact]
    public void H4_2_AddPureExportsOnlyThePureFunctionsWithTheirSignatures()
    {
        var m = SysNative.AddPure(new DisNativeModule("Sys"));
        Assert.Equal(Pure.Length, m.FunctionCount);
        foreach (var name in Pure)
        {
            Assert.True(m.TryGet(name, out _, out int sig), name);
            Assert.Equal(SysNative.Signatures[name], sig);
        }
        Assert.False(m.TryGet("open", out _, out _));
        Assert.False(m.TryGet("print", out _, out _));
    }

    // A host's own $Sys: AddPure plus fildes, print, werrstr and pctl of its own, print using Format.
    private static DisNativeModule HostSys(TextWriter output) => SysNative.AddPure(new DisNativeModule("Sys"))
        .Export("fildes", SysNative.Signatures["fildes"], (vm, f) => vm.SetReturnHandle(f, vm.Heap.NewFd(vm.ReadArgWord(f, 0), true, true).Handle))
        .Export("print", SysNative.Signatures["print"], (vm, f) =>
        {
            string s = SysNative.Format(vm, f, vm.ReadArgString(f, 0) ?? "", 1);
            output.Write(s);
            vm.SetReturnWord(f, s.Length);
        })
        .Export("werrstr", SysNative.Signatures["werrstr"], (vm, f) =>
        {
            vm.LastError = vm.ReadArgString(f, 0) ?? "";
            vm.SetReturnWord(f, 0);
        })
        .Export("pctl", SysNative.Signatures["pctl"], (vm, f) => vm.SetReturnWord(f, 0));

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void H4_2_H4_3_H4_4_AHostSysRunsTheSameAsSysNative(WordSize ws)
    {
        var fixture = Path.Combine(FixtureRoot, "sys", ws == WordSize.Bits64 ? "hosttest64.dis" : "hosttest32.dis");
        string Run(DisNativeModule sys, StringWriter output)
        {
            var vm = new DisVm(ws, output);
            vm.RegisterNativeModule(sys);
            var r = vm.Run(DisModule.Load(fixture, ws), 100_000, ["hosttest"]);
            Assert.True(r.ExitCode == 0, r.ExitMessage);
            return output.ToString();
        }

        var own = new StringWriter();
        var native = new StringWriter();
        Assert.Equal("3 3 3 k=7 3 8364 3 1 why\n", Run(HostSys(own), own));
        Assert.Equal("3 3 3 k=7 3 8364 3 1 why\n", Run(SysNative.Create(native, Path.GetTempPath(), Stream.Null), native));
    }

    [Theory]
    [InlineData(WordSize.Bits32, "chartest32.dis", "char-ok\n")]
    [InlineData(WordSize.Bits64, "chartest64.dis", "char-ok\n")]
    [InlineData(WordSize.Bits32, "systest32.dis", "")]
    public void H4_2_InfernoFixturesRunOnAHostSys(WordSize ws, string fixture, string expected)
    {
        var output = new StringWriter();
        var vm = new DisVm(ws, output);
        vm.RegisterNativeModule(HostSys(output));
        var r = vm.Run(DisModule.Load(Path.Combine(FixtureRoot, "sys", fixture), ws), 100_000, ["t"]);
        Assert.True(r.ExitCode == 0, r.ExitMessage);
        Assert.Equal(expected, output.ToString());
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void H4_2_InfernosEchoRunsOnAHostSys(WordSize ws)
    {
        // echo writes through fildes(1) and sys->write, and imports fprint for its error; the host
        // supplies both.
        var output = new MemoryStream();
        var sys = HostSys(TextWriter.Null)
            .Export("write", SysNative.Signatures["write"], (vm, f) =>
            {
                var fd = (DisFd)vm.ReadArgRef(f, 0)!;
                var a = (DisArray)vm.ReadArgRef(f, 1)!;
                int n = vm.ReadArgWord(f, 2);
                Assert.Equal(1, fd.Fd);
                output.Write(a.Data, a.Offset, n);
                vm.SetReturnWord(f, n);
            })
            .Export("fprint", SysNative.Signatures["fprint"], (vm, f) =>
                vm.SetReturnWord(f, SysNative.Format(vm, f, vm.ReadArgString(f, 1) ?? "", 2).Length));
        var vm = new DisVm(ws);
        vm.RegisterNativeModule(sys);
        var dir = ws == WordSize.Bits64 ? "purgatorio64" : "purgatorio32";
        var r = vm.Run(DisModule.Load(Path.Combine(FixtureRoot, dir, "echo.dis"), ws), 1_000_000, ["echo", "hello", "fog"]);
        Assert.True(r.ExitCode == 0, r.ExitMessage);
        Assert.Equal("hello fog\n", System.Text.Encoding.UTF8.GetString(output.ToArray()));
    }

    // ---------- H7: a module source ----------

    private static string Bits(WordSize ws) => ws == WordSize.Bits64 ? "64" : "32";

    private static string SysPath(string name) => Path.Combine(FixtureRoot, "sys", name);

    private static byte[] Greet(WordSize ws) => File.ReadAllBytes(SysPath($"greet{Bits(ws)}.dis"));

    private static DisModule LoadTest(WordSize ws) => DisModule.Load(SysPath($"loadtest{Bits(ws)}.dis"), ws);

    // The host's module source: records every path it is asked for and answers with Reply's task.
    private sealed class Source
    {
        public readonly List<string> Asked = [];
        public readonly ManualResetEventSlim WasAsked = new();
        public Func<string, Task<byte[]>> Reply = _ => Task.FromException<byte[]>(new IOException("no reply"));

        public Task<byte[]> Read(string path)
        {
            lock (Asked) Asked.Add(path);
            WasAsked.Set();
            return Reply(path);
        }
    }

    private static DisVm SourceVm(WordSize ws, Source source, TextWriter output)
    {
        var vm = new DisVm(ws) { ModuleSource = source.Read };
        vm.RegisterNativeModule(HostSys(output));
        return vm;
    }

    // Runs loadtest with argv's (type, path) pairs on a VM whose module source is `source`.
    private static string RunLoadTest(WordSize ws, Source source, params string[] pairs)
    {
        var output = new StringWriter();
        var r = SourceVm(ws, source, output).Run(LoadTest(ws), 1_000_000, ["loadtest", .. pairs]);
        Assert.True(r.ExitCode == 0, r.ExitMessage);
        return output.ToString();
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void H7_1_H7_2_LoadAsksTheSourceForThePathAndRunsWhatItGives(WordSize ws)
    {
        var source = new Source { Reply = _ => Task.FromResult(Greet(ws)) };
        Assert.Equal("hello from greet\n", RunLoadTest(ws, source, "greet", "/dis/lib/greet.dis"));
        Assert.Equal(["/dis/lib/greet.dis"], source.Asked);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void H7_1_WithASourceNeitherModuleRootNorTheHostsDiskIsRead(WordSize ws)
    {
        // Both paths name the real greet fixture on the host, one under ModuleRoot and one whole;
        // the source has neither, so both loads fail.
        string file = $"greet{Bits(ws)}.dis";
        var source = new Source { Reply = path => Task.FromException<byte[]>(new IOException($"'{path}' file does not exist")) };
        var output = new StringWriter();
        var vm = SourceVm(ws, source, output);
        vm.ModuleRoot = Path.Combine(FixtureRoot, "sys");
        var r = vm.Run(LoadTest(ws), 1_000_000, ["loadtest", "greet", "/" + file, "greet", SysPath(file)]);
        Assert.True(r.ExitCode == 0, r.ExitMessage);
        Assert.Equal($"nil: '/{file}' file does not exist\nnil: '{SysPath(file)}' file does not exist\n", output.ToString());
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void H7_1_AModuleTheHostRegisteredIsNotAskedOfTheSource(WordSize ws)
    {
        var source = new Source();
        var output = new StringWriter();
        var vm = SourceVm(ws, source, output);
        vm.RegisterModule("/dis/lib/greet.dis", DisModule.Load(Greet(ws), ws, "greet"));
        var r = vm.Run(LoadTest(ws), 1_000_000, ["loadtest", "greet", "/dis/lib/greet.dis"]);
        Assert.True(r.ExitCode == 0, r.ExitMessage);
        Assert.Equal("hello from greet\n", output.ToString());
        Assert.Empty(source.Asked);
    }

    [Theory]
    [InlineData(WordSize.Bits32, false)]
    [InlineData(WordSize.Bits64, false)]
    [InlineData(WordSize.Bits64, true)]
    public async Task H7_1_ALoadParksItsProgUntilTheSourcesTaskCompletes(WordSize ws, bool async)
    {
        var reply = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new Source { Reply = _ => reply.Task };
        var output = new StringWriter();
        var vm = SourceVm(ws, source, output);
        var run = Start(vm, LoadTest(ws), async, ["loadtest", "greet", "/dis/lib/greet.dis"]);
        Assert.True(source.WasAsked.Wait(TimeSpan.FromSeconds(30)));
        Assert.False(run.IsCompleted);
        Assert.Equal("", output.ToString());
        reply.SetResult(Greet(ws));
        var r = await run.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(r.ExitCode == 0, r.ExitMessage);
        Assert.Equal("hello from greet\n", output.ToString());
    }

    private static Task<DisExecutionResult> Start(DisVm vm, DisModule m, bool async, string[] args)
        => async ? Task.Run(() => vm.RunAsync(m, long.MaxValue, args)) : Task.Run(() => vm.Run(m, long.MaxValue, args));

    // The signatures the typed load disagrees on: greet's export, then loadtest's Typed import.
    private static (int Exported, int Imported) TypedSignatures(WordSize ws)
    {
        int exported = DisModule.Load(Greet(ws), ws, "greet").ExternalLinks.Single(l => l.Name == "greet").Signature;
        int imported = LoadTest(ws).LinkageDescriptors
            .SelectMany(d => d.Imports)
            .Single(i => i.Name == "greet" && i.Signature != exported).Signature;
        return (exported, imported);
    }

    private static string ParseError(byte[] image, WordSize ws)
        => Assert.ThrowsAny<Exception>(() => DisModule.Load(image, ws, "/bad")).Message;

    [Theory]
    [InlineData(WordSize.Bits32, "fails")]
    [InlineData(WordSize.Bits64, "fails")]
    [InlineData(WordSize.Bits64, "throws")]
    [InlineData(WordSize.Bits32, "garbage")]
    [InlineData(WordSize.Bits64, "garbage")]
    [InlineData(WordSize.Bits32, "badinit")]
    [InlineData(WordSize.Bits64, "badinit")]
    [InlineData(WordSize.Bits64, "cancelled")]
    [InlineData(WordSize.Bits32, "noframe")]
    [InlineData(WordSize.Bits64, "noframe")]
    [InlineData(WordSize.Bits32, "nope")]
    [InlineData(WordSize.Bits64, "nope")]
    [InlineData(WordSize.Bits32, "typed")]
    [InlineData(WordSize.Bits64, "typed")]
    public void H7_3_ALoadThatCannotCompleteGivesNilAndTheErrorAndTheProgGoesOn(WordSize ws, string why)
    {
        byte[] garbage = "not a dis module"u8.ToArray();
        // Found by ModuleSourcePropertyTests: greet's header with its module data size zeroed
        // parses, but its data initialisers then lie outside the module data.
        byte[] badinit = Greet(ws);
        badinit[9] = 0;
        // greet's header with its type count zeroed: greet's export names a descriptor it lacks.
        byte[] noframe = Greet(ws);
        noframe[25] = 0;
        var (exported, imported) = TypedSignatures(ws);
        var source = new Source
        {
            Reply = path => path == "/ok" ? Task.FromResult(Greet(ws)) : why switch
            {
                "fails" => Task.FromException<byte[]>(new IOException("permission denied")),
                "throws" => throw new IOException("permission denied"),
                "garbage" => Task.FromResult(garbage),
                "badinit" => Task.FromResult(badinit),
                "cancelled" => Task.FromCanceled<byte[]>(new CancellationToken(true)),
                "noframe" => Task.FromResult(noframe),
                _ => Task.FromResult(Greet(ws)),
            },
        };
        string kind = why is "nope" or "typed" ? why : "greet";
        string error = why switch
        {
            "fails" or "throws" => "permission denied",
            "garbage" => ParseError(garbage, ws),
            "badinit" => "module data initialiser out of range",
            "cancelled" => "load cancelled",
            "noframe" => "link greet has no frame type",
            "nope" => "link failed fn Greet->nope() not implemented",
            _ => $"link typecheck Greet->greet() {exported:x}/{imported:x}",
        };
        Assert.Equal($"nil: {error}\nhello from greet\n", RunLoadTest(ws, source, kind, "/bad", "greet", "/ok"));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void H7_3_AFailedLoadLeavesNilInAVariableThatHeldAModule(WordSize ws)
    {
        var source = new Source
        {
            Reply = path => path == "/ok" ? Task.FromResult(Greet(ws)) : Task.FromException<byte[]>(new IOException("gone")),
        };
        Assert.Equal("hello from greet\nnil: gone\n", RunLoadTest(ws, source, "kept", "/ok", "kept", "/bad"));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void H7_4_AnUnknownDollarNameIsNotAskedOfTheSource(WordSize ws)
    {
        var source = new Source { Reply = _ => Task.FromResult(Greet(ws)) };
        Assert.Equal("nil: module not built-in\n", RunLoadTest(ws, source, "greet", "$Greet"));
        Assert.Empty(source.Asked);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void H7_5_EveryLoadAsksTheSourceAgain(WordSize ws)
    {
        int asked = 0;
        var source = new Source
        {
            Reply = _ => ++asked == 1 ? Task.FromResult(Greet(ws)) : Task.FromException<byte[]>(new IOException("gone")),
        };
        Assert.Equal("hello from greet\nnil: gone\n", RunLoadTest(ws, source, "greet", "/g", "greet", "/g"));
        Assert.Equal(["/g", "/g"], source.Asked);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task H7_6_AKillWhileALoadIsParkedEndsTheRunAndTheLoadNeverCompletes(bool async)
    {
        var reply = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new Source { Reply = _ => reply.Task };
        var output = new StringWriter();
        var vm = SourceVm(WordSize.Bits64, source, output);
        var run = Start(vm, LoadTest(WordSize.Bits64), async, ["loadtest", "greet", "/dis/lib/greet.dis"]);
        Assert.True(source.WasAsked.Wait(TimeSpan.FromSeconds(30)));
        vm.Kill("killed");
        var r = await run.WaitAsync(TimeSpan.FromSeconds(30));
        reply.SetResult(Greet(WordSize.Bits64));
        Assert.True(r.Killed);
        Assert.Equal("killed", r.Status);
        Assert.Equal("", output.ToString());
    }

    // ---------- H11, H12: a Prog's host slot, error string and id ----------

    // The same three links as Program's: nap(n) makes the running Prog's host object and error
    // string n and "e{n}", mark records what the running Prog holds, and park waits on the host's
    // task, recording in its completion what the running Prog holds and setting its error string.
    private sealed class ProgHost
    {
        public readonly List<(int Id, object? Host, string Error)> Marks = new();
        public (int Id, object? Host)? Completion;
        public readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly ManualResetEventSlim Parked = new();

        public DisNativeModule Module() => new DisNativeModule("Host")
            .Export("nap", (vm, frame) =>
            {
                int n = vm.ReadArgWord(frame, 0);
                vm.ProgHost = n;
                vm.LastError = $"e{n}";
            })
            .Export("mark", (vm, frame) => Marks.Add((vm.CurrentProgId, vm.ProgHost, vm.LastError)))
            .Export("park", (vm, frame) =>
            {
                vm.BlockCurrentOn(Release.Task, () =>
                {
                    Completion = (vm.CurrentProgId, vm.ProgHost);
                    vm.LastError = "parked";
                });
                Parked.Set();
            });
    }

    // A host object that counts its holders.
    private sealed class Counted : IDisProgHost
    {
        public int Shares, Releases;

        public object Share(int id)
        {
            Shares++;
            return this;
        }

        public void Ended(string module, string status) => Releases++;
    }

    private static DisVm ProgVm(WordSize ws, ProgHost host)
    {
        var vm = new DisVm(ws) { EndWithLastProg = true };
        vm.RegisterNativeModule(host.Module());
        return vm;
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void H11_1_H11_2_ASpawnedProgStartsWithItsSpawnersSlotAndAnEmptyErrorString(WordSize ws)
    {
        var host = new ProgHost();
        var p = new Program(ws);
        p.Call(Nap, 7);                         // 0-3
        p.Spawn(10);                            // 4, 5
        p.Call(Mark);                           // 6-8
        p.B.Ret();                              // 9
        Assert.Equal(10, p.B.InstructionCount);
        p.Call(Mark);                           // the child: marks, makes its slot 9, marks
        p.Call(Nap, 9);
        p.Call(Mark);
        p.B.Ret();
        var r = ProgVm(ws, host).Run(p.Build());
        Assert.Equal("", r.Status);
        var byProg = host.Marks.GroupBy(m => m.Id).ToDictionary(g => g.Key, g => g.Select(m => (m.Host, m.Error)).ToArray());
        Assert.Equal(new (object?, string)[] { (7, "e7") }, byProg[0]);
        Assert.Equal(new (object?, string)[] { (7, ""), (9, "e9") }, byProg[1]);
    }

    [Fact]
    public void H11_1_OutsideARunTheSlotIsNullAndSettingItIsIgnored()
    {
        var vm = new DisVm(WordSize.Bits64) { ProgHost = 3 };
        Assert.Null(vm.ProgHost);
        Assert.Equal(-1, vm.CurrentProgId);
    }

    [Fact]
    public void H11_2_AnErrorStringSetOutsideARunIsTheFirstProgs()
    {
        var host = new ProgHost();
        var p = new Program(WordSize.Bits64);
        p.Call(Mark);
        p.B.Ret();
        var vm = ProgVm(WordSize.Bits64, host);
        vm.LastError = "before";
        vm.Run(p.Build());
        Assert.Equal("before", Assert.Single(host.Marks).Error);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void H11_3_ACountingSlotIsSharedWithEachSpawnedProgAndReleasedAsEachEnds(WordSize ws)
    {
        var counted = new Counted();
        int held = 0;
        var p = new Program(ws);
        p.Call(Nap, 0);                         // 0-3: the slot becomes the counter
        p.Spawn(9);                             // 4, 5
        p.Spawn(9);                             // 6, 7
        p.B.Ret();                              // 8
        Assert.Equal(9, p.B.InstructionCount);
        p.Call(Mark);                           // each child
        p.B.Ret();
        var vm = new DisVm(ws) { EndWithLastProg = true };
        vm.RegisterNativeModule(new DisNativeModule("Host")
            .Export("nap", (v, f) => v.ProgHost = counted)
            .Export("mark", (v, f) => held += ReferenceEquals(counted, v.ProgHost) ? 1 : 0)
            .Export("park", (v, f) => { }));
        var r = vm.Run(p.Build());
        Assert.Equal("", r.Status);
        Assert.Equal(2, held);
        Assert.Equal(2, counted.Shares);
        Assert.Equal(3, counted.Releases);
    }

    [Fact]
    public void H11_3_AProgEndedByAFaultReleasesItsSlot()
    {
        var counted = new Counted();
        var p = new Program(WordSize.Bits64);
        p.Call(Nap, 0);                         // 0-3
        p.Spawn(7);                             // 4, 5
        p.B.Ret();                              // 6
        Assert.Equal(7, p.B.InstructionCount);
        p.Raise();                              // the child raises and is not caught
        p.B.Ret();
        var vm = new DisVm(WordSize.Bits64) { EndWithLastProg = true };
        vm.RegisterNativeModule(new DisNativeModule("Host")
            .Export("nap", (v, f) => v.ProgHost = counted)
            .Export("mark", (v, f) => { })
            .Export("park", (v, f) => { }));
        vm.Run(p.Build());
        Assert.Single(vm.Faults);
        Assert.Equal((1, 2), (counted.Shares, counted.Releases));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public async Task H11_4_AParkedProgsCompletionRunsAsThatProg(WordSize ws)
    {
        var host = new ProgHost();
        var p = new Program(ws);
        p.Spawn(10);                            // 0, 1
        p.Call(Nap, 7);                         // 2-5
        p.Call(Mark);                           // 6-8: main marks and ends while the child is parked
        p.B.Ret();                              // 9
        Assert.Equal(10, p.B.InstructionCount);
        p.Call(Nap, 9);                         // the child: slot 9, parks, marks
        p.Call(Park);
        p.Call(Mark);
        p.B.Ret();
        var vm = ProgVm(ws, host);
        var run = Task.Run(() => vm.Run(p.Build()));
        Assert.True(host.Parked.Wait(TimeSpan.FromSeconds(30)));
        host.Release.SetResult();
        var r = await run.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal("", r.Status);
        Assert.Equal((1, (object?)9), host.Completion);
        Assert.Contains((0, (object?)7, "e7"), host.Marks);
        Assert.Contains((1, (object?)9, "parked"), host.Marks);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void H12_TheHostNumbersEveryProg(WordSize ws)
    {
        var host = new ProgHost();
        int next = 0;
        var vm = ProgVm(ws, host);
        vm.ProgIds = () => next += 100;
        var q = new Program(ws);
        q.Spawn(6);                             // 0, 1
        q.Call(Mark);                           // 2-4
        q.B.Ret();                              // 5
        Assert.Equal(6, q.B.InstructionCount);
        q.Call(Mark);
        q.B.Ret();
        vm.Run(q.Build());
        Assert.Equal(new[] { 100, 200 }, host.Marks.Select(m => m.Id).Order());
    }

    // ---------- H13: load of $self ----------

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void H13_LoadOfSelfIsTheRunningModuleSharingItsData(WordSize ws)
    {
        var output = new StringWriter();
        var vm = new DisVm(ws) { ModuleSource = _ => throw new IOException("never asked") };
        vm.RegisterNativeModule(HostSys(output));
        var r = vm.Run(DisModule.Load(SysPath($"selftest{Bits(ws)}.dis"), ws), 1_000_000, ["selftest"]);
        Assert.True(r.ExitCode == 0, r.ExitMessage);
        Assert.Equal("42\n41\nother: module not built-in\n", output.ToString());
    }

    // ---------- H14: Prog groups and kills ----------

    // Every Prog holds the same recorder, which keeps each holder's end.
    private sealed class Recorder : IDisProgHost
    {
        public readonly List<(string Module, string Status)> Ends = new();

        public readonly List<int> Shared = new();

        public object Share(int id)
        {
            lock (Shared) Shared.Add(id);
            return this;
        }

        public void Ended(string module, string status)
        {
            lock (Ends) Ends.Add((module, status));
        }
    }

    // nap makes the running Prog a group of its own, mark records its id and group, and park waits
    // on a task of its own, counting the parked.
    private sealed class GroupHost
    {
        public readonly List<(int Id, int Group)> Marks = new();
        public readonly Dictionary<int, TaskCompletionSource> Parks = new();
        public readonly CountdownEvent Parked;

        public GroupHost(int parks) => Parked = new CountdownEvent(parks);

        public TaskCompletionSource Park(int id)
        {
            lock (Parks)
            {
                if (!Parks.TryGetValue(id, out var tcs))
                    Parks[id] = tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                return tcs;
            }
        }

        public DisNativeModule Module() => new DisNativeModule("Host")
            .Export("nap", (vm, frame) => vm.NewProgGroup())
            .Export("mark", (vm, frame) =>
            {
                lock (Marks) Marks.Add((vm.CurrentProgId, vm.CurrentProgGroup));
            })
            .Export("park", (vm, frame) =>
            {
                vm.BlockCurrentOn(Park(vm.CurrentProgId).Task, () => { });
                Parked.Signal();
            });
    }

    // main spawns X and Y and returns; X parks, then marks; Y makes a group, spawns Z, parks and
    // marks; Z marks, parks and marks. Ids: main 0, X 1, Y 2, Z 3.
    private static DisModule Groups(WordSize ws)
    {
        var p = new Program(ws);
        p.Spawn(5);                             // 0, 1: X
        p.Spawn(12);                            // 2, 3: Y
        p.B.Ret();                              // 4
        Assert.Equal(5, p.B.InstructionCount);
        p.Call(Park);                           // X: 5-7
        p.Call(Mark);                           // 8-10
        p.B.Ret();                              // 11
        Assert.Equal(12, p.B.InstructionCount);
        p.Call(Nap, 0);                         // Y: 12-15, a group of its own
        p.Spawn(25);                            // 16, 17: Z
        p.Call(Park);                           // 18-20
        p.Call(Mark);                           // 21-23
        p.B.Ret();                              // 24
        Assert.Equal(25, p.B.InstructionCount);
        p.Call(Mark);                           // Z: 25-27
        p.Call(Park);                           // 28-30
        p.Call(Mark);                           // 31-33
        p.B.Ret();
        return p.Build();
    }

    [Theory]
    [InlineData(WordSize.Bits32, false)]
    [InlineData(WordSize.Bits64, false)]
    [InlineData(WordSize.Bits64, true)]
    public async Task H14_AGroupKillEndsTheGroupsProgsParkedOnTheHostAndNoOthers(WordSize ws, bool async)
    {
        var host = new GroupHost(3);
        var recorder = new Recorder();
        var vm = new DisVm(ws) { EndWithLastProg = true, FirstProgHost = recorder };
        vm.RegisterNativeModule(host.Module());
        var m = Groups(ws);
        var run = Start(vm, m, async);
        Assert.True(host.Parked.Wait(TimeSpan.FromSeconds(30)));
        vm.KillProgGroup(2);
        host.Park(1).SetResult();
        var r = await run.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal("", r.Status);
        Assert.False(r.Killed);
        Assert.Equal(new[] { (1, 0), (3, 2) }, host.Marks.Order());
        Assert.Equal(new[] { "", "", "killed", "killed" }, recorder.Ends.Select(e => e.Status).Order());
        Assert.Equal(new[] { 0, 1, 2, 3 }, recorder.Shared.Order());
        Assert.All(recorder.Ends, e => Assert.Equal(m.Name, e.Module));
    }

    [Fact]
    public async Task H14_AKillEndsOneProgAndItsCompletionNeverRuns()
    {
        var host = new ProgHost();
        var p = new Program(WordSize.Bits64);
        p.Spawn(3);                             // 0, 1
        p.B.Ret();                              // 2
        p.Call(Park);                           // the child: 3-5
        p.Call(Mark);
        p.B.Ret();
        var vm = ProgVm(WordSize.Bits64, host);
        var run = Task.Run(() => vm.Run(p.Build()));
        Assert.True(host.Parked.Wait(TimeSpan.FromSeconds(30)));
        vm.KillProg(1);
        var r = await run.WaitAsync(TimeSpan.FromSeconds(30));
        host.Release.SetResult();
        Assert.Equal("", r.Status);
        Assert.Null(host.Completion);
        Assert.Empty(host.Marks);
    }

    // park waits on one task for every Prog, as a host that hands out Task.CompletedTask or a
    // cached result does; mark records who ran on.
    private sealed class SharedTaskHost
    {
        public readonly List<int> Marks = new();
        public readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly CountdownEvent Parked = new(2);

        public DisNativeModule Module() => new DisNativeModule("Host")
            .Export("nap", (vm, frame) => { })
            .Export("mark", (vm, frame) =>
            {
                lock (Marks) Marks.Add(vm.CurrentProgId);
            })
            .Export("park", (vm, frame) =>
            {
                vm.BlockCurrentOn(Release.Task, () => { });
                Parked.Signal();
            });
    }

    [Theory]
    [InlineData(WordSize.Bits32, false)]
    [InlineData(WordSize.Bits64, false)]
    [InlineData(WordSize.Bits64, true)]
    public async Task H15_TwoProgsParkedOnOneTaskBothRunOn(WordSize ws, bool async)
    {
        var host = new SharedTaskHost();
        var p = new Program(ws);
        p.Spawn(9);                             // 0, 1
        p.Call(Park);                           // 2-4
        p.Call(Mark);                           // 5-7
        p.B.Ret();                              // 8
        Assert.Equal(9, p.B.InstructionCount);
        p.Call(Park);                           // the child: 9-11
        p.Call(Mark);                           // 12-14
        p.B.Ret();
        var vm = new DisVm(ws) { EndWithLastProg = true };
        vm.RegisterNativeModule(host.Module());
        var run = Start(vm, p.Build(), async);
        Assert.True(host.Parked.Wait(TimeSpan.FromSeconds(30)));
        host.Release.SetResult();
        var r = await run.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal("", r.Status);
        Assert.Equal(new[] { 0, 1 }, host.Marks.Order());
    }

    [Fact]
    public void H14_AKillOfNoProgOrOutsideARunDoesNothing()
    {
        var host = new ProgHost();
        var vm = ProgVm(WordSize.Bits64, host);
        vm.KillProg(0);
        vm.KillProgGroup(0);
        var p = new Program(WordSize.Bits64);
        p.Call(Mark);
        p.B.Ret();
        var r = vm.Run(p.Build());
        Assert.Equal("", r.Status);
        Assert.Single(host.Marks);
    }

    [Fact]
    public void H14_AKilledFirstProgEndsTheRunWithoutEndWithLastProg()
    {
        var host = new ProgHost();
        var vm = new DisVm(WordSize.Bits64);
        vm.RegisterNativeModule(host.Module());
        var p = new Program(WordSize.Bits64);
        p.Call(Park);
        p.B.Ret();
        var run = Task.Run(() => vm.Run(p.Build()));
        Assert.True(host.Parked.Wait(TimeSpan.FromSeconds(30)));
        vm.KillProg(0);
        var r = run.WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
        Assert.Equal("killed", r.Status);
    }

    [Fact]
    public void H11_3_AProgsEndTellsItsModuleAndTheExceptionItRaised()
    {
        var recorder = new Recorder();
        var p = new Program(WordSize.Bits64);
        p.Spawn(3);                             // 0, 1
        p.B.Ret();                              // 2
        p.Raise();                              // the child raises fail:x
        p.B.Ret();
        var vm = new DisVm(WordSize.Bits64) { EndWithLastProg = true, FirstProgHost = recorder };
        vm.RegisterNativeModule(new ProgHost().Module());
        var m = p.Build();
        vm.Run(m);
        Assert.Equal(new[] { (m.Name, ""), (m.Name, "fail:x") }, recorder.Ends.Order());
    }

    // ---------- numbers at the start of a string, as Inferno's emu reads them ----------

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void StringConversionsReadTheNumberAtTheStartAsEachEmuDoes(WordSize ws)
    {
        var output = new StringWriter();
        var vm = new DisVm(ws);
        vm.RegisterNativeModule(HostSys(output));
        var r = vm.Run(DisModule.Load(SysPath($"cvttest{Bits(ws)}.dis"), ws), 1_000_000, ["cvttest"]);
        Assert.True(r.ExitCode == 0, r.ExitMessage);
        Assert.Equal(File.ReadAllText(SysPath($"cvttest{Bits(ws)}.expected")), output.ToString());
    }

    // ---------- H8: an FD finalizer ----------

    [Theory]
    [InlineData(WordSize.Bits32, false)]
    [InlineData(WordSize.Bits64, false)]
    [InlineData(WordSize.Bits64, true)]
    public async Task H8_AnFdDroppedWhileTheRunWaitsIsToldToTheHost(WordSize ws, bool async)
    {
        // mark makes an FD nothing keeps; park waits on a task only the finalizer completes.
        var told = new List<int>();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var vm = new DisVm(ws)
        {
            FdUnreachable = fd =>
            {
                told.Add(fd.Fd);
                release.TrySetResult();
            },
        };
        vm.RegisterNativeModule(new DisNativeModule("Host")
            .Export("nap", (v, f) => { })
            .Export("mark", (v, f) => v.Heap.NewFd(7, true, true).Host = "mine")
            .Export("park", (v, f) => v.BlockCurrentOn(release.Task, () => { })));
        var p = new Program(ws);
        p.Call(Mark);
        p.Call(Park);
        p.B.Ret();
        var r = await Start(vm, p.Build(), async).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal("", r.Status);
        Assert.Equal([7], told);
    }

    [Fact]
    public void H8_WithoutAFinalizerNoCollectionWaitsOnTheDelay()
    {
        var host = new Host();
        var vm = Vm(WordSize.Bits64, host);
        int before = vm.Heap.CollectionCount;
        var p = new Program(WordSize.Bits64);
        p.Call(Park);
        p.B.Ret();
        var run = Task.Run(() => vm.Run(p.Build()));
        Assert.True(host.Parked.Wait(TimeSpan.FromSeconds(30)));
        Thread.Sleep(50);
        host.Release.SetResult();
        run.WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
        Assert.Equal(before, vm.Heap.CollectionCount);
    }

    // ---------- H16: a parked native call's frame ----------

    [Theory]
    [InlineData(WordSize.Bits32, false)]
    [InlineData(WordSize.Bits64, false)]
    [InlineData(WordSize.Bits32, true)]
    [InlineData(WordSize.Bits64, true)]
    public async Task H16_AnFdOnlyAParkedCallHoldsStaysOpenUntilTheCallReturns(WordSize ws, bool async)
    {
        // read parks until the run has collected while waiting on it; fildes's FD is held only in
        // read's frame, so a frame without Sys->read's pointer map loses it to that collection.
        var told = new List<int>();
        var collected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool openWhenRead = false;
        DisVm? vm = null;
        vm = new DisVm(ws)
        {
            FdUnreachable = fd => told.Add(fd.Fd),
        };
        vm.RegisterNativeModule(new DisNativeModule("Sys")
            .Export("fildes", SysNative.Signatures["fildes"], (v, f) => v.SetReturnHandle(f, v.Heap.NewFd(v.ReadArgWord(f, 0), true, false).Handle))
            .Export("read", SysNative.Signatures["read"], (v, f) =>
            {
                int collections = v.Heap.CollectionCount;
                Task parked = Task.Run(async () =>
                {
                    while (vm!.Heap.CollectionCount == collections)
                        await Task.Delay(1);
                });
                v.BlockCurrentOn(parked, () =>
                {
                    openWhenRead = v.ReadArgRef(f, 0) is DisFd { Handle: >= 0 } && told.Count == 0;
                    v.SetReturnWord(f, 0);
                });
            }));
        var module = DisModule.Load(SysPath($"parkedfd{Bits(ws)}.dis"), ws);
        var r = await (async ? vm.RunAsync(module, 10_000_000, ["parkedfd"]) : Task.Run(() => vm.Run(module, 10_000_000, ["parkedfd"]))).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(r.ExitCode == 0, r.ExitMessage);
        Assert.True(openWhenRead);
    }

    // ---------- exceptions across modules, as sh catches std's raise ----------

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public async Task AnExceptionRaisedInALoadedModuleIsCaughtByItsCaller(WordSize ws)
    {
        var source = new Source { Reply = _ => Task.FromResult(File.ReadAllBytes(SysPath($"raiselib{Bits(ws)}.dis"))) };
        var output = new StringWriter();
        var vm = SourceVm(ws, source, output);
        var r = await Task.Run(() => vm.Run(DisModule.Load(SysPath($"raisetest{Bits(ws)}.dis"), ws), 10_000_000, ["raisetest"])).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(r.ExitCode == 0, r.ExitMessage);
        Assert.Equal(File.ReadAllText(SysPath("raisetest.expected")), output.ToString());
    }
}
