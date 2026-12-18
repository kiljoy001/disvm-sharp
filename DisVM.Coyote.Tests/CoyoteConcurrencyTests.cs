using DisVM;
using Microsoft.Coyote;
using Microsoft.Coyote.Specifications;
using Microsoft.Coyote.SystematicTesting;
using DisVM.Tests;

namespace DisVM.Coyote.Tests;

public sealed class CoyoteConcurrencyTests
{
    private static void RunCoyote(Func<Task> test, uint iterations = 100)
    {
        var configuration = Configuration.Create()
            .WithTestingIterations(iterations)
            .WithPrioritizationStrategy()
            .WithNoBugTraceRepro()
            .WithTraceAnalysisEnabled(false)
            .WithStrictExplorationEnabled(true);
        using var engine = TestingEngine.Create(configuration, test);
        engine.Run();
        engine.ThrowIfBugFound();
        var report = engine.TestReport;
        Assert.Equal(0, report.NumOfFoundBugs);
        var verdict = report.GetVerdict();
        Assert.DoesNotContain(IncompleteExplorationReason.UncontrolledInvocations, verdict.Reasons);
        Assert.Equal(ExplorationStatus.Complete, verdict.Status);
        Assert.True(report.MinControlledOperations > 0, "Coyote must control at least one operation");
    }

    private sealed class SingleHost
    {
        public readonly TaskCompletionSource Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Parked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Completed;
        public int Marks;

        public DisNativeModule Module() => new DisNativeModule("Host")
            .Export("park", (vm, frame) =>
            {
                vm.BlockCurrentOn(Gate.Task, () => Completed++);
                Parked.TrySetResult();
            })
            .Export("mark", (vm, frame) => Marks++);
    }

    private sealed class ChannelHost
    {
        public readonly TaskCompletionSource GateA = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource GateB = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource ParkedA = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource ParkedB = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int CompletedA;
        public int CompletedB;
        public int Received;
        public string CallbackOrder = "";

        public DisNativeModule Module() => new DisNativeModule("Host")
            .Export("parkA", (vm, frame) =>
            {
                vm.BlockCurrentOn(GateA.Task, () =>
                {
                    CompletedA++;
                    CallbackOrder += "A";
                });
                ParkedA.TrySetResult();
            })
            .Export("parkB", (vm, frame) =>
            {
                vm.BlockCurrentOn(GateB.Task, () =>
                {
                    CompletedB++;
                    CallbackOrder += "B";
                });
                ParkedB.TrySetResult();
            })
            .Export("record", (vm, frame) => Received = vm.ReadArgWord(frame, 0));
    }

    private static DisModule BuildSingleParkModule(WordSize wordSize)
    {
        var b = new TestModuleBuilder(wordSize);
        int w = b.Word;
        b.AddType(2 * w, 0xc0);
        b.AddDefS("Host", 0);
        int entry = b.AddFrameType(4);
        int group = b.AddLinkage("park", "mark");
        int E(int i) => b.LocalOffset(i);
        void Call(int fn)
        {
            b.Iload(0, group, E(0));
            b.Mframe(E(0), fn, E(1));
            b.Mcall(E(1), fn, E(0));
        }

        Call(0);
        Call(1);
        b.Ret();
        return DisModule.Load(b.Build(0, entry, dataSize: 2 * w), wordSize);
    }

    private static DisModule BuildChannelHostModule(WordSize wordSize)
    {
        var b = new TestModuleBuilder(wordSize);
        int w = b.Word;
        b.AddType(2 * w, 0xc0);
        b.AddDefS("Host", 0);
        int entry = b.AddFrameType(6);
        int child = b.AddFrameType(6);
        int group = b.AddLinkage("parkA", "parkB", "record");
        int E(int i) => b.LocalOffset(i);
        int C(int i) => b.LocalOffset(i);
        void Call(int fn, int? argLocal = null)
        {
            b.Iload(0, group, C(0));
            b.Mframe(C(0), fn, C(1));
            if (argLocal is int arg)
                b.MovwFpToIndirect(arg, C(1), 8 * w);
            b.Mcall(C(1), fn, C(0));
        }

        int senderPc = b.InstructionCount;
        Call(0);
        b.MovwImm(7, C(3));
        b.Send(C(3), C(2));
        b.Ret();

        int receiverPc = b.InstructionCount;
        Call(1);
        b.Recv(C(2), C(3));
        Call(2, C(3));
        b.Ret();

        int parentPc = b.InstructionCount;
        b.NewcwMp(0, w);
        b.Frame(child, E(4));
        b.MovwMpToFrameIndirect(w, E(4), C(2));
        b.Spawn(E(4), senderPc);
        b.Frame(child, E(4));
        b.MovwMpToFrameIndirect(w, E(4), C(2));
        b.Spawn(E(4), receiverPc);
        b.Ret();

        return DisModule.Load(b.Build(parentPc, entry, dataSize: 2 * w), wordSize);
    }

