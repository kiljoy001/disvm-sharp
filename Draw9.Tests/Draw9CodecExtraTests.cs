using Draw9;

namespace Draw9.Tests;

public sealed class Draw9CodecExtraTests
{
    private sealed class FailingTarget : Draw9Target
    {
        public override int ImageInfo(uint id, out Draw9Rect r, out uint chan)
        {
            r = new Draw9Rect(0, 0, 2, 2);
            chan = Draw9Constants.RGBA32;
            return 0;
        }
    }

    private sealed class SpanTarget : Draw9Target
    {
        public uint Chan = Draw9Constants.RGBA32;
        public int WriteLen = -1;
        public int ReadLen = -1;
        public byte[]? WriteData;
        public Draw9Rect LastRect;
        public int ReadValue = 0x5A;
        public override int ImageInfo(uint id, out Draw9Rect r, out uint chan)
        {
            r = new Draw9Rect(0, 0, 2, 2);
            chan = Chan;
            return 0;
        }

        public override int ImageWrite(uint id, Draw9Rect r, ReadOnlySpan<byte> data)
        {
            LastRect = r;
            WriteLen = data.Length;
            WriteData = data.ToArray();
            return 0;
        }

        public override int ImageRead(uint id, Draw9Rect r, Span<byte> data)
        {
            LastRect = r;
            ReadLen = data.Length;
            data.Fill((byte)ReadValue);
            return 0;
        }
    }

    private sealed class RecordTarget : Draw9Target
    {
        public List<string> Calls = [];
        public override int Screen(uint id, uint imageId, uint fillId, int publicWindow)
        {
            Calls.Add($"screen {id} {imageId} {fillId} {publicWindow}");
            return 0;
        }

        public override int String(uint dst, uint src, uint font, Draw9Point p,
            Draw9Rect clip, Draw9Point sp, ReadOnlySpan<ushort> idx, uint bgid,
            Draw9Point bgpt)
        {
            Calls.Add($"string {dst} {src} {font} {p.X},{p.Y} {clip.MinX},{clip.MinY},{clip.MaxX},{clip.MaxY} " +
                $"{sp.X},{sp.Y} {string.Join(",", idx.ToArray())} {bgid} {bgpt.X},{bgpt.Y}");
            return 0;
        }

        public override int Poly(uint dst, ReadOnlySpan<Draw9Point> pts,
            uint end0, uint end1, uint radius, uint src, Draw9Point sp, Draw9Op op)
        {
            Calls.Add($"poly {pts.Length} {end0} {end1} {radius} {src} {sp.X},{sp.Y} {(int)op}");
            return 0;
        }

        public override int FillPoly(uint dst, ReadOnlySpan<Draw9Point> pts,
            uint wind, uint src, Draw9Point sp, Draw9Op op)
        {
            Calls.Add($"fill {pts.Length} {wind} {src} {sp.X},{sp.Y}");
            return 0;
        }
    }

    private static Draw9Rect R(int x0, int y0, int x1, int y1) => new(x0, y0, x1, y1);
    private static Draw9Point P(int x, int y) => new(x, y);

    private static int Exec(byte[] data, Draw9Target target, out string? error,
        Draw9Reply? reply = null)
    {
        var c = new Draw9Connection(target) { Reply = reply };
        return Draw9Codec.Execute(c, data, out error);
    }

    private static byte[] Encode(Action<Draw9Buffer> encode)
    {
        var b = new Draw9Buffer();
        encode(b);
        return b.ToArray();
    }

    [Fact]
    public void Null_connection_unknown_and_truncated_commands_report_exact_errors()
    {
        Assert.Equal(-1, Draw9Codec.Execute(null, new byte[] { 1 }, out var err));
        Assert.Equal("bad argument", err);

        var cases = new (byte Cmd, string Error)[]
        {
            ((byte)'O', "truncated O"),
            ((byte)'b', "truncated b"),
            ((byte)'A', "truncated A"),
            ((byte)'f', "truncated f"),
            ((byte)'c', "truncated c"),
            ((byte)'d', "truncated d"),
            ((byte)'L', "truncated L"),
            ((byte)'p', "truncated polygon"),
            ((byte)'P', "truncated polygon"),
            ((byte)'e', "truncated e"),
            ((byte)'i', "truncated i"),
            ((byte)'l', "truncated l"),
            ((byte)'s', "truncated string"),
            ((byte)'x', "truncated string"),
            ((byte)'t', "truncated t"),
            ((byte)'y', "truncated y"),
            ((byte)'w', "truncated y"),
            ((byte)'r', "truncated r"),
            ((byte)'Y', "unsupported compressed image"),
            ((byte)0x99, "unknown command"),
        };
        foreach (var (cmd, expected) in cases)
        {
            Assert.Equal(-1, Exec(new[] { cmd }, new FailingTarget(), out err));
            Assert.Equal(expected, err);
        }
    }

