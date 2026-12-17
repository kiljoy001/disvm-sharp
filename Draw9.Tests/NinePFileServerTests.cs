using System.Text;
using Draw9;
using Draw9.NineP;
using NinePSharp.Constants;

namespace Draw9.Tests;

public sealed class NinePFileServerTests
{
    private const byte Tversion = 100, Rversion = 101, Tauth = 102, Tattach = 104,
        Rattach = 105, Rerror = 107, Tflush = 108, Rflush = 109, Twalk = 110,
        Rwalk = 111, Topen = 112, Ropen = 113, Tcreate = 114, Rcreate = 115,
        Tread = 116, Rread = 117, Twrite = 118, Rwrite = 119, Tclunk = 120,
        Rclunk = 121, Tremove = 122, Tstat = 124, Rstat = 125;

    private sealed class RawClient
    {
        public Stream Stream { get; }
        private ushort _tag;
        public RawClient(Stream stream) => Stream = stream;

        public async Task<(byte Type, ushort Tag, byte[] Payload)> RequestAsync(
            byte type, byte[] payload, CancellationToken ct)
        {
            ushort tag = ++_tag;
            var frame = new List<byte>();
            PutU32(frame, (uint)(7 + payload.Length));
            frame.Add(type);
            PutU16(frame, tag);
            frame.AddRange(payload);
            await Stream.WriteAsync(frame.ToArray(), ct);
            await Stream.FlushAsync(ct);
            return await ReadReplyAsync(Stream, ct);
        }

        public async Task SendAsync(byte type, ushort tag, byte[] payload, CancellationToken ct)
        {
            var frame = new List<byte>();
            PutU32(frame, (uint)(7 + payload.Length));
            frame.Add(type);
            PutU16(frame, tag);
            frame.AddRange(payload);
            await Stream.WriteAsync(frame.ToArray(), ct);
            await Stream.FlushAsync(ct);
        }

        public static async Task<(byte Type, ushort Tag, byte[] Payload)> ReadReplyAsync(
            Stream stream, CancellationToken ct)
        {
            var header = new byte[7];
            await stream.ReadExactlyAsync(header, ct);
            uint size = BitConverter.ToUInt32(header, 0);
            var payload = new byte[(int)size - 7];
            await stream.ReadExactlyAsync(payload, ct);
            return (header[4], BitConverter.ToUInt16(header, 5), payload);
        }
    }

    private static void PutU16(List<byte> b, int v)
    {
        b.Add((byte)v);
        b.Add((byte)(v >> 8));
    }

    private static void PutU32(List<byte> b, uint v)
    {
        b.Add((byte)v);
        b.Add((byte)(v >> 8));
        b.Add((byte)(v >> 16));
        b.Add((byte)(v >> 24));
    }

    private static void PutStr(List<byte> b, string s)
    {
        var bytes = Encoding.UTF8.GetBytes(s);
        PutU16(b, bytes.Length);
        b.AddRange(bytes);
    }

    private static uint GetU32(byte[] p, int off = 0) => BitConverter.ToUInt32(p, off);
    private static int GetU16(byte[] p, int off = 0) => BitConverter.ToUInt16(p, off);

    private static string ErrorText((byte Type, ushort Tag, byte[] Payload) reply)
    {
        Assert.Equal(Rerror, reply.Type);
        int n = GetU16(reply.Payload);
        return Encoding.UTF8.GetString(reply.Payload, 2, n);
    }

    private static byte[] VersionPayload(uint msize, string version)
    {
        var b = new List<byte>();
        PutU32(b, msize);
        PutStr(b, version);
        return b.ToArray();
    }

    private static byte[] AttachPayload(uint fid, string uname = "glenda", string aname = "/")
    {
        var b = new List<byte>();
        PutU32(b, fid);
        PutU32(b, uint.MaxValue);
        PutStr(b, uname);
        PutStr(b, aname);
        return b.ToArray();
    }

    private static byte[] WalkPayload(uint fid, uint newFid, params string[] names)
    {
        var b = new List<byte>();
        PutU32(b, fid);
        PutU32(b, newFid);
        PutU16(b, names.Length);
        foreach (string name in names) PutStr(b, name);
        return b.ToArray();
    }