    private sealed class OutcomeRace
    {
        public bool Killed;
        public bool Completed;
        public bool StatusFirst;
        public bool StatusSecond;
        public bool CallbackAB;
        public bool CallbackBA;
    }

    private static async Task GateCompletionRacesKill(OutcomeRace outcomes)
    {
        foreach (var ws in new[] { WordSize.Bits32, WordSize.Bits64 })
        {
            var host = new SingleHost();
            var vm = new DisVm(ws);
            vm.RegisterNativeModule(host.Module());
            var run = vm.RunAsync(BuildSingleParkModule(ws), 100_000);
            await host.Parked.Task;
            var complete = Task.Run(async () =>
            {
                await Task.Yield();
                host.Gate.TrySetResult();
            });
            var kill = Task.Run(async () =>
            {
                await Task.Yield();
                vm.Kill("stop");
            });
            await Task.WhenAll(run, complete, kill);
            var r = await run;
            if (r.Killed)
            {
                outcomes.Killed = true;
                Specification.Assert(r.Status == "stop" && r.ExitCode == 1 && host.Marks == 0,
                    "killed run must report stop and not execute mark");
                Specification.Assert(host.Completed is 0 or 1, "host completion count out of range");
            }
            else
            {
                outcomes.Completed = true;
                Specification.Assert(r.Status == "" && r.ExitCode == 0 && host.Completed == 1 && host.Marks == 1,
                    "completed run must finish both park and mark exactly once");
            }
        }
    }

    private static async Task ChannelHandoffAcrossConcurrentHostCompletions(OutcomeRace outcomes)
    {
        foreach (var ws in new[] { WordSize.Bits32, WordSize.Bits64 })
        {
            var host = new ChannelHost();
            var vm = new DisVm(ws) { EndWithLastProg = true, Quantum = 1 };
            vm.RegisterNativeModule(host.Module());
            var run = vm.RunAsync(BuildChannelHostModule(ws), 200_000);
            await Task.WhenAll(host.ParkedA.Task, host.ParkedB.Task);
            var releaseA = Task.Run(async () =>
            {
                await Task.Yield();
                host.GateA.TrySetResult();
            });
            var releaseB = Task.Run(async () =>
            {
                await Task.Yield();
                host.GateB.TrySetResult();
            });
            await Task.WhenAll(run, releaseA, releaseB);
            var r = await run;
            Specification.Assert(!r.Killed && r.ExitCode == 0 && r.Status == "",
                "channel run must finish normally");
            Specification.Assert(host.CompletedA == 1 && host.CompletedB == 1,
                "both parked host operations must complete exactly once");
            Specification.Assert(host.Received == 7, "channel receiver must get the sender's value");
            if (host.CallbackOrder == "AB") outcomes.CallbackAB = true;
            if (host.CallbackOrder == "BA") outcomes.CallbackBA = true;
        }
    }

    private static async Task KillCancelsMultiplePendingHostOperations(OutcomeRace outcomes)
    {
        foreach (var ws in new[] { WordSize.Bits32, WordSize.Bits64 })
        {
            var host = new ChannelHost();
            var vm = new DisVm(ws) { EndWithLastProg = true, Quantum = 1 };
            vm.RegisterNativeModule(host.Module());
            var run = vm.RunAsync(BuildChannelHostModule(ws), 200_000);
            await Task.WhenAll(host.ParkedA.Task, host.ParkedB.Task);
            var kill = Task.Run(async () =>
            {
                await Task.Yield();
                vm.Kill("cancel");
            });
            await Task.WhenAll(run, kill);
            var r = await run;
            outcomes.Killed = true;
            Specification.Assert(r.Killed && r.Status == "cancel" && r.ExitCode == 1,
                "kill must stop a run with multiple pending host operations");
            Specification.Assert(host.CompletedA == 0 && host.CompletedB == 0 && host.Received == 0,
                "no pending host callback may run before the kill");
            host.GateA.TrySetResult();
            host.GateB.TrySetResult();
            await Task.Yield();
            Specification.Assert(host.CompletedA == 0 && host.CompletedB == 0 && host.Received == 0,
                "late completions after kill must not run callbacks");
        }
    }