    [Fact]
    public void Every_target_failure_is_reported()
    {
        var payloads = new[]
        {
            Encode(b => Draw9Codec.EncodeAlloc(b, 1, 2, 0, Draw9Constants.RGBA32, 1,
                R(0, 0, 1, 1), R(0, 0, 1, 1), 0)),
            Encode(b => Draw9Codec.EncodeScreen(b, 1, 2, 3, 4)),
            Encode(b => Draw9Codec.EncodeFree(b, 1)),
            Encode(b => Draw9Codec.EncodeClip(b, 1, 2, R(0, 0, 1, 1))),
            Encode(b => Draw9Codec.EncodeDraw(b, 0, 1, 0, R(0, 0, 1, 1), P(0, 0), P(0, 0))),
            Encode(b => Draw9Codec.EncodeLine(b, 0, P(0, 0), P(1, 1), 0, 0, 0, 1, P(0, 0))),
            Encode(b => Draw9Codec.EncodePoly(b, 0, new[] { P(0, 0), P(1, 1) }, 0, 0, 0, 1, P(0, 0))),
            Encode(b => Draw9Codec.EncodeFillPoly(b, 0, new[] { P(0, 0), P(1, 0), P(0, 1) }, 0, 1, P(0, 0))),
            Encode(b => Draw9Codec.EncodeEllipse(b, 0, 1, P(0, 0), 1, 1, 0, P(0, 0), 0, 0)),
            Encode(b => Draw9Codec.EncodeFont(b, 1, 10, 5)),
            Encode(b => Draw9Codec.EncodeFontChar(b, 1, 2, 3, R(0, 0, 1, 1), P(0, 0), 0, 1)),
            Encode(b => Draw9Codec.EncodeString(b, 0, 1, 2, P(0, 0), R(0, 0, 1, 1), P(0, 0), new ushort[] { 1 })),
            Encode(b => Draw9Codec.EncodeStringBg(b, 0, 1, 2, P(0, 0), R(0, 0, 1, 1), P(0, 0), new ushort[] { 1 }, 9, P(2, 3))),
            Encode(b => Draw9Codec.EncodeTop(b, 1, new uint[] { 2 })),
            Encode(b => Draw9Codec.EncodeVisible(b)),
            Encode(b => Draw9Codec.EncodeWrite(b, 1, R(0, 0, 1, 1), new byte[4])),
            Encode(b => Draw9Codec.EncodeRead(b, 1, R(0, 0, 1, 1))),
        };
        foreach (byte[] data in payloads)
        {
            Assert.True(Exec(data, new FailingTarget(), out var error) < 0);
            Assert.Equal("target failed", error);
        }
    }

