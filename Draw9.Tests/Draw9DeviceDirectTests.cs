using System.Text;
using Draw9;
using Draw9.NineP;

namespace Draw9.Tests;

public sealed class Draw9DeviceDirectTests
{
    private sealed class CountingTarget : Draw9Target
    {
        public int VisibleCalls;
        public override int Visible()
        {
            VisibleCalls++;
            return 0;
        }
    }

    private static Draw9Device DeviceWithSession(out uint id, out NinePNode draw)
    {
        var device = new Draw9Device(40, 30);
        draw = device.Root.Walk("draw")!;
        var newDraw = draw.Walk("new")!;
        var openFid = new NinePFid(10, newDraw);
        newDraw.OpenAsync(openFid, 0, CancellationToken.None).GetAwaiter().GetResult();
        id = (uint)openFid.State!;
        return device;
    }

    private static void RemoveSession(Draw9Device device, uint id)
    {
        var sessions = (Dictionary<uint, Draw9Session>)typeof(Draw9Device)
            .GetField("_sessions",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(device)!;
        sessions.Remove(id);
    }

    [Fact]
    public void Constructor_validates_dimensions_and_exposes_nodes()
    {
        var width = Assert.Throws<ArgumentOutOfRangeException>(() => new Draw9Device(0, 10));
        Assert.Equal("width", width.ParamName);
        var height = Assert.Throws<ArgumentOutOfRangeException>(() => new Draw9Device(10, 0));
        Assert.Equal("height", height.ParamName);
        Assert.Throws<ArgumentOutOfRangeException>(() => new Draw9Device(-1, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Draw9Device(10, -1));

        var device = new Draw9Device();
        Assert.Equal(640, device.Width);
        Assert.Equal(480, device.Height);
        Assert.Equal("dev", device.Root.Name);
        Assert.True(device.Root.IsDirectory);
        Assert.Equal("mouse", device.Mouse.Node.Name);
        Assert.Equal("kbd", device.Kbd.Node.Name);
        Assert.Equal(0x40ul + (ulong)"mouse".GetHashCode(), device.Mouse.Node.QidPath);
        Assert.Equal(0x40ul + (ulong)"kbd".GetHashCode(), device.Kbd.Node.QidPath);
        var names = device.Root.Children.Select(n => n.Name).ToArray();
        Assert.Contains("draw", names);
        Assert.Contains("mouse", names);
        Assert.Contains("kbd", names);
    }

    [Fact]
    public void Session_creation_event_and_directory_order_and_qids()
    {
        var device = new Draw9Device(12, 7);
        var opened = new List<Draw9Session>();
        device.SessionOpened += s => opened.Add(s);
        var draw = device.Root.Walk("draw")!;

        var first = device.NewSession();
        Assert.Equal(1, opened.Count);
        Assert.Equal("draw0", first.Name);
        Assert.False(first.IsScreen);
        Assert.Equal("0", draw.Walk("0")!.Name);
        Assert.Equal(0x100ul, draw.Walk("0")!.QidPath);
        Assert.NotNull(draw.Walk("new"));
        Assert.Null(draw.Walk("nope"));
        Assert.Null(draw.Walk("99"));

        var second = device.NewSession();
        Assert.Equal("draw1", second.Name);
        Assert.Equal(2, opened.Count);
        Assert.Equal(0x101ul, draw.Walk("1")!.QidPath);
        var drawChildren = draw.Children.ToArray();
        Assert.Equal(new[] { "new", "0", "1" }, drawChildren.Select(c => c.Name).ToArray());
        Assert.Equal((ulong)3, drawChildren[0].QidPath);
        Assert.Equal(0x100ul, drawChildren[1].QidPath);
        Assert.Equal(0x101ul, drawChildren[2].QidPath);

        var zero = draw.Walk("0")!;
        Assert.Equal(new[] { "data", "ctl", "refresh", "scene" },
            zero.Children.Select(c => c.Name).ToArray());
        Assert.Equal(0x100ul, zero.QidPath);
        var children = zero.Children.ToArray();
        Assert.Equal((ulong)((0x200 + 0) * 16 + 1), children[0].QidPath);
        Assert.Equal((ulong)((0x200 + 0) * 16 + 2), children[1].QidPath);
        Assert.Equal((ulong)((0x200 + 0) * 16 + 3), children[2].QidPath);
        Assert.Equal((ulong)((0x200 + 0) * 16 + 4), children[3].QidPath);
        var children1 = draw.Walk("1")!.Children.ToArray();
        Assert.Equal((ulong)((0x200 + 1) * 16 + 1), children1[0].QidPath);
        Assert.Equal((ulong)((0x200 + 1) * 16 + 2), children1[1].QidPath);
        Assert.Equal((ulong)((0x200 + 1) * 16 + 3), children1[2].QidPath);
        Assert.Equal((ulong)((0x200 + 1) * 16 + 4), children1[3].QidPath);
    }

    [Fact]
    public async Task New_draw_sets_state_and_returns_geometry_at_offsets()
    {
        var device = new Draw9Device(40, 30);
        var draw = device.Root.Walk("draw")!;
        var node = draw.Walk("new")!;
        Assert.Equal("new", node.Name);
        Assert.Equal((ulong)3, node.QidPath);
        Assert.Equal(0x1B6u, node.Mode);
        var fid = new NinePFid(1, node);
        await node.OpenAsync(fid, 0, CancellationToken.None);
        Assert.Equal(0u, fid.State);
        Assert.Single(device.Sessions);

        var all = Encoding.UTF8.GetString((await node.ReadAsync(fid, 0, 128, CancellationToken.None)).Span);
        Assert.Equal("0 0 0 0 0 0 40 30\n", all);
        var part = Encoding.UTF8.GetString((await node.ReadAsync(fid, 2, 3, CancellationToken.None)).Span);
        Assert.Equal("0 0", part);
        var tail = Encoding.UTF8.GetString((await node.ReadAsync(fid, (ulong)all.Length, 5, CancellationToken.None)).Span);
        Assert.Equal("", tail);
        var past = Encoding.UTF8.GetString((await node.ReadAsync(fid, (ulong)all.Length + 1, 5, CancellationToken.None)).Span);
        Assert.Equal("", past);
        var rest = Encoding.UTF8.GetString((await node.ReadAsync(fid, 2, 100, CancellationToken.None)).Span);
        Assert.Equal(all[2..], rest);

        var stateLess = new NinePFid(2, node);
        var zeroGeometry = Encoding.UTF8.GetString((await node.ReadAsync(stateLess, 0, 128, CancellationToken.None)).Span);
        Assert.Equal("0 0 0 0 0 0 40 30\n", zeroGeometry);
    }

    [Fact]
    public async Task Control_refresh_and_scene_nodes()
    {
        var target = new CountingTarget();
        var device = new Draw9Device(20, 10, () => target);
        var draw = device.Root.Walk("draw")!;
        var newDraw = draw.Walk("new")!;
        var openFid = new NinePFid(1, newDraw);
        await newDraw.OpenAsync(openFid, 0, CancellationToken.None);
        uint id = (uint)openFid.State!;
        var sessionDir = draw.Walk(id.ToString())!;
        var session = device.Sessions[id];

        var ctl = sessionDir.Walk("ctl")!;
        var ctlFid = new NinePFid(2, ctl);
        Assert.Equal("ctl", ctl.Name);
        Assert.Equal((ulong)((0x200 + id) * 16 + 2), ctl.QidPath);
        Assert.Equal("0 0 0 0 0 0 20 10\n",
            Encoding.UTF8.GetString((await ctl.ReadAsync(ctlFid, 0, 128, CancellationToken.None)).Span));
        Assert.Equal("0 0 0 0 0 0",
            Encoding.UTF8.GetString((await ctl.ReadAsync(ctlFid, 0, 11, CancellationToken.None)).Span));
        Assert.Equal("", Encoding.UTF8.GetString((await ctl.ReadAsync(ctlFid, 20, 5, CancellationToken.None)).Span));
        Assert.Equal("", Encoding.UTF8.GetString((await ctl.ReadAsync(ctlFid, 99, 5, CancellationToken.None)).Span));
        Assert.Equal(3u, await ctl.WriteAsync(ctlFid, 0, new byte[] { 1, 2, 3 }, CancellationToken.None));

        int frames = 0;
        device.FrameReady += _ => frames++;
        var refresh = sessionDir.Walk("refresh")!;
        var refreshFid = new NinePFid(3, refresh);
        Assert.Equal("refresh", refresh.Name);
        Assert.Equal((ulong)((0x200 + id) * 16 + 3), refresh.QidPath);
        Assert.Equal(4u, await refresh.WriteAsync(refreshFid, 0, new byte[] { 1, 2, 3, 4 }, CancellationToken.None));
        Assert.Equal(1, target.VisibleCalls);
        Assert.Equal(1, frames);

        var scene = sessionDir.Walk("scene")!;
        var sceneFid = new NinePFid(4, scene);
        Assert.Equal("scene", scene.Name);
        Assert.Equal((ulong)((0x200 + id) * 16 + 4), scene.QidPath);
        Draw9Scene? changed = null;
        device.SceneChanged += s => changed = s;
        const string text = "kind cave\nroom 2\ncamera 1000 2000 3000 4000 -500\n";
        Assert.Equal((uint)Encoding.UTF8.GetByteCount(text),
            await scene.WriteAsync(sceneFid, 0, Encoding.UTF8.GetBytes(text), CancellationToken.None));
        Assert.Equal(2, device.Scene.Room);
        Assert.Equal("cave", device.Scene.Kind);
        Assert.NotNull(changed);
        Assert.Equal(2, changed!.Room);
        Assert.Equal(6u, await scene.WriteAsync(sceneFid, 0, Encoding.UTF8.GetBytes("room 2"), CancellationToken.None));
        string expected = device.Scene.ToText();
        Assert.Equal(expected,
            Encoding.UTF8.GetString((await scene.ReadAsync(sceneFid, 0, 512, CancellationToken.None)).Span));
        Assert.Equal("kind", Encoding.UTF8.GetString((await scene.ReadAsync(sceneFid, 0, 4, CancellationToken.None)).Span));
        Assert.Equal("", Encoding.UTF8.GetString((await scene.ReadAsync(sceneFid, (ulong)expected.Length, 4, CancellationToken.None)).Span));
        Assert.Equal("", Encoding.UTF8.GetString((await scene.ReadAsync(sceneFid, (ulong)expected.Length + 3, 4, CancellationToken.None)).Span));
        Assert.Equal(expected[1..],
            Encoding.UTF8.GetString((await scene.ReadAsync(sceneFid, 1, 512, CancellationToken.None)).Span));

        RemoveSession(device, id);
        Assert.Equal(5u, await refresh.WriteAsync(refreshFid, 0, new byte[] { 1, 2, 3, 4, 5 }, CancellationToken.None));
        Assert.Equal(1, target.VisibleCalls);
        Assert.Equal(1, frames);
    }

    [Fact]
    public async Task Data_node_buffers_errors_and_reports_last_batch()
    {
        var device = new Draw9Device(16, 16);
        var draw = device.Root.Walk("draw")!;
        var newDraw = draw.Walk("new")!;
        var openFid = new NinePFid(1, newDraw);
        await newDraw.OpenAsync(openFid, 0, CancellationToken.None);
        uint id = (uint)openFid.State!;
        var sessionDir = draw.Walk(id.ToString())!;
        var data = sessionDir.Walk("data")!;
        Assert.Equal("data", data.Name);
        Assert.Equal((ulong)((0x200 + id) * 16 + 1), data.QidPath);
        var fid = new NinePFid(2, data);
        int frames = 0;
        device.FrameReady += _ => frames++;

        var batch = new Draw9Buffer();
        Draw9Codec.EncodeAlloc(batch, 1, 0, 0, Draw9Constants.RGBA32, 1,
            new Draw9Rect(0, 0, 2, 2), new Draw9Rect(0, 0, 2, 2), 0x112233FFu);
        Draw9Codec.EncodeDraw(batch, 0, 1, 0, new Draw9Rect(0, 0, 2, 2),
            new Draw9Point(0, 0), new Draw9Point(0, 0));
        var bytes = batch.ToArray();
        Assert.Equal((uint)bytes.Length, await data.WriteAsync(fid, 0, bytes, CancellationToken.None));
        Assert.Equal(1, frames);
        Assert.Equal(bytes, device.LastBatch);
        Assert.Equal(1, device.DataWrites);
        Assert.Equal((long)bytes.Length, device.DataBytes);

        // Split inside a command: the first write stores the tail, the second completes it.
        var device2 = new Draw9Device(16, 16);
        var draw2 = device2.Root.Walk("draw")!;
        var newDraw2 = draw2.Walk("new")!;
        var openFid2 = new NinePFid(1, newDraw2);
        await newDraw2.OpenAsync(openFid2, 0, CancellationToken.None);
        uint id2 = (uint)openFid2.State!;
        var data2 = draw2.Walk(id2.ToString())!.Walk("data")!;
        var fid2 = new NinePFid(2, data2);
        int frames2 = 0;
        device2.FrameReady += _ => frames2++;
        int split = bytes.Length - 9;
        Assert.Equal((uint)split, await data2.WriteAsync(fid2, 0, bytes[..split], CancellationToken.None));
        Assert.Equal(0, frames2);
        Assert.Equal((uint)(bytes.Length - split), await data2.WriteAsync(fid2, (ulong)split, bytes[split..], CancellationToken.None));
        Assert.Equal(1, frames2);
        var first = bytes[..split];
        Assert.Equal(first, device2.LastBatch);

        // A protocol error is reported with its byte and offset and clears pending state.
        var beforeErrors = device.ExecuteFailures;
        var bad = new byte[] { 0xFF };
        Assert.Equal((uint)bad.Length, await data.WriteAsync(fid, 0, bad, CancellationToken.None));
        Assert.Equal(beforeErrors + 1, device.ExecuteFailures);
        Assert.Contains("unknown command", device.LastDataError);
        Assert.Contains("at '255' offset 0", device.LastDataError);
        Assert.Equal((uint)bytes.Length, await data.WriteAsync(fid, 0, bytes, CancellationToken.None));
        Assert.Equal(2, frames);
        Assert.Equal(bytes, device.LastBatch);

        // A truncated batch is retained until the next write completes it.
        var truncated = new byte[] { (byte)Draw9Command.Draw, 1, 2, 3 };
        var truncFid = new NinePFid(5, data);
        Assert.Equal((uint)truncated.Length, await data.WriteAsync(truncFid, 0, truncated, CancellationToken.None));
        Assert.Contains("truncated", device.LastDataError);
        Assert.Contains("at '", device.LastDataError);
        Assert.Equal(2, frames);

        RemoveSession(device, id);
        Assert.Equal(0u, await data.WriteAsync(fid, 0, bytes, CancellationToken.None));
    }

    [Fact]
    public async Task Mouse_and_keyboard_lines_chunk_and_preserve_state()
    {
        var device = new Draw9Device(8, 8);
        var mouse = device.Mouse.Node;
        var fid = new NinePFid(3, mouse);
        using var readCts = new CancellationTokenSource(500);
        device.Mouse.Post("down 12 34");
        Assert.Equal("do", Encoding.UTF8.GetString((await mouse.ReadAsync(fid, 0, 2, readCts.Token)).Span));
        Assert.NotNull(fid.State);
        Assert.Equal("wn 12 34\n", Encoding.UTF8.GetString((await mouse.ReadAsync(fid, 0, 64, readCts.Token)).Span));
        Assert.Null(fid.State);
        device.Mouse.Post("up 1 2\n");
        Assert.Equal("up 1 2\n", Encoding.UTF8.GetString((await mouse.ReadAsync(fid, 0, 100, readCts.Token)).Span));
        Assert.Null(fid.State);
        device.Kbd.Post("x");
        var kbdFid = new NinePFid(4, device.Kbd.Node);
        Assert.Equal("x\n", Encoding.UTF8.GetString((await device.Kbd.Node.ReadAsync(kbdFid, 0, 8, readCts.Token)).Span));

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await device.Mouse.Node.ReadAsync(fid, 0, 8, cts.Token));
    }

    [Fact]
    public async Task Mouse_read_waits_for_a_line_posted_later()
    {
        var device = new Draw9Device(8, 8);
        var mouse = device.Mouse.Node;
        var fid = new NinePFid(3, mouse);
        using var cts = new CancellationTokenSource(500);
        var read = mouse.ReadAsync(fid, 0, 64, cts.Token);
        await Task.Delay(20);
        Assert.False(read.IsCompleted);
        device.Mouse.Post("down 1 2");
        Assert.Equal("down 1 2\n", Encoding.UTF8.GetString((await read).Span));
    }
}