    private static byte[] OpenPayload(uint fid, byte mode)
    {
        var b = new List<byte>();
        PutU32(b, fid);
        b.Add(mode);
        return b.ToArray();
    }

    private static byte[] ReadPayload(uint fid, ulong offset, uint count)
    {
        var b = new List<byte>();
        PutU32(b, fid);
        for (int i = 0; i < 8; i++) b.Add((byte)(offset >> (8 * i)));
        PutU32(b, count);
        return b.ToArray();
    }

    private static byte[] WritePayload(uint fid, ulong offset, byte[] data)
    {
        var b = new List<byte>();
        PutU32(b, fid);
        for (int i = 0; i < 8; i++) b.Add((byte)(offset >> (8 * i)));
        PutU32(b, (uint)data.Length);
        b.AddRange(data);
        return b.ToArray();
    }

    private static byte[] CreatePayload(uint fid, string name, uint perm, byte mode)
    {
        var b = new List<byte>();
        PutU32(b, fid);
        PutStr(b, name);
        PutU32(b, perm);
        b.Add(mode);
        return b.ToArray();
    }

    private static byte[] FidPayload(uint fid)
    {
        var b = new List<byte>();
        PutU32(b, fid);
        return b.ToArray();
    }

    private static async Task<uint> AttachAsync(RawClient client, CancellationToken ct,
        uint fid = 1)
    {
        var v = await client.RequestAsync(Tversion, VersionPayload(8192, "9P2000"), ct);
        Assert.Equal(Rversion, v.Type);
        var a = await client.RequestAsync(Tattach, AttachPayload(fid), ct);
        Assert.Equal(Rattach, a.Type);
        return fid;
    }

    private sealed class ProbeChild : NinePNode
    {
        public ProbeChild(string name, ulong qid, bool dir = false) : base(name, qid, dir) { }
        public override NinePNode? Walk(string name) =>
            name == "new" ? new ProbeChild("new", 11) : base.Walk(name);
    }

    private sealed class CountingClunkNode : NinePNode
    {
        public int Clunks;
        public CountingClunkNode() : base("root", 9, true) { }
        public override void Clunk(NinePFid fid) => Clunks++;
        public override IEnumerable<NinePNode> Children =>
        [
            new ProbeChild("draw", 10, true),
            new ProbeChild("mouse", 4),
        ];
    }

    private sealed class ThrowingReadNode : NinePNode
    {
        public ThrowingReadNode() : base("bad", 10) { }
        public override Task<ReadOnlyMemory<byte>> ReadAsync(NinePFid fid, ulong offset,
            uint count, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("boom");
    }

