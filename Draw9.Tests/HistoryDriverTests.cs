using DisVM;
using Draw9.NineP;
using NinePSharp.Client;

namespace Draw9.Tests;

/// <summary>
/// Runs histdrive.dis: loads the real catalog and calls
/// History->generate under the C# DisVM.  Regression test for
/// "CONSP stale pointer in History at pc 334" seen in the browser.
/// </summary>
public sealed class HistoryDriverTests
{
    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "dungeon_crawler")))
                return directory.FullName;
            directory = directory.Parent;
        }
        throw new InvalidOperationException("repository root not found");
    }

    [Fact]
    public async Task HistoryGenerateRunsUnderDisVm()
    {
        string root = RepositoryRoot();
        string dis = Path.Combine(root, "dungeon_crawler", "build", "root", "dis");
        string data = Path.Combine(root, "dungeon_crawler", "data");
        if (!File.Exists(Path.Combine(dis, "histdrive.dis")))
            Assert.Fail("histdrive.dis missing: build the game (make dis in "
                + "dungeon_crawler) and compile t/histdrive.b into "
                + "build/root/dis (see t/histdrive.b header).");

        var writer = new StringWriter();
        var vm = new DisVm(WordSize.Bits64, writer);
        vm.RegisterNativeModule(SysNative.Create(writer, "/", new MemoryStream()));

        var files = new List<NinePNode>();
        uint qid = 0x9000;
        foreach (string path in Directory.EnumerateFiles(data, "*.tab")
                     .Order(StringComparer.Ordinal))
        {
            string table = Path.GetFileName(path);
            files.Add(new NinePMemoryFile(table, qid++,
                await File.ReadAllBytesAsync(path)));
        }
        var (dataClientStream, dataServerStream) = DuplexPipeStream.CreatePair();
        var dataServer = new NinePFileServer(dataServerStream,
            new NinePDirectory("data", 0x8FFF, files.ToArray()));
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var dataTask = dataServer.RunAsync(cancellation.Token);
        var dataClient = new NinePClient(dataClientStream);
        await vm.Mount9PAsync("/data", dataClient);

        foreach (string path in Directory.EnumerateFiles(
                     Path.Combine(dis, "lib", "vault"), "*.dis"))
        {
            string name = Path.GetFileNameWithoutExtension(path);
            vm.RegisterModule($"/dis/lib/vault/{name}.dis",
                DisModule.Load(await File.ReadAllBytesAsync(path),
                    WordSize.Bits64, name + ".dis"));
        }

        var driver = DisModule.Load(
            await File.ReadAllBytesAsync(Path.Combine(dis, "histdrive.dis")),
            WordSize.Bits64, "histdrive.dis");
        DisExecutionResult result;
        try
        {
            result = await vm.RunAsync(driver, 40_000_000, ["histdrive", "0", "400"]);
        }
        catch (Exception ex)
        {
            string o = writer.ToString();
            string t = o.Length > 1500 ? o[^1500..] : o;
            throw new InvalidOperationException(
                ex.Message + "\ndriver output tail:\n" + t, ex);
        }
        string output = writer.ToString();
        string tail = output.Length > 2000 ? output[^2000..] : output;
        Assert.True(result.ExitCode == 0 && output.Contains("histdrive: done"),
            "driver output tail:\n" + tail);

        await cancellation.CancelAsync();
        await Task.WhenAny(dataTask, Task.Delay(1000));
    }
}
