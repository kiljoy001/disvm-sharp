using DisVM;
using NinePSharp.Client;

namespace DisVM.Tests;

public sealed class SysNativeP9Tests
{
    [Theory]
    [InlineData(WordSize.Bits32, "p9sysfull32.dis")]
    [InlineData(WordSize.Bits64, "p9sysfull64.dis")]
    public async Task Mounted_p9_paths_cover_open_create_read_write_seek_stat_dirread_and_errors(WordSize ws, string fixture)
    {
        var (clientStream, serverStream) = LoopbackStream.CreatePair();
        var server = new TestNinePServer(serverStream) { MaxRead = 4 };
        using var cts = new CancellationTokenSource();
        var serverTask = Task.Run(() => server.RunAsync(cts.Token));
        using var client = new NinePClient(clientStream);
        string sandbox = Directory.CreateTempSubdirectory("disvm-p9sys-").FullName;
        Directory.CreateDirectory(Path.Combine(sandbox, "dom", "data"));
        File.WriteAllText(Path.Combine(sandbox, "dom", "newfile"), "keep");
        var output = new StringWriter();
        var vm = new DisVm(ws, output);
        vm.RegisterNativeModule(SysNative.Create(output, sandbox));
        vm.Mount9P("/dom", client);
        var module = DisModule.Load(Path.Combine(AppContext.BaseDirectory, "fixtures", "sys", fixture), ws);
        var result = await Task.Run(() => vm.Run(module, 2_000_000, ["p9sysfull"]));
        Assert.True(result.ExitCode == 0, result.ExitMessage + output.ToString());
        var expected = string.Join("\n", new[]
        {
            "createrootreuse 1",
            "openmissingreuse 1",
            "openmissingerr 1",
            "openwrite 1",
            "openwriteerr 5",
            "write 3",
            "fprint 2",
            "seek 2",
            "pwrite 2",
            "pwrite_neg 2",
            "pread -1",
            "closewrite 0",
            "openread 1",
            "read 2 ZY",
            "closeread 0",
            "pwrite6 0",
            "write6 8",
            "closew2 0",
            "readn 6 abcdef",
            "seekneg -1",
            "seeknegread 4 abcd",
            "closern 0",
            "readn10 8 abcdefgh",
            "closern2 0",
            "openfailread 1",
            "failread -1",
            "failreadn -1",
            "failreadnerr 1",
            "closefr 0",
            "openfailwrite 1",
            "failwrite -1",
            "failfprint -1",
            "failpwrite -1",
            "closefw 0",
            "dirread 2 text event",
            "closedr 0",
            "faildirread 0 1",
            "closefd 0",
            "statpath 0 text 292",
            "statmissing -1",
            "fstat 0 text 292",
            "closesf 0",
            "create 1",
            "createerr 5",
            "cw 3",
            "cfp 2",
            "closenf 0",
            "createroot 1",
            "createrooterr 9P: cannot create at mount root",
            "createparent 1",
            "createparenterr 9P: parent not found: /dom/nope/file",
            "createw 1",
            "creater 1",
            "removemount -1",
            "p9sysfull-ok",
            ""
        });
        Assert.Equal(expected, output.ToString());
        Assert.Equal(1, server.ActiveFidCount);
        Assert.All(server.WriteOffsets, off => Assert.True(off < 100));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(sandbox, "dom", "newfile")));
        var slots = (System.Collections.IEnumerable)typeof(DisHeap)
            .GetField("_slots", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(vm.Heap)!;
        var p9fds = slots.OfType<DisFd>().Where(fd => fd.P9 is not null).ToList();
        Assert.Contains(p9fds, fd => fd.Readable && !fd.Writable);
        Assert.Contains(p9fds, fd => !fd.Readable && fd.Writable);
        Assert.Contains(p9fds, fd => fd.Readable && fd.Writable);
        Assert.DoesNotContain(p9fds, fd => !fd.Readable && !fd.Writable);
        Assert.Equal(2, p9fds.Count(fd => fd.Readable && fd.Writable));
        Assert.Equal(11, p9fds.Count(fd => fd.Readable && !fd.Writable));
        Assert.Equal(3, p9fds.Count(fd => !fd.Readable && fd.Writable));
        Assert.Equal(p9fds.Count, slots.OfType<DisFd>().Count());
        var created = p9fds.OrderByDescending(fd => fd.Handle).Take(2).OrderBy(fd => fd.Handle).ToList();
        Assert.False(created[0].Readable); Assert.True(created[0].Writable);
        Assert.True(created[1].Readable); Assert.False(created[1].Writable);
        Assert.False(File.Exists(Path.Combine(sandbox, "dom", "data", "wonly")));
        Assert.False(File.Exists(Path.Combine(sandbox, "dom", "data", "ronly")));
        cts.Cancel();
        try { await serverTask.WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
        client.Dispose();
        try { Directory.Delete(sandbox, true); } catch { }
    }
}
