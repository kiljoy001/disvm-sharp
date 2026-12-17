using DisVM;

namespace DisVM.Tests;

public sealed class DisVmSchedulerMoreCoverageTests
{
    private sealed class Host
    {
        public bool Completed;
        public readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly ManualResetEventSlim Parked = new();
        public DisNativeModule Module() => new DisNativeModule("Host")
            .Export("nap", (vm, frame) => vm.SleepCurrent(vm.ReadArgWord(frame, 0)))
            .Export("park", (vm, frame) =>
            {
                vm.BlockCurrentOn(Release.Task, () => Completed = true);
                Parked.Set();
            });
    }
    private const int Nap = 0, Park = 1;

    private static DisModule BuildClockAdvancedWait(WordSize ws)
    {
        var b = new TestModuleBuilder(ws);
        int w = b.Word;
        b.AddType(w, 0x80);
        b.AddDefS("Host", 0);
        int entry = b.AddFrameType(8);
        int child = b.AddFrameType(3);
        int group = b.AddLinkage("nap", "park");
        int E(int i) => b.LocalOffset(i);
        void Call(int fn, int arg)
        {
            b.Iload(0, group, E(0));
            b.Mframe(E(0), fn, E(1));
            if (fn == Nap) b.MovwImmToIndirect(arg, E(1), 8 * w);
            b.Mcall(E(1), fn, E(0));
        }
        Call(Park, 0); b.Ret();          // child 1 at pc 0 (4 instructions)
        int child1Pc = 0;
        int child2Pc = b.InstructionCount; // pc 4
        Call(Nap, 100); b.Ret();         // child 2: sleeps 100ms
        int parentPc = b.InstructionCount; // pc 9
        Call(Nap, 5);                    // clock advances to 5
        b.Frame(child, E(2)); b.Spawn(E(2), child1Pc);
        b.Frame(child, E(2)); b.Spawn(E(2), child2Pc);
        Call(Nap, 5);                    // main sleeps until clock 10
        b.Ret();
        return DisModule.Load(b.Build(parentPc, entry, w), ws);
    }

    [Theory]
    [InlineData(WordSize.Bits32, true)]
    [InlineData(WordSize.Bits64, true)]
    [InlineData(WordSize.Bits64, false)]
    public async Task Wait_due_uses_clock_and_min_deadline(WordSize ws, bool async)
    {
        var host = new Host();
        var module = BuildClockAdvancedWait(ws);
        var vm = new DisVm(ws);
        vm.RegisterNativeModule(host.Module());
        var r = async ? await vm.RunAsync(module).WaitAsync(TimeSpan.FromSeconds(10))
                      : await Task.Run(() => vm.Run(module)).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(0, r.ExitCode);
        Assert.Equal(10, vm.CurrentTimeMs);
    }

    private static DisModule BuildKillRace(WordSize ws, out int mainNap)
    {
        var b = new TestModuleBuilder(ws);
        int w = b.Word;
        b.AddType(w, 0x80);
        b.AddDefS("Host", 0);
        int entry = b.AddFrameType(8);
        int child = b.AddFrameType(3);
        int group = b.AddLinkage("nap", "park");
        int E(int i) => b.LocalOffset(i);
        void Call(int fn, int arg)
        {
            b.Iload(0, group, E(0));
            b.Mframe(E(0), fn, E(1));
            if (fn == Nap) b.MovwImmToIndirect(arg, E(1), 8 * w);
            b.Mcall(E(1), fn, E(0));
        }
        Call(Park, 0); b.Ret(); // child1 pc0
        int child1 = 0;
        int child2 = b.InstructionCount;
        Call(Nap, 1000); b.Ret();
        int parent = b.InstructionCount;
        b.Frame(child, E(2)); b.Spawn(E(2), child1);
        b.Frame(child, E(2)); b.Spawn(E(2), child2);
        mainNap = 1000;
        Call(Nap, mainNap);
        b.Ret();
        return DisModule.Load(b.Build(parent, entry, w), ws);
    }

    [Theory]
    [InlineData(WordSize.Bits32, true)]
    [InlineData(WordSize.Bits64, true)]
    [InlineData(WordSize.Bits64, false)]
    public async Task Kill_wins_over_delay_and_does_not_advance_clock(WordSize ws, bool async)
    {
        var host = new Host();
        var module = BuildKillRace(ws, out _);
        var vm = new DisVm(ws);
        vm.RegisterNativeModule(host.Module());
        Task<DisExecutionResult> run = async ? vm.RunAsync(module) : Task.Run(() => vm.Run(module));
        Assert.True(host.Parked.Wait(TimeSpan.FromSeconds(10)));
        vm.Kill("stop");
        var r = await run.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(r.Killed);
        Assert.Equal("stop", r.Status);
        Assert.Equal(0, vm.CurrentTimeMs);
    }

