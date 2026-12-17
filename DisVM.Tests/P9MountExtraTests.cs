using DisVM;
using NinePSharp.Client;

namespace DisVM.Tests;

public sealed class P9MountExtraTests
{
    private sealed class Harness : IAsyncDisposable
    {
        public LoopbackStreamPair Streams { get; }
        public TestNinePServer Server { get; }
        public NinePClient Client { get; }
        public CancellationTokenSource Cts { get; } = new();
        public Task ServerTask { get; }

        public Harness()
        {
            Streams = LoopbackStream.CreatePairWithServer();
            Server = new TestNinePServer(Streams.Server);
            ServerTask = Task.Run(() => Server.RunAsync(Cts.Token));
            Client = new NinePClient(Streams.Client);
        }

        public async Task<P9Mount> ConnectAsync(string prefix = "/dom/")
            => await P9Mount.ConnectAsync(prefix, Client);

        public async ValueTask DisposeAsync()
        {
            Cts.Cancel();
            try { await ServerTask.WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
            Client.Dispose();
            Cts.Dispose();
        }
    }

    private sealed class LoopbackStreamPair : IDisposable
    {
        public Stream Client { get; }
        public Stream Server { get; }
        public LoopbackStreamPair(Stream client, Stream server) { Client = client; Server = server; }
        public void Dispose() { Client.Dispose(); Server.Dispose(); }
    }

    private static class LoopbackStream
    {
        public static LoopbackStreamPair CreatePairWithServer()
        {
            var pair = DisVM.Tests.LoopbackStream.CreatePair();
            return new LoopbackStreamPair(pair.Item1, pair.Item2);
        }
    }

    [Fact]
    public async Task Connect_versions_attaches_and_trims_prefix()
    {
        await using var h = new Harness();
        var mount = await h.ConnectAsync("///");
        Assert.Equal("/", mount.Prefix);
        Assert.Equal("9P2000", h.Server.VersionRequest);
        Assert.Equal("root", h.Server.AttachUname);
        Assert.Equal("/", h.Server.AttachAname);
        Assert.Equal(h.Server.AttachFid, mount.RootFid);
        Assert.Equal(1, h.Server.ActiveFidCount);
        Assert.Equal("/", mount.Prefix);
    }

    [Fact]
    public async Task Sync_and_async_from_trim_prefix_and_under_checks_boundaries()
    {
        await using var h = new Harness();
        var old = await h.ConnectAsync("/dom/");
        Assert.Equal("/dom", old.Prefix);
        var copy = P9Mount.From("/dom/", h.Client, old.RootFid);
        Assert.Equal("/dom", copy.Prefix);
        Assert.Equal(old.RootFid, copy.RootFid);
        Assert.Same(h.Client, copy.Client);
        var root = P9Mount.From("///", h.Client, 7);
        Assert.Equal("/", root.Prefix);
        Assert.True(root.Under("/"));

        Assert.True(copy.Under("/dom"));
        Assert.True(copy.Under("/dom/data/text"));
        Assert.False(copy.Under("/domx"));
        Assert.False(copy.Under("/do"));
        Assert.Equal(1, h.Server.ActiveFidCount);
    }

    [Fact]
    public async Task Open_maps_modes_and_reports_missing_paths_with_cleanup()
    {
        await using var h = new Harness();
        var mount = await h.ConnectAsync("/dom/");
        foreach (var (mode, expected) in new[] { (0, 0), (1, 1), (2, 2), (3, 0), (4, 0), (7, 0) })
        {
            var file = await mount.OpenAsync("/dom/data/text", mode);
            var stat = file.Stat();
            Assert.Equal("text", stat.Name);
            file.Close();
            Assert.Equal((byte)expected, h.Server.OpenModes[^1]);
            Assert.Equal(1, h.Server.ActiveFidCount);
        }
        var root = mount.Open("/dom", 0);
        Assert.Equal(2, h.Server.ActiveFidCount);
        Assert.Equal(0, h.Server.OpenModes[^1]);
        root.Close();
        Assert.Equal(1, h.Server.ActiveFidCount);

        var before = h.Server.ActiveFidCount;
        var ex = await Assert.ThrowsAsync<DisRuntimeException>(() => mount.OpenAsync("/dom/data/missing", 0));
        Assert.Equal("9P: path not found: /dom/data/missing", ex.Message);
        Assert.Equal(before, h.Server.ActiveFidCount);
    }

    [Fact]
    public async Task Stat_success_failure_and_sync_wrapper()
    {
        await using var h = new Harness();
        var mount = await h.ConnectAsync("/dom/");
        var stat = await mount.StatAsync("/dom/data/text");
        Assert.Equal("text", stat.Name);
        Assert.Equal(1, h.Server.ActiveFidCount);
        Assert.Equal("text", mount.Stat("/dom/data/text").Name);
        Assert.Equal(1, h.Server.ActiveFidCount);
        var before = h.Server.ActiveFidCount;
        var ex = await Assert.ThrowsAsync<DisRuntimeException>(() => mount.StatAsync("/dom/nope"));
        Assert.Equal("9P: path not found: /dom/nope", ex.Message);
        Assert.Equal(before, h.Server.ActiveFidCount);
    }

