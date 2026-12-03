using DisVM;
using NinePSharp.Client;

namespace DisVM.Tests;

public class NinePMountTests
{
    private static string FixtureRoot => Path.Combine(AppContext.BaseDirectory, "fixtures");


    [Fact]
    public async Task Async_mount_and_RunAsync_await_event_on_one_thread()
    {
        var (clientStream, serverStream) = LoopbackStream.CreatePair();
        var server = new TestNinePServer(serverStream);
        using var cts = new CancellationTokenSource();
        var serverTask = Task.Run(() => server.RunAsync(cts.Token));
        using var client = new NinePClient(clientStream);

        var vm = new DisVm(WordSize.Bits32);
        await vm.Mount9PAsync("/dom", client);
        vm.RegisterNativeModule(SysNative.Create(TextWriter.Null, Path.GetTempPath(), Stream.Null));
        var module = DisModule.Load(Path.Combine(FixtureRoot, "ninep", "domtest32.dis"), WordSize.Bits32);

        var run = vm.RunAsync(module, 100_000);
        await server.EventReadPending.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("one", server.Text);
        server.Click(); // manually complete the event read from the event loop
        var result = await run.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(new[] { "one", "two" }, server.Writes);
        cts.Cancel();
        try { await serverTask.WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
    }

    [Fact]
    public async Task Mounted_9p_text_and_blocking_event_drive_32bit_applet()
    {
        var (clientStream, serverStream) = LoopbackStream.CreatePair();
        var server = new TestNinePServer(serverStream);
        using var cts = new CancellationTokenSource();
        var serverTask = Task.Run(() => server.RunAsync(cts.Token));

        using var client = new NinePClient(clientStream);
        var vm = new DisVm(WordSize.Bits32);
        vm.Mount9P("/dom", client);
        vm.RegisterNativeModule(SysNative.Create(TextWriter.Null, Path.GetTempPath()));

        var module = DisModule.Load(Path.Combine(FixtureRoot, "ninep", "domtest32.dis"), WordSize.Bits32);

        var signal = Task.Run(async () =>
        {
            await server.EventReadPending.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("one", server.Text);
            server.Click();
        });

        var result = await Task.Run(() => vm.Run(module, 100_000));
        await signal.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(new[] { "one", "two" }, server.Writes);
        Assert.Equal("two", server.Text);

        cts.Cancel();
        try { await serverTask.WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
    }
}