    [Theory]
    [InlineData(WordSize.Bits32, true)]
    [InlineData(WordSize.Bits64, true)]
    [InlineData(WordSize.Bits64, false)]
    public async Task Async_and_sync_deadlock_message_exact(WordSize ws, bool async)
    {
        var b = new TestModuleBuilder(ws);
        int w = b.Word;
        int entry = b.AddFrameType(4);
        int child = b.AddFrameType(3);
        int E(int i) => b.LocalOffset(i);
        b.Frame(child, E(0));
        b.Spawn(E(0), 3);
        b.Ret();
        b.Newcw(0, b.LocalOffset(0));
        b.Recv(b.LocalOffset(0), b.LocalOffset(1));
        b.Ret();
        var m = DisModule.Load(b.Build(0, entry, 0), ws);
        var vm = new DisVm(ws) { EndWithLastProg = true };
        string expected = "all processes are blocked (deadlock); no runnable process or sleeper";
        if (async)
        {
            var ex = await Assert.ThrowsAsync<DisRuntimeException>(() => vm.RunAsync(m));
            Assert.Equal(expected, ex.Message);
        }
        else
        {
            var ex = Assert.Throws<DisRuntimeException>(() => vm.Run(m));
            Assert.Equal(expected, ex.Message);
        }
    }

    [Theory]
    [InlineData(WordSize.Bits32, true)]
    [InlineData(WordSize.Bits64, true)]
    [InlineData(WordSize.Bits64, false)]
    public async Task Faults_from_two_spawned_progs_carry_pids_one_and_two(WordSize ws, bool async)
    {
        var b = new TestModuleBuilder(ws);
        int entry = b.AddFrameType(4);
        int child = b.AddFrameType(2);
        int E(int i) => b.LocalOffset(i);
        b.Frame(child, E(0)); b.Spawn(E(0), 5);
        b.Frame(child, E(0)); b.Spawn(E(0), 5);
        b.Ret();
        b.Emit((Opcode)250, 0x3b);
        b.Ret();
        var m = DisModule.Load(b.Build(0, entry, 0), ws);
        var vm = new DisVm(ws) { EndWithLastProg = true };
        var r = async ? await vm.RunAsync(m, 100000) : vm.Run(m, 100000);
        Assert.Equal(0, r.ExitCode);
        Assert.Equal(new[] { 1, 2 }, vm.Faults.Select(f => f.ProgId).ToArray());
    }

    [Theory]
    [InlineData(WordSize.Bits32, true)]
    [InlineData(WordSize.Bits64, true)]
    [InlineData(WordSize.Bits64, false)]
    public async Task Quantum_boundary_controls_interleaving(WordSize ws, bool async)
    {
        var b = new TestModuleBuilder(ws);
        int w = b.Word;
        b.AddType(w);
        int entry = b.AddFrameType(8);
        int child = b.AddFrameType(4);
        int E(int i) => b.LocalOffset(i);
        int C(int i) => b.LocalOffset(i);
        b.Newcw(1, E(0));
        b.Frame(child, E(1));
        b.MovwFpToIndirect(E(0), E(1), C(0));
        b.Spawn(E(1), 9);
        b.MovwImm(1, E(2));
        b.MovwImm(2, E(2));
        b.MovwImmToMp(7, 0);
        b.Recv(E(0), E(3));
        b.Ret();
        b.MovwMpToFp(0, C(2));
        b.Send(C(2), C(0));
        b.Ret();
        var m = DisModule.Load(b.Build(0, entry, w), ws);
        var vm = new DisVm(ws) { Quantum = 6 };
        var r = async ? await vm.RunAsync(m, 100000) : vm.Run(m, 100000);
        Assert.Equal(0, r.ExitCode);
        Assert.Equal(0, vm.Layout.ReadWord(r.EntryFrame.Data, E(3)));
    }

    [Theory]
    [InlineData(WordSize.Bits32, true)]
    [InlineData(WordSize.Bits32, false)]
    [InlineData(WordSize.Bits64, true)]
    [InlineData(WordSize.Bits64, false)]
    public async Task Exception_handler_survives_quantum_one(WordSize ws, bool async)
    {
        var output = new StringWriter();
        var vm = new DisVm(ws, output) { Quantum = 1 };
        vm.RegisterNativeModule(SysNative.Create(output, Path.GetTempPath()));
        string fixture = ws == WordSize.Bits32 ? "exctest32.dis" : "exctest64.dis";
        var module = DisModule.Load(Path.Combine(AppContext.BaseDirectory, "fixtures", "sys", fixture), ws);
        var r = async ? await vm.RunAsync(module, 100000, ["exctest"]) : vm.Run(module, 100000, ["exctest"]);
        Assert.Equal(0, r.ExitCode);
        Assert.Equal("caught\nafter\n", output.ToString());
    }
}