    private sealed class TrackingStream : Stream
    {
        private readonly Stream _inner;
        public int FlushCalls;
        public TrackingStream(Stream inner) => _inner = inner;
        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => _inner.CanSeek;
        public override bool CanWrite => _inner.CanWrite;
        public override long Length => _inner.Length;
        public override long Position { get => _inner.Position; set => _inner.Position = value; }
        public override void Flush() { FlushCalls++; _inner.Flush(); }
        public override Task FlushAsync(CancellationToken ct) { FlushCalls++; return _inner.FlushAsync(ct); }
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) =>
            _inner.ReadAsync(buffer, ct);
        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
        public override void SetLength(long value) => _inner.SetLength(value);
        public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) =>
            _inner.WriteAsync(buffer, ct);
        protected override void Dispose(bool disposing)
        {
            if (disposing) _inner.Dispose();
            base.Dispose(disposing);
        }
    }

    [Fact]
    public async Task Version_auth_attach_walk_errors_and_observe_callbacks()
    {
        var (clientStream, serverStream) = DuplexPipeStream.CreatePair();
        var requests = new List<byte[]>();
        var replies = new List<byte[]>();
        var server = new NinePFileServer(serverStream, new CountingClunkNode(),
            4096, requests.Add, replies.Add);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var task = server.RunAsync(cts.Token);
        var client = new RawClient(clientStream);

        var auth = await client.RequestAsync(Tauth, [], cts.Token);
        Assert.Equal("authentication not required", ErrorText(auth));

        var early = await client.RequestAsync(Tattach, [], cts.Token);
        Assert.Equal("9P2000 has not been negotiated", ErrorText(early));

        var version = await client.RequestAsync(Tversion, VersionPayload(65536, "9P2000"), cts.Token);
        Assert.Equal(Rversion, version.Type);
        Assert.Equal(4096u, GetU32(version.Payload));
        int vlen = GetU16(version.Payload, 4);
        Assert.Equal("9P2000", Encoding.UTF8.GetString(version.Payload, 6, vlen));
        Assert.Equal(3, requests.Count);
        Assert.Equal(3, replies.Count);

        var attach = await client.RequestAsync(Tattach, AttachPayload(1), cts.Token);
        Assert.Equal(Rattach, attach.Type);
        Assert.Equal(13, attach.Payload.Length);

        var unknownWalk = await client.RequestAsync(Twalk,
            WalkPayload(99, 100, "draw"), cts.Token);
        Assert.Equal("unknown fid", ErrorText(unknownWalk));

        var walk = await client.RequestAsync(Twalk, WalkPayload(1, 2, "draw"), cts.Token);
        Assert.Equal(Rwalk, walk.Type);
        Assert.Equal(1, GetU16(walk.Payload));

        var missing = await client.RequestAsync(Twalk, WalkPayload(1, 3, "missing"), cts.Token);
        Assert.Equal(Rwalk, missing.Type);
        Assert.Equal(0, GetU16(missing.Payload));

        var walkFile = await client.RequestAsync(Twalk, WalkPayload(1, 4, "mouse"), cts.Token);
        Assert.Equal(1, GetU16(walkFile.Payload));
        var notDir = await client.RequestAsync(Twalk, WalkPayload(4, 5, "child"), cts.Token);
        Assert.Equal(Rwalk, notDir.Type);
        Assert.Equal(0, GetU16(notDir.Payload));

        // Walking with the same fid updates that fid in place.
        var walkSame = await client.RequestAsync(Twalk, WalkPayload(2, 2, "new"), cts.Token);
        Assert.Equal(1, GetU16(walkSame.Payload));
        var openSame = await client.RequestAsync(Topen, OpenPayload(2, 0), cts.Token);
        Assert.Equal(Ropen, openSame.Type);

        await cts.CancelAsync();
        await task;
    }

    [Fact]
    public async Task Open_create_read_write_stat_clunk_flush_remove_and_invalid_frames()
    {
        var (clientStream, serverStream) = DuplexPipeStream.CreatePair();
        var node = new CountingClunkNode();
        var server = new NinePFileServer(serverStream, node);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var task = server.RunAsync(cts.Token);
        var client = new RawClient(clientStream);
        await AttachAsync(client, cts.Token);

        var openUnknown = await client.RequestAsync(Topen, OpenPayload(99, 0), cts.Token);
        Assert.Equal("unknown fid", ErrorText(openUnknown));

        var openRoot = await client.RequestAsync(Topen, OpenPayload(1, 0), cts.Token);
        Assert.Equal(Ropen, openRoot.Type);
        uint iounit = GetU32(openRoot.Payload, 13);
        Assert.Equal(8192u - 7 - 4, iounit);

        var readClosed = await client.RequestAsync(Tread, ReadPayload(99, 0, 8), cts.Token);
        Assert.Equal("fid is not open", ErrorText(readClosed));
        var attach2 = await client.RequestAsync(Tattach, AttachPayload(2), cts.Token);
        Assert.Equal(Rattach, attach2.Type);
        var readNotOpen = await client.RequestAsync(Tread, ReadPayload(2, 0, 8), cts.Token);
        Assert.Equal("fid is not open", ErrorText(readNotOpen));

        var readDir = await client.RequestAsync(Tread, ReadPayload(1, 0, 1), cts.Token);
        Assert.Equal(Rread, readDir.Type);
        Assert.Equal(1u, GetU32(readDir.Payload));
        var dirFull = await client.RequestAsync(Tread, ReadPayload(1, 0, 8192), cts.Token);
        Assert.True(GetU32(dirFull.Payload) > 0);
        uint fullLen = GetU32(dirFull.Payload);
        string dirText = Encoding.ASCII.GetString(dirFull.Payload, 4, (int)fullLen);
        Assert.Contains("draw", dirText);
        Assert.Contains("mouse", dirText);
        Assert.Equal(6, Count(dirText, "draw9"));
        var dirTail = await client.RequestAsync(Tread, ReadPayload(1, 3, 4), cts.Token);
        Assert.Equal(4u, GetU32(dirTail.Payload));
        var dirPast = await client.RequestAsync(Tread, ReadPayload(1, fullLen, 10), cts.Token);
        Assert.Equal(0u, GetU32(dirPast.Payload));
        var dirBeyond = await client.RequestAsync(Tread, ReadPayload(1, fullLen + 5, 10), cts.Token);
        Assert.Equal(0u, GetU32(dirBeyond.Payload));

        var writeUnknown = await client.RequestAsync(Twrite, WritePayload(99, 0, new byte[] { 1 }), cts.Token);
        Assert.Equal("fid is not open", ErrorText(writeUnknown));
        var writeNotOpen = await client.RequestAsync(Twrite, WritePayload(2, 0, new byte[] { 1 }), cts.Token);
        Assert.Equal("fid is not open", ErrorText(writeNotOpen));

        var statUnknown = await client.RequestAsync(Tstat, FidPayload(99), cts.Token);
        Assert.Equal("unknown fid", ErrorText(statUnknown));
        var stat = await client.RequestAsync(Tstat, FidPayload(1), cts.Token);
        Assert.Equal(Rstat, stat.Type);
        string statText = Encoding.ASCII.GetString(stat.Payload);
        Assert.Equal(3, Count(statText, "draw9"));

        var createUnknown = await client.RequestAsync(Tcreate,
            CreatePayload(99, "x", 0x1FF, 0), cts.Token);
        Assert.Equal("unknown fid", ErrorText(createUnknown));
        var createBad = await client.RequestAsync(Tcreate,
            CreatePayload(1, "missing", 0x1FF, 0), cts.Token);
        Assert.Equal("permission denied", ErrorText(createBad));
        var walkFile = await client.RequestAsync(Twalk, WalkPayload(1, 3, "mouse"), cts.Token);
        Assert.Equal(1, GetU16(walkFile.Payload));
        var createOnFile = await client.RequestAsync(Tcreate,
            CreatePayload(3, "new", 0x180, 1), cts.Token);
        Assert.Equal("permission denied", ErrorText(createOnFile));
        var create = await client.RequestAsync(Tcreate,
            CreatePayload(1, "draw", 0x1FF, 0), cts.Token);
        Assert.Equal(Rcreate, create.Type);
        Assert.Equal(17, create.Payload.Length);
        var readCreated = await client.RequestAsync(Tread, ReadPayload(1, 0, 8), cts.Token);
        Assert.Equal(Rread, readCreated.Type);

        var attach4 = await client.RequestAsync(Tattach, AttachPayload(4), cts.Token);
        Assert.Equal(Rattach, attach4.Type);
        var clunk = await client.RequestAsync(Tclunk, FidPayload(4), cts.Token);
        Assert.Equal(Rclunk, clunk.Type);
        Assert.Equal(1, node.Clunks);
        var clunkAgain = await client.RequestAsync(Tclunk, FidPayload(4), cts.Token);
        Assert.Equal(Rclunk, clunkAgain.Type);
        Assert.Equal(1, node.Clunks);
        var unknownAfterClunk = await client.RequestAsync(Tstat, FidPayload(4), cts.Token);
        Assert.Equal("unknown fid", ErrorText(unknownAfterClunk));

        var flush = await client.RequestAsync(Tflush, new byte[] { 0, 1 }, cts.Token);
        Assert.Equal(Rflush, flush.Type);
        var remove = await client.RequestAsync(Tremove, FidPayload(2), cts.Token);
        Assert.Equal("permission denied", ErrorText(remove));

        var unsupported = await client.RequestAsync(99, [], cts.Token);
        Assert.Equal("unsupported message", ErrorText(unsupported));

        await cts.CancelAsync();
        await task;

        static int Count(string text, string needle)
        {
            int n = 0, at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                n++;
                at += needle.Length;
            }
            return n;
        }
    }

    [Fact]
    public async Task Invalid_frame_sizes_and_eof()
    {
        async Task<Exception?> Run(byte[] bytes, uint max = 1 << 20)
        {
            var stream = new MemoryStream(bytes);
            var server = new NinePFileServer(stream, new NinePNodeProbe(), max);
            try
            {
                await server.RunAsync();
                return null;
            }
            catch (Exception e)
            {
                return e;
            }
        }

        var tooSmall = new byte[] { 3, 0, 0, 0, 0, 0, 0 };
        var small = Assert.IsType<InvalidDataException>(await Run(tooSmall));
        Assert.Contains("Invalid 9P frame size: 3", small.Message);
        var tooBig = new byte[] { 9, 0, 16, 0, 0, 0, 0 };
        var big = Assert.IsType<InvalidDataException>(await Run(tooBig));
        Assert.Contains("Invalid 9P frame size:", big.Message);
        Assert.Null(await Run(Array.Empty<byte>()));

        // A seven-byte frame is exactly the header: accepted as an unsupported message.
        var (clientStream, serverStream) = DuplexPipeStream.CreatePair();
        var server = new NinePFileServer(serverStream, new NinePNodeProbe());
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var task = server.RunAsync(cts.Token);
        var client = new RawClient(clientStream);
        var reply = await client.RequestAsync(99, [], cts.Token);
        Assert.Equal("unsupported message", ErrorText(reply));
        await cts.CancelAsync();
        await task;

        // A frame exactly at the maximum message size is accepted.
        var (clientStream2, serverStream2) = DuplexPipeStream.CreatePair();
        var server2 = new NinePFileServer(serverStream2, new NinePNodeProbe(),
            maximumMessageSize: 7);
        using var cts2 = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        var task2 = server2.RunAsync(cts2.Token);
        var client2 = new RawClient(clientStream2);
        var boundary = await client2.RequestAsync(99, [], cts2.Token);
        Assert.Equal("unsupported message", ErrorText(boundary));
        await cts2.CancelAsync();
        await task2;
    }

    private sealed class NinePNodeProbe : NinePNode
    {
        public NinePNodeProbe() : base("root", 1, true) { }
        public override IEnumerable<NinePNode> Children => [];
    }

    [Fact]
    public async Task Server_flushes_and_reports_blocking_read_failure()
    {
        var (clientStream, serverStream) = DuplexPipeStream.CreatePair();
        var tracking = new TrackingStream(serverStream);
        var server = new NinePFileServer(tracking, new ThrowingReadNode());
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var task = server.RunAsync(cts.Token);
        var client = new RawClient(clientStream);
        await AttachAsync(client, cts.Token);
        Assert.True(tracking.FlushCalls > 0);

        var open = await client.RequestAsync(Topen, OpenPayload(1, 0), cts.Token);
        Assert.Equal(Ropen, open.Type);

        var oldError = Console.Error;
        var errorText = new StringWriter();
        Console.SetError(errorText);
        try
        {
            await client.SendAsync(Tread, 50, ReadPayload(1, 0, 8), cts.Token);
            var version = await client.RequestAsync(Tversion, VersionPayload(8192, "9P2000"), cts.Token);
            Assert.Equal(Rversion, version.Type);
            for (int i = 0; i < 100 && !errorText.ToString().Contains("9P read:"); i++)
                await Task.Delay(10);
            Assert.Contains("9P read:", errorText.ToString());
            Assert.Contains("boom", errorText.ToString());
        }
        finally
        {
            Console.SetError(oldError);
        }

        await cts.CancelAsync();
        await task;
    }

    [Fact]
    public async Task Blocking_mouse_read_does_not_starve_other_requests()
    {
        var device = new Draw9Device(8, 8);
        var (clientStream, serverStream) = DuplexPipeStream.CreatePair();
        var server = new NinePFileServer(serverStream, device.Root);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var task = server.RunAsync(cts.Token);
        var client = new RawClient(clientStream);
        await AttachAsync(client, cts.Token);
        var walk = await client.RequestAsync(Twalk, WalkPayload(1, 2, "mouse"), cts.Token);
        Assert.Equal(1, GetU16(walk.Payload));
        var open = await client.RequestAsync(Topen, OpenPayload(2, 0), cts.Token);
        Assert.Equal(Ropen, open.Type);

        await client.SendAsync(Tread, 77, ReadPayload(2, 0, 64), cts.Token);
        await Task.Delay(30);
        var version = await client.RequestAsync(Tversion, VersionPayload(8192, "9P2000"), cts.Token);
        Assert.Equal(Rversion, version.Type);

        device.Mouse.Post("down 1 2");
        var reply = await RawClient.ReadReplyAsync(clientStream, cts.Token);
        Assert.Equal(Rread, reply.Type);
        int n = (int)GetU32(reply.Payload);
        Assert.Equal("down 1 2\n", Encoding.UTF8.GetString(reply.Payload, 4, n));

        await cts.CancelAsync();
        await task;
    }
    private sealed class OpenTrackingNode : NinePNode
    {
        public int Opens;
        public byte LastMode;
        public OpenTrackingNode() : base("child", 20) { }
        public override Task OpenAsync(NinePFid fid, byte mode, CancellationToken ct)
        {
            Opens++;
            LastMode = mode;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Create_opens_the_child_and_marks_the_fid_open()
    {
        var child = new OpenTrackingNode();
        var root = new NinePDirectory("root", 1, child);
        var (clientStream, serverStream) = DuplexPipeStream.CreatePair();
        var server = new NinePFileServer(serverStream, root);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var task = server.RunAsync(cts.Token);
        var client = new RawClient(clientStream);
        await AttachAsync(client, cts.Token);
        var create = await client.RequestAsync(Tcreate,
            CreatePayload(1, "child", 0x180, 1), cts.Token);
        Assert.Equal(Rcreate, create.Type);
        Assert.Equal(1, child.Opens);
        Assert.Equal(1, child.LastMode);
        var read = await client.RequestAsync(Tread, ReadPayload(1, 0, 8), cts.Token);
        Assert.Equal(Rread, read.Type);
        await cts.CancelAsync();
        await task;
    }

    private sealed class MutableDir : NinePNode
    {
        public List<NinePNode> Items = [new NinePMemoryFile("one", 2, new byte[] { 1 })];
        public MutableDir() : base("mut", 30, true) { }
        public override IEnumerable<NinePNode> Children => Items;
    }

    [Fact]
    public async Task Directory_data_is_cached_from_open()
    {
        var root = new MutableDir();
        var (clientStream, serverStream) = DuplexPipeStream.CreatePair();
        var server = new NinePFileServer(serverStream, root);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var task = server.RunAsync(cts.Token);
        var client = new RawClient(clientStream);
        await AttachAsync(client, cts.Token);
        var open = await client.RequestAsync(Topen, OpenPayload(1, 0), cts.Token);
        Assert.Equal(Ropen, open.Type);
        root.Items.Add(new NinePMemoryFile("two", 3, new byte[] { 2 }));
        var first = await client.RequestAsync(Tread, ReadPayload(1, 0, 4096), cts.Token);
        Assert.Equal(Rread, first.Type);
        uint len = GetU32(first.Payload);
        var firstBytes = first.Payload[4..(4 + (int)len)].ToArray();
        string firstText = Encoding.ASCII.GetString(firstBytes);
        Assert.Contains("one", firstText);
        Assert.DoesNotContain("two", firstText);

        root.Items.Add(new NinePMemoryFile("three", 4, new byte[] { 3 }));
        var second = await client.RequestAsync(Tread, ReadPayload(1, 0, 4096), cts.Token);
        uint len2 = GetU32(second.Payload);
        Assert.Equal(len, len2);
        Assert.Equal(firstBytes, second.Payload[4..(4 + (int)len2)]);
        await cts.CancelAsync();
        await task;
    }

}
