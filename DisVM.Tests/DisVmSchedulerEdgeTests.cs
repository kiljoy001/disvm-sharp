using System.Collections;
using System.Reflection;
using DisVM;

namespace DisVM.Tests;

public sealed class DisVmSchedulerEdgeTests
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

    private sealed class Builder
    {
        public readonly TestModuleBuilder B;
        public readonly int W, Group, Entry, Child;
        public Builder(WordSize ws)
        {
            B = new TestModuleBuilder(ws);
            W = B.Word;
            B.AddType(2 * W, 0xc0);
            Entry = B.AddFrameType(8);
            Child = B.AddFrameType(3);
            B.AddDefS("Host", 0);
            Group = B.AddLinkage("nap", "park");
        }
        public int L(int i) => B.LocalOffset(i);
        public void Call(int fn, int arg = 0)
        {
            B.Iload(0, Group, L(0));
            B.Mframe(L(0), fn, L(1));
            if (fn == Nap) B.MovwImmToIndirect(arg, L(1), 8 * W);
            B.Mcall(L(1), fn, L(0));
        }
        public int SpawnChild()
        {
            B.Frame(Child, L(2));
            B.Spawn(L(2), 0); // patched? no, need target known later; build child after parent and record spawn index not easy
            return 0;
        }
        public DisModule Build() => DisModule.Load(B.Build(0, Entry, 2 * W), W == 8 ? WordSize.Bits64 : WordSize.Bits32);
    }

    // Parent spawns: one child parks on host IO; optionally a second child sleeps for 100ms.
    private static DisModule BuildParkThenNapSleeper(WordSize ws, int mainNap, bool secondSleeper, bool mainReturns = true)
    {
        var b = new TestModuleBuilder(ws);
        int w = b.Word;
        b.AddType(2 * w, 0xc0);
        int entry = b.AddFrameType(8);
        int child = b.AddFrameType(3);
        b.AddDefS("Host", 0);
        int group = b.AddLinkage("nap", "park");
        int E(int i) => b.LocalOffset(i);
        int C(int i) => b.LocalOffset(i); // same slot indices, child frame locals
        void Call(int fn, int arg)
        {
            b.Iload(0, group, E(0));
            b.Mframe(E(0), fn, E(1));
            if (fn == Nap) b.MovwImmToIndirect(arg, E(1), 8 * w);
            b.Mcall(E(1), fn, E(0));
        }
        // Parent code: spawn children at known targets then nap then ret.
        // First compute parent length: two spawn blocks (Frame+Spawn=2 each), Call(nap) =4, Ret=1.
        int parentLen = (secondSleeper ? 4 : 2) + 4 + 1;
        int childParkPc = parentLen;
        if (secondSleeper)
        {
            b.Frame(child, E(2)); b.Spawn(E(2), childParkPc + 4);
            // Child sleep target after park child: Iload,Mframe,arg copy? For spawned child frame
            // native call copies local0? Use local0 initialized before Spawn? Set child local2? Simpler
            // every child is same frame with local0 argument set in parent frame? Use child code reads
            // arg from frame local via MovwFpToIndirect; easier use a child that calls nap with immediate.
        }
        // Rebuild deterministically instead of guessing with dynamic child code blocks.
        b = new TestModuleBuilder(ws);
        b.AddType(2 * w, 0xc0);
        entry = b.AddFrameType(8);
        child = b.AddFrameType(3);
        b.AddDefS("Host", 0);
        group = b.AddLinkage("nap", "park");
        void CallN(int fn, int arg)
        {
            b.Iload(0, group, E(0));
            b.Mframe(E(0), fn, E(1));
            if (fn == Nap) b.MovwImmToIndirect(arg, E(1), 8 * w);
            b.Mcall(E(1), fn, E(0));
        }
        // Reserve parent instruction count by building parent body first with placeholder targets.
        var parent = new TestModuleBuilder(ws); // cannot easily append later; do two-pass manually
        // Simpler: put child code first? Entry pc can be nonzero! Build child blocks at 0.. then parent after; entryPc can point to parent start.
        // childParkPc = 0: call park; ret
        CallN(Park, 0); // Iload 0, Mframe 1, Mcall 2 => 3 instructions
        b.Ret();
        int next = b.InstructionCount;
        if (next != 4) throw new Exception("unexpected");
        int childSleepPc = -1;
        if (secondSleeper)
        {
            childSleepPc = b.InstructionCount;
            CallN(Nap, 100);
            b.Ret();
        }
        int parentPc = b.InstructionCount;
        // Parent: spawn child at childParkPc
        b.Frame(child, E(2));
        b.Spawn(E(2), 0);
        if (secondSleeper)
        {
            b.Frame(child, E(2));
            b.Spawn(E(2), childSleepPc);
        }
        CallN(Nap, mainNap);
        b.Ret();
        if (!mainReturns)
        {
            // not used
        }
        var bytes = b.Build(parentPc, entry, 2 * w);
        return DisModule.Load(bytes, ws);
    }

    [Theory]
    [InlineData(WordSize.Bits32, true)]
    [InlineData(WordSize.Bits64, true)]
    [InlineData(WordSize.Bits64, false)]
    public async Task Pending_io_completion_sync_and_async(WordSize ws, bool async)
    {
        var host = new Host();
        var b = new TestModuleBuilder(ws);
        int w = b.Word;
        b.AddType(2 * w, 0xc0);
        int entry = b.AddFrameType(4);
        b.AddDefS("Host", 0);
        int group = b.AddLinkage("nap", "park");
        int E(int i) => b.LocalOffset(i);
        b.Iload(0, group, E(0));
        b.Mframe(E(0), Park, E(1));
        b.Mcall(E(1), Park, E(0));
        b.Ret();
        var m = DisModule.Load(b.Build(0, entry, 2 * w), ws);
        var vm = new DisVm(ws);
        vm.RegisterNativeModule(host.Module());
        Task<DisExecutionResult> run = async ? vm.RunAsync(m) : Task.Run(() => vm.Run(m));
        Assert.True(host.Parked.Wait(TimeSpan.FromSeconds(10)));
        host.Release.SetResult();
        var r = await run.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(0, r.ExitCode);
        Assert.True(host.Completed);
    }

    [Theory]
    [InlineData(WordSize.Bits32, true)]
    [InlineData(WordSize.Bits64, true)]
    [InlineData(WordSize.Bits64, false)]
    public async Task Pending_io_and_sleepers_advance_to_earliest_deadline(WordSize ws, bool async)
    {
        var host = new Host();
        var module = BuildParkThenNapSleeper(ws, 5, secondSleeper: true);
        var vm = new DisVm(ws);
        vm.RegisterNativeModule(host.Module());
        Task<DisExecutionResult> run = async ? vm.RunAsync(module) : Task.Run(() => vm.Run(module));
        var r = await run.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(0, r.ExitCode);
        Assert.Equal(5, vm.CurrentTimeMs);
        Assert.False(host.Completed);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Blocking_io_and_sleep_outside_process_errors(WordSize ws)
    {
        var vm = new DisVm(ws);
        var bex = Assert.Throws<DisRuntimeException>(() =>
            vm.BlockCurrentOn(new TaskCompletionSource().Task, () => { }));
        Assert.Equal("blocking IO outside a process", bex.Message);
        var sex = Assert.Throws<DisRuntimeException>(() => vm.SleepCurrent(5));
        Assert.Equal("sleep outside a process", sex.Message);
    }

    [Fact]
    public void Wake_of_done_process_is_ignored()
    {
        var b = new TestModuleBuilder(WordSize.Bits64);
        int w = b.Word;
        int f = b.AddFrameType(2);
        b.Ret();
        var m = DisModule.Load(b.Build(0, f), WordSize.Bits64);
        var vm = new DisVm(WordSize.Bits64);
        var r = vm.Run(m);
        var p = new DisProcess(42, m, r.ModuleData, r.EntryFrame, 0) { State = ProcessState.Done };
        var ready = (System.Collections.ICollection)typeof(DisVm)
            .GetField("_ready", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(vm)!;
        int before = ready.Count;
        var mi = typeof(DisVm).GetMethod("Wake", BindingFlags.Instance | BindingFlags.NonPublic)!;
        mi.Invoke(vm, [p]);
        Assert.Equal(ProcessState.Done, p.State);
        Assert.Equal(before, ready.Count);
    }

    [Theory]
    [InlineData(WordSize.Bits32, true)]
    [InlineData(WordSize.Bits64, true)]
    [InlineData(WordSize.Bits64, false)]
    public async Task Subsequent_run_clears_sleepers_and_pending_io(WordSize ws, bool async)
    {
        var host = new Host();
        var module = BuildParkThenNapSleeper(ws, 5, secondSleeper: true);
        var vm = new DisVm(ws);
        vm.RegisterNativeModule(host.Module());
        Task<DisExecutionResult> run = async ? vm.RunAsync(module) : Task.Run(() => vm.Run(module));
        var r = await run.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(0, r.ExitCode);
        var sleeping = (ICollection)typeof(DisVm).GetField("_sleeping", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(vm)!;
        var pending = (ICollection)typeof(DisVm).GetField("_pendingIo", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(vm)!;
        Assert.NotEqual(0, sleeping.Count);
        Assert.NotEqual(0, pending.Count);

        var plain = new TestModuleBuilder(ws);
        int f = plain.AddFrameType(2);
        plain.Ret();
        var pm = DisModule.Load(plain.Build(0, f), ws);
        var r2 = async ? await vm.RunAsync(pm) : vm.Run(pm);
        Assert.Equal(0, r2.ExitCode);
        Assert.Single(r2.Frames);
        Assert.Empty((ICollection)typeof(DisVm).GetField("_sleeping", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(vm)!);
        Assert.Empty((ICollection)typeof(DisVm).GetField("_pendingIo", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(vm)!);
        Assert.Single((ICollection)typeof(DisVm).GetField("_processes", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(vm)!);
    }
}