    private static async Task ConcurrentKillsFirstWinsAndCancelPendingIo(OutcomeRace outcomes)
    {
        foreach (var ws in new[] { WordSize.Bits32, WordSize.Bits64 })
        {
            var host = new SingleHost();
            var vm = new DisVm(ws);
            vm.RegisterNativeModule(host.Module());
            var run = vm.RunAsync(BuildSingleParkModule(ws), 100_000);
            await host.Parked.Task;
            var killA = Task.Run(async () =>
            {
                await Task.Yield();
                vm.Kill("first");
            });
            var killB = Task.Run(async () =>
            {
                await Task.Yield();
                vm.Kill("second");
            });
            await Task.WhenAll(run, killA, killB);
            var r = await run;
            Specification.Assert(r.Killed && r.ExitCode == 1,
                "one of the concurrent kills must stop the run");
            Specification.Assert(r.Status is "first" or "second",
                "the winning kill must supply the status");
            if (r.Status == "first") outcomes.StatusFirst = true;
            if (r.Status == "second") outcomes.StatusSecond = true;
            Specification.Assert(host.Completed == 0 && host.Marks == 0,
                "a killed run must not run the parked completion or mark");
            host.Gate.TrySetResult();
            await Task.Yield();
            Specification.Assert(host.Completed == 0 && host.Marks == 0,
                "a completion arriving after the kill must not run its callback");
        }
    }

    private static async Task SyncRunHostCompletionRacesKill(OutcomeRace outcomes)
    {
        foreach (var ws in new[] { WordSize.Bits32, WordSize.Bits64 })
        {
            var host = new SingleHost();
            var vm = new DisVm(ws);
            vm.RegisterNativeModule(host.Module());
            var module = BuildSingleParkModule(ws);
            var run = Task.Run(() => vm.Run(module, 100_000));
            await host.Parked.Task;
            var complete = Task.Run(async () =>
            {
                await Task.Yield();
                host.Gate.TrySetResult();
            });
            var kill = Task.Run(async () =>
            {
                await Task.Yield();
                vm.Kill("stop");
            });
            await Task.WhenAll(run, complete, kill);
            var r = await run;
            if (r.Killed)
            {
                outcomes.Killed = true;
                Specification.Assert(r.Status == "stop" && r.ExitCode == 1 && host.Marks == 0,
                    "sync killed run must report stop and not execute mark");
                Specification.Assert(host.Completed is 0 or 1, "sync host completion count out of range");
            }
            else
            {
                outcomes.Completed = true;
                Specification.Assert(r.Status == "" && r.ExitCode == 0 && host.Completed == 1 && host.Marks == 1,
                    "sync completed run must finish both park and mark exactly once");
            }
        }
    }

    [Fact]
    public void Gate_completion_races_kill_under_coyote()
    {
        var outcomes = new OutcomeRace();
        RunCoyote(() => GateCompletionRacesKill(outcomes));
        Assert.True(outcomes.Killed, "Coyote did not explore the kill-first schedule");
        Assert.True(outcomes.Completed, "Coyote did not explore the completion-first schedule");
    }

    [Fact]
    public void Channel_handoff_across_concurrent_host_completions_under_coyote()
    {
        var outcomes = new OutcomeRace();
        RunCoyote(() => ChannelHandoffAcrossConcurrentHostCompletions(outcomes));
        Assert.True(outcomes.CallbackAB, "Coyote did not explore A-then-B host completion");
        Assert.True(outcomes.CallbackBA, "Coyote did not explore B-then-A host completion");
    }

    [Fact]
    public void Kill_cancels_multiple_pending_host_operations_under_coyote()
    {
        var outcomes = new OutcomeRace();
        RunCoyote(() => KillCancelsMultiplePendingHostOperations(outcomes));
        Assert.True(outcomes.Killed, "Coyote did not run the multi-pending kill test");
    }

    [Fact]
    public void Concurrent_kills_first_wins_under_coyote()
    {
        var outcomes = new OutcomeRace();
        RunCoyote(() => ConcurrentKillsFirstWinsAndCancelPendingIo(outcomes));
        Assert.True(outcomes.StatusFirst, "Coyote did not explore first kill winning");
        Assert.True(outcomes.StatusSecond, "Coyote did not explore second kill winning");
    }

    [Fact]
    public void Sync_run_host_completion_races_kill_under_coyote()
    {
        var outcomes = new OutcomeRace();
        RunCoyote(() => SyncRunHostCompletionRacesKill(outcomes));
        Assert.True(outcomes.Killed, "Coyote did not explore the sync kill-first schedule");
        Assert.True(outcomes.Completed, "Coyote did not explore the sync completion-first schedule");
    }
}