    [Fact]
    public void Image_write_and_read_validate_channel_rect_bounds_and_data()
    {
        var b = new Draw9Buffer();
        Draw9Codec.EncodeWrite(b, 1, R(0, 0, 1, 1), new byte[4]);
        var badChannel = new SpanTarget { Chan = 0x1234 };
        Assert.True(Exec(b.ToArray(), badChannel, out var err) < 0);
        Assert.Equal("unsupported channel", err);

        b = new Draw9Buffer();
        Draw9Codec.EncodeRead(b, 1, R(0, 0, 1, 1));
        Assert.True(Exec(b.ToArray(), badChannel, out err) < 0);
        Assert.Equal("unsupported channel", err);

        b = new Draw9Buffer();
        b.PutByte((int)Draw9Command.ImageWrite);
        b.PutUInt32(1);
        b.PutRect(R(5, 0, 2, 1));
        Assert.True(Exec(b.ToArray(), new SpanTarget(), out err) < 0);
        Assert.Equal("bad image rect", err);
        b = new Draw9Buffer();
        b.PutByte((int)Draw9Command.ImageRead);
        b.PutUInt32(1);
        b.PutRect(R(5, 0, 2, 1));
        Assert.True(Exec(b.ToArray(), new SpanTarget(), out err) < 0);
        Assert.Equal("bad image rect", err);

        b = new Draw9Buffer();
        b.PutByte((int)Draw9Command.ImageWrite);
        b.PutUInt32(1);
        b.PutRect(R(0, 0, 1, 600_000_000));
        Assert.True(Exec(b.ToArray(), new SpanTarget(), out err) < 0);
        Assert.Equal("image write too large", err);
        b = new Draw9Buffer();
        b.PutByte((int)Draw9Command.ImageRead);
        b.PutUInt32(1);
        b.PutRect(R(0, 0, 1, 600_000_000));
        Assert.True(Exec(b.ToArray(), new SpanTarget(), out err) < 0);
        Assert.Equal("image read too large", err);

        b = new Draw9Buffer();
        Draw9Codec.EncodeWrite(b, 1, R(0, 0, 2, 1), new byte[4]);
        Assert.True(Exec(b.ToArray(), new SpanTarget(), out err) < 0);
        Assert.Equal("truncated y data", err);

        // Non-zero origins verify the span width/height arithmetic.
        var target = new SpanTarget();
        b = new Draw9Buffer();
        Draw9Codec.EncodeWrite(b, 4, R(1, 2, 3, 4),
            Enumerable.Range(1, 16).Select(i => (byte)i).ToArray());
        Assert.Equal(0, Exec(b.ToArray(), target, out err));
        Assert.Null(err);
        Assert.Equal(16, target.WriteLen);
        Assert.Equal(R(1, 2, 3, 4), target.LastRect);
        Assert.Equal(16, target.WriteData!.Length);
        Assert.Equal(1, target.WriteData[0]);

        b = new Draw9Buffer();
        Draw9Codec.EncodeRead(b, 4, R(1, 2, 3, 4));
        byte[]? reply = null;
        Assert.Equal(0, Exec(b.ToArray(), target, out err, r => { reply = r; return 0; }));
        Assert.Null(err);
        Assert.Equal(16, target.ReadLen);
        Assert.NotNull(reply);
        Assert.Equal(37, reply!.Length);
        Assert.Equal((byte)Draw9Command.ReadReply, reply[0]);
        Assert.Equal(4u, BitConverter.ToUInt32(reply, 1));
        Assert.Equal(1, BitConverter.ToInt32(reply, 5));
        Assert.Equal(2, BitConverter.ToInt32(reply, 9));
        Assert.Equal(3, BitConverter.ToInt32(reply, 13));
        Assert.Equal(4, BitConverter.ToInt32(reply, 17));
        Assert.Equal(0x5A, reply[21]);
        Assert.Equal(0x5A, reply[36]);

        // A zero-size rect still allocates one byte for the target and produces a 21-byte reply.
        var zeroTarget = new SpanTarget();
        b = new Draw9Buffer();
        Draw9Codec.EncodeRead(b, 5, R(2, 3, 2, 3));
        Assert.Equal(0, Exec(b.ToArray(), zeroTarget, out err, r => { reply = r; return 0; }));
        Assert.Null(err);
        Assert.Equal(1, zeroTarget.ReadLen);
        Assert.Equal(21, reply!.Length);
    }

    [Fact]
    public void Image_read_reply_transport_failures_and_boundaries()
    {
        var read = Encode(b => Draw9Codec.EncodeRead(b, 1, R(0, 0, 1, 1)));
        Assert.True(Exec(read, new SpanTarget(), out var err) < 0);
        Assert.Equal("no reply transport", err);
        Assert.True(Exec(read, new SpanTarget(), out err, _ => -1) < 0);
        Assert.Equal("reply failed", err);
        Assert.Equal(0, Exec(read, new SpanTarget(), out err, _ => 1));
        Assert.Null(err);

        // Equal width/height is allowed and does not divide by zero.
        var write = Encode(b => Draw9Codec.EncodeWrite(b, 1, R(1, 1, 1, 1), ReadOnlySpan<byte>.Empty));
        Assert.Equal(0, Exec(write, new SpanTarget(), out err));
        Assert.Null(err);
        var zeroRead = Encode(b => Draw9Codec.EncodeRead(b, 1, R(1, 1, 1, 1)));
        Assert.Equal(0, Exec(zeroRead, new SpanTarget(), out err, _ => 0));
        Assert.Null(err);

        // At height == int.MaxValue / bpl the write header is not rejected as too large;
        // it fails later because the payload is missing.
        var boundary = new Draw9Buffer();
        boundary.PutByte((int)Draw9Command.ImageWrite);
        boundary.PutUInt32(1);
        boundary.PutRect(R(0, 0, 1, int.MaxValue / 4));
        Assert.True(Exec(boundary.ToArray(), new SpanTarget(), out err) < 0);
        Assert.Equal("truncated y data", err);
    }

