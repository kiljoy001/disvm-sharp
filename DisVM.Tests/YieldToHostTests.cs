using DisVM;

namespace DisVM.Tests;

/// <summary>
/// RunAsync hands control back to its host (a browser's one thread) while
/// Progs are still runnable, once it has run them for YieldAfter.
/// </summary>
public sealed class YieldToHostTests
{
    private sealed class Host
    {
        public readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public DisNativeModule Module() => new DisNativeModule("Host")
            .Export("park", (vm, frame) => vm.BlockCurrentOn(Release.Task, () => { }));
    }

    // A loop of n turns, three instructions a turn: many quanta of 2048.
    private static DisModule Loop(WordSize ws, int n)
    {
        var b = new TestModuleBuilder(ws);
        int w = b.Word;
        int mpType = b.AddType(w, 0x00);
        int fType = b.AddFrameType(2, 0x00);
        b.MovwImm(n, b.LocalOffset(0));
        int top = b.InstructionCount;
        b.AddwImm(b.LocalOffset(1), 1, b.LocalOffset(1));
        b.AddwImm(b.LocalOffset(0), -1, b.LocalOffset(0));
        b.BgtwImm(0, b.LocalOffset(0), top);
        b.Ret();
        return DisModule.Load(b.Build(mpType, fType, w), ws);
    }

    // Parks on the host's I/O, then a few instructions, then returns.
    private static DisModule ParkThenReturn(WordSize ws)
    {
        var b = new TestModuleBuilder(ws);
        int w = b.Word;
        b.AddType(2 * w, 0xc0);
        int entry = b.AddFrameType(4);
        b.AddDefS("Host", 0);
        int group = b.AddLinkage("park");
        b.Iload(0, group, b.LocalOffset(0));
        b.Mframe(b.LocalOffset(0), 0, b.LocalOffset(1));
        b.Mcall(b.LocalOffset(1), 0, b.LocalOffset(0));
        b.MovwImm(7, b.LocalOffset(2));
        b.Ret();
        return DisModule.Load(b.Build(0, entry, 2 * w), ws);
    }

    [Fact]
    public void By_default_a_vm_never_hands_back_and_would_after_8ms()
    {
        var vm = new DisVm(WordSize.Bits64);
        Assert.Null(vm.YieldToHost);
        Assert.Equal(TimeSpan.FromMilliseconds(8), vm.YieldAfter);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public async Task A_long_run_hands_back_between_quanta_and_still_finishes(WordSize ws)
    {
        int yields = 0;
        var vm = new DisVm(ws) { YieldAfter = TimeSpan.Zero };
        vm.YieldToHost = async () => { yields++; await Task.Yield(); };
        var r = await vm.RunAsync(Loop(ws, 20_000), instructionBudget: 1_000_000);
        Assert.Equal(0, r.ExitCode);
        // 60 000 instructions at 2048 a quantum: a hand-back after each of about 30
        Assert.InRange(yields, 25, 40);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public async Task A_run_shorter_than_YieldAfter_never_hands_back(WordSize ws)
    {
        int yields = 0;
        var vm = new DisVm(ws) { YieldAfter = TimeSpan.FromHours(1) };
        vm.YieldToHost = () => { yields++; return Task.CompletedTask; };
        var r = await vm.RunAsync(Loop(ws, 20_000), instructionBudget: 1_000_000);
        Assert.Equal(0, r.ExitCode);
        Assert.Equal(0, yields);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public async Task Waiting_on_io_starts_a_new_slice(WordSize ws)
    {
        // The wait is longer than YieldAfter, but waiting is not running: the
        // few instructions after it must not hand back.
        int yields = 0;
        var host = new Host();
        var vm = new DisVm(ws) { YieldAfter = TimeSpan.FromMilliseconds(100) };
        vm.YieldToHost = () => { yields++; return Task.CompletedTask; };
        vm.RegisterNativeModule(host.Module());
        var run = vm.RunAsync(ParkThenReturn(ws));
        await Task.Delay(250);
        host.Release.SetResult();
        var r = await run.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(0, r.ExitCode);
        Assert.Equal(0, yields);
    }
}