    [Fact]
    public async Task Create_modes_errors_and_cleanup()
    {
        await using var h = new Harness();
        var mount = await h.ConnectAsync("/dom/");
        var rootErr = await Assert.ThrowsAsync<DisRuntimeException>(() => mount.CreateAsync("/dom", 0, 0));
        Assert.Equal("9P: cannot create at mount root", rootErr.Message);

        var file = await mount.CreateAsync("/dom/data/newfile", 1, 0x1a4);
        Assert.Equal("newfile", h.Server.CreatedName);
        Assert.Equal(0x1a4u, h.Server.CreatedPerm);
        Assert.Equal((byte)1, h.Server.CreatedMode);
        Assert.Equal(h.Server.CreatedName, file.Stat().Name);
        file.Close();
        Assert.Equal(1, h.Server.ActiveFidCount);

        var sync = mount.Create("/dom/data/syncfile", 2, 0x180);
        Assert.Equal((byte)2, h.Server.CreatedMode);
        Assert.Equal("syncfile", sync.Stat().Name);
        sync.Close();

        var before = h.Server.ActiveFidCount;
        var ex = await Assert.ThrowsAsync<DisRuntimeException>(() => mount.CreateAsync("/dom/missing/newfile", 0, 0));
        Assert.Equal("9P: parent not found: /dom/missing/newfile", ex.Message);
        Assert.Equal(before, h.Server.ActiveFidCount);
    }

    [Fact]
    public async Task File_read_write_offsets_and_readdir_batches()
    {
        await using var h = new Harness();
        var mount = await h.ConnectAsync("/dom/");
        var file = await mount.OpenAsync("/dom/data/text", 2);
        Assert.Equal(3, await file.WriteAsync(System.Text.Encoding.UTF8.GetBytes("abc")));
        Assert.Equal(3UL, file.Offset);
        file.Offset = 1;
        Assert.Equal("bc", System.Text.Encoding.UTF8.GetString(await file.ReadAsync(2)));
        Assert.Equal(3UL, file.Offset);
        file.Offset = 0;
        Assert.Equal("abc", System.Text.Encoding.UTF8.GetString(await file.ReadAsync(3)));
        file.Close();

        var dir = await mount.OpenAsync("/dom/many", 0);
        var names = new List<string>();
        for (int i = 0; i < 10; i++)
        {
            var entries = await dir.ReaddirAsync();
            if (entries.Count == 0) break;
            names.AddRange(entries.Select(e => e.Name));
        }
        Assert.Equal(190, names.Count);
        Assert.Equal(190, names.Distinct().Count());
        Assert.Contains("entry000", names);
        Assert.Contains("entry189", names);
        Assert.Empty(await dir.ReaddirAsync());
        dir.Close();
        Assert.Equal(1, h.Server.ActiveFidCount);

        var dirData = await mount.OpenAsync("/dom/data", 0);
        var direct = await dirData.ReaddirAsync();
        Assert.Equal(new[] { "text", "event" }, direct.Select(e => e.Name).ToArray());
        Assert.Empty(await dirData.ReaddirAsync());
        dirData.Close();
    }
}

public sealed class P9MountLongEntryTests
{
    [Fact]
    public async Task Readdir_parses_entry_sizes_above_255()
    {
        await using var h = new Harness2();
        var mount = await h.ConnectAsync("/dom/");
        string longName = new string('x', 240);
        var made = await mount.CreateAsync("/dom/data/" + longName, 0, 0);
        made.Close();
        var dir = await mount.OpenAsync("/dom/data", 0);
        var entries = await dir.ReaddirAsync();
        Assert.Contains(entries, e => e.Name == longName);
        dir.Close();

    }

    private sealed class Harness2 : IAsyncDisposable
    {
        public LoopbackStreamPair Streams { get; }
        public TestNinePServer Server { get; }
        public NinePSharp.Client.NinePClient Client { get; }
        public CancellationTokenSource Cts { get; } = new();
        public Task ServerTask { get; }
        public Harness2()
        {
            var pair = DisVM.Tests.LoopbackStream.CreatePair();
            Streams = new LoopbackStreamPair(pair.Item1, pair.Item2);
            Server = new TestNinePServer(Streams.Server);
            ServerTask = Task.Run(() => Server.RunAsync(Cts.Token));
            Client = new NinePSharp.Client.NinePClient(Streams.Client);
        }
        public async Task<P9Mount> ConnectAsync(string prefix)
            => await P9Mount.ConnectAsync(prefix, Client);
        public async ValueTask DisposeAsync()
        {
            Cts.Cancel();
            try { await ServerTask.WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
            Client.Dispose();
            Cts.Dispose();
        }
    }
    private sealed class LoopbackStreamPair(Stream client, Stream server) : IDisposable
    {
        public Stream Client { get; } = client;
        public Stream Server { get; } = server;
        public void Dispose() { Client.Dispose(); Server.Dispose(); }
    }
}