    [Fact]
    public void Screen_string_bg_poly_and_fill_poly_round_trip()
    {
        var target = new RecordTarget();
        var b = new Draw9Buffer();
        Draw9Codec.EncodeScreen(b, 7, 8, 9, 10);
        Assert.Equal(0, Exec(b.ToArray(), target, out var err));
        Assert.Null(err);
        Assert.Equal("screen 7 8 9 10", target.Calls[^1]);

        b = new Draw9Buffer();
        var idx = new ushort[] { 65, 66, 67 };
        Draw9Codec.EncodeStringBg(b, 1, 2, 3, P(4, 5), R(6, 7, 8, 9), P(10, 11), idx, 12, P(13, 14));
        Assert.Equal(0, Exec(b.ToArray(), target, out err));
        Assert.Null(err);
        Assert.Equal("string 1 2 3 4,5 6,7,8,9 10,11 65,66,67 12 13,14", target.Calls[^1]);

        b = new Draw9Buffer();
        Draw9Codec.EncodeString(b, 1, 2, 3, P(4, 5), R(6, 7, 8, 9), P(10, 11), idx);
        Assert.Equal(0, Exec(b.ToArray(), target, out err));
        Assert.Null(err);
        Assert.Contains("string 1 2 3 4,5 6,7,8,9 10,11 65,66,67 0 0,0", target.Calls[^1]);

        b = new Draw9Buffer();
        Draw9Codec.EncodePoly(b, 1, new[] { P(5, 6) }, 2, 3, 4, 5, P(7, 8));
        Assert.Equal(0, Exec(b.ToArray(), target, out err));
        Assert.Null(err);
        Assert.Equal("poly 1 2 3 4 5 7,8 11", target.Calls[^1]);

        b = new Draw9Buffer();
        Draw9Codec.EncodeFillPoly(b, 1, new[] { P(5, 6), P(7, 8), P(9, 10) }, 2, 3, P(4, 5));
        Assert.Equal(0, Exec(b.ToArray(), target, out err));
        Assert.Null(err);
        Assert.Equal("fill 3 2 3 4,5", target.Calls[^1]);
    }

    [Fact]
    public void String_index_and_top_id_truncation_and_polygon_count_edges()
    {
        var target = new RecordTarget();
        var str = Encode(b => Draw9Codec.EncodeString(b, 0, 1, 2, P(0, 0),
            R(0, 0, 1, 1), P(0, 0), new ushort[] { 65 }));
        Assert.True(Exec(str[..^1], target, out var err) < 0);
        Assert.Equal("truncated string indices", err);
        var strBg = Encode(b => Draw9Codec.EncodeStringBg(b, 0, 1, 2, P(0, 0),
            R(0, 0, 1, 1), P(0, 0), new ushort[] { 65 }, 9, P(1, 1)));
        Assert.True(Exec(strBg[..^1], target, out err) < 0);
        Assert.Equal("truncated string indices", err);

        var top = new Draw9Buffer();
        top.PutByte((int)Draw9Command.Top);
        top.PutByte(1);
        top.PutUInt16(1);
        Assert.True(Exec(top.ToArray(), target, out err) < 0);
        Assert.Equal("truncated top ids", err);

        var one = Encode(b => Draw9Codec.EncodePoly(b, 0, new[] { P(1, 2) }, 0, 0, 0, 1, P(0, 0)));
        Assert.Equal(0, Exec(one, target, out err));
        Assert.Null(err);
        Assert.StartsWith("poly 1", target.Calls[^1]);

        var huge = new Draw9Buffer();
        huge.PutByte((int)Draw9Command.FillPoly);
        huge.PutUInt32(0);
        huge.PutUInt16(0xFFFF);
        huge.PutUInt32(0);
        huge.PutUInt32(0);
        huge.PutUInt32(0);
        huge.PutUInt32(0);
        huge.PutPoint(P(0, 0));
        huge.PutPoint(P(0, 0));
        Assert.True(Exec(huge.ToArray(), target, out err) < 0);
        Assert.Equal("truncated polygon points", err);

        var polyTail = Encode(b => Draw9Codec.EncodePoly(b, 0,
            new[] { P(0, 0), P(100, -100), P(-100, 100) }, 0, 0, 0, 1, P(0, 0)));
        Assert.True(Exec(polyTail[..^1], target, out err) < 0);
        Assert.Equal("truncated polygon points", err);

        var emptyPoly = new Draw9Buffer();
        Draw9Codec.EncodePoly(emptyPoly, 0, ReadOnlySpan<Draw9Point>.Empty, 0, 0, 0, 1, P(0, 0));
        Draw9Codec.EncodeFillPoly(emptyPoly, 0, ReadOnlySpan<Draw9Point>.Empty, 0, 1, P(0, 0));
        Assert.Equal(0, emptyPoly.Length);

        // Inline negative deltas exercise the sign-extension branch.
        var negative = Encode(b => Draw9Codec.EncodeFillPoly(b, 0,
            new[] { P(10, 10), P(-54, 10), P(-54, -54) }, 0, 1, P(0, 0)));
        Assert.Equal(0, Exec(negative, target, out err));
        Assert.Null(err);
    }
}
