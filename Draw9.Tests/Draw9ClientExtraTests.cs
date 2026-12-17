using System.Text;
using Draw9;

namespace Draw9.Tests;

public sealed class Draw9ClientExtraTests
{
    private sealed class StringCapture : Draw9Target
    {
        public List<ushort> Indices = [];
        public override int String(uint dst, uint src, uint font, Draw9Point p,
            Draw9Rect clip, Draw9Point sp, ReadOnlySpan<ushort> idx, uint bgid,
            Draw9Point bgpt)
        {
            Indices = idx.ToArray().ToList();
            return 0;
        }
    }

    private static (Draw9Client Client, List<byte[]> Writes) Make()
    {
        var writes = new List<byte[]>();
        var client = new Draw9Client(data =>
        {
            writes.Add(data.ToArray());
            return 0;
        });
        return (client, writes);
    }

    private static Draw9Rect R(int x0, int y0, int x1, int y1) => new(x0, y0, x1, y1);

    private static Draw9Point P(int x, int y) => new(x, y);

    [Fact]
    public void Hello_validates_writer_name_flags_and_truncation()
    {
        Assert.Equal(-1, Draw9Client.Hello(null!, "x", 0));
        byte[]? seen = null;
        Assert.Equal(0, Draw9Client.Hello(d => { seen = d.ToArray(); return 0; }, "abc", 0x7A));
        Assert.Equal(new byte[] { (byte)'H', 0x7A, 3, 0, (byte)'a', (byte)'b', (byte)'c' }, seen);
        Assert.Equal(0, Draw9Client.Hello(d => { seen = d.ToArray(); return 0; }, null!, 0));
        Assert.Equal(new byte[] { (byte)'H', 0, 0, 0 }, seen);
        string longName = new string('x', 300);
        Assert.Equal(0, Draw9Client.Hello(d => { seen = d.ToArray(); return 0; }, longName, 1));
        Assert.Equal(259, seen!.Length);
        Assert.Equal(255, seen[2]);
        Assert.Equal(0, seen[3]);
        Assert.Equal((byte)'x', seen[258]);
        Assert.Equal(-1, Draw9Client.Hello(_ => -1, "x", 0));
        Assert.Equal(0, Draw9Client.Hello(_ => 1, "x", 0));

        Assert.Throws<ArgumentNullException>(() => new Draw9Client(null!));
    }

    [Fact]
    public void Flush_retains_buffer_on_failure_and_clears_on_success()
    {
        var writes = new List<byte[]>();
        int result = 0;
        var client = new Draw9Client(data =>
        {
            writes.Add(data.ToArray());
            return result;
        });
        Assert.Equal(0, client.Flush());
        Assert.Empty(writes);
        client.SetOp(Draw9Op.SinD);
        result = -1;
        Assert.Equal(-1, client.Flush());
        Assert.Single(writes);
        result = 0;
        Assert.Equal(0, client.Flush());
        Assert.Equal(2, writes.Count);
        Assert.Equal(writes[0], writes[1]);
        Assert.Equal(0, client.Flush());
        Assert.Equal(2, writes.Count);
        result = 1;
        client.SetOp(Draw9Op.DinS);
        Assert.Equal(0, client.Flush());
        Assert.Equal(3, writes.Count);
    }

    [Fact]
    public void Palette_shortcuts_only_1x1_ids_below_64()
    {
        const uint color = 0x11223344;

        static (Draw9Client, List<byte[]>) New() => Make();
        static void Flush(Draw9Client c) => Assert.Equal(0, c.Flush());

        var (c1, w1) = New();
        Assert.Equal(0, c1.Alloc(5, R(0, 0, 1, 1), 0, color));
        Flush(c1);
        Assert.Single(w1);
        Assert.Equal((byte)'b', w1[0][0]);
        Assert.Equal(0, c1.Alloc(5, R(0, 0, 1, 1), 0, color));
        Flush(c1);
        Assert.Single(w1);
        Assert.Equal(0, c1.Alloc(5, R(0, 0, 1, 1), 0, color + 1));
        Flush(c1);
        Assert.Equal(2, w1.Count);
        Assert.Equal(0, c1.Alloc(5, R(0, 0, 1, 1), 0, color));
        Flush(c1);
        Assert.Equal(3, w1.Count);

        var (c2, w2) = New();
        c2.Alloc(64, R(0, 0, 1, 1), 0, color);
        Flush(c2);
        c2.Alloc(64, R(0, 0, 1, 1), 0, color);
        Flush(c2);
        Assert.Equal(2, w2.Count);

        var (c3, w3) = New();
        c3.Alloc(5, R(0, 0, 2, 1), 0, color);
        Flush(c3);
        c3.Alloc(5, R(0, 0, 2, 1), 0, color);
        Flush(c3);
        Assert.Equal(2, w3.Count);

        var (c4, w4) = New();
        c4.Alloc(5, R(0, 0, 1, 2), 0, color);
        Flush(c4);
        c4.Alloc(5, R(0, 0, 1, 2), 0, color);
        Flush(c4);
        Assert.Equal(2, w4.Count);

        // A different id is a separate palette entry.
        c4.Alloc(6, R(0, 0, 1, 1), 0, color);
        Flush(c4);
        Assert.Equal(3, w4.Count);
    }

    [Fact]
    public void Commands_encode_and_polygon_calls_validate_length()
    {
        var (client, writes) = Make();
        Assert.Equal(0, client.FreeImage(7));
        Assert.Equal(0, client.Clip(7, 1, R(1, 2, 3, 4)));
        Assert.Equal(0, client.Write(7, R(0, 0, 1, 1), new byte[] { 1, 2, 3, 4 }));
        Assert.Equal(0, client.SetOp(Draw9Op.SinD));
        Assert.Equal(Draw9Op.SinD, client.Op);
        Assert.Equal(0, client.Line(0, P(0, 0), P(1, 1), 0, 0, 1, 7, P(0, 0)));
        Assert.Equal(-1, client.Poly(0, ReadOnlySpan<Draw9Point>.Empty, 0, 0, 0, 1, P(0, 0)));
        Assert.Equal(0, client.Poly(0, new[] { P(0, 0) }, 0, 0, 0, 1, P(0, 0)));
        Assert.Equal(-1, client.FillPoly(0, ReadOnlySpan<Draw9Point>.Empty, 0, 1, P(0, 0)));
        Assert.Equal(0, client.FillPoly(0, new[] { P(0, 0), P(1, 0), P(0, 1) }, 1, 1, P(0, 0)));
        Assert.Equal(0, client.Ellipse(0, 7, P(2, 2), 1, 2, 0, P(0, 0), 0, 0));
        Assert.Equal(0, client.Flush());
        Assert.Single(writes);
        var bytes = writes[0];
        Assert.Equal((byte)'f', bytes[0]);
        Assert.Contains((byte)'c', bytes);
        Assert.Contains((byte)'y', bytes);
        Assert.Contains((byte)'O', bytes);
        Assert.Contains((byte)'L', bytes);
        Assert.Contains((byte)'p', bytes);
        Assert.Contains((byte)'P', bytes);
        Assert.Contains((byte)'e', bytes);
    }

    [Fact]
    public void Clip_and_onscreen_filter_draw_rects()
    {
        static bool Draws(bool clipFirst, uint dst, Draw9Rect rect, bool useId0 = true,
            bool clipWithOtherId = false)
        {
            var (client, writes) = Make();
            if (clipFirst)
            {
                client.Clip(useId0 ? 0u : 1u, 0, R(10, 10, 20, 20));
                client.Flush();
                writes.Clear();
            }
            if (clipWithOtherId)
            {
                client.Clip(1, 0, R(10, 10, 20, 20));
                client.Flush();
                writes.Clear();
            }
            client.Draw(dst, 1, 0, rect, P(0, 0), P(0, 0));
            client.Flush();
            return writes.Count == 1 && writes[0][0] == (byte)'d';
        }

        Assert.True(Draws(false, 0, R(0, 0, 5, 5)));
        Assert.True(Draws(false, 0, R(0, 0, 5, 5), clipWithOtherId: true));
        Assert.True(Draws(true, 0, R(10, 10, 20, 20)));
        Assert.True(Draws(true, 0, R(11, 11, 19, 19)));
        Assert.False(Draws(true, 0, R(0, 0, 10, 20)));
        Assert.False(Draws(true, 0, R(20, 10, 30, 20)));
        Assert.False(Draws(true, 0, R(10, 0, 20, 10)));
        Assert.False(Draws(true, 0, R(10, 20, 20, 30)));
        Assert.False(Draws(true, 0, R(0, 15, 10, 19)));
        Assert.False(Draws(true, 0, R(15, 0, 19, 10)));
        Assert.True(Draws(true, 1, R(0, 0, 10, 20)));
    }

    [Fact]
    public void Font_init_char_and_text_width_track_metrics()
    {
        var (client, writes) = Make();
        Assert.Equal(-1, client.FontInit(5, 12, -1));
        Assert.Equal(0, client.TextWidth(5, "a"));
        Assert.Equal(-1, client.FontChar(5, 1, 0, R(0, 0, 1, 1), P(0, 0), 0, 4));
        Assert.Empty(writes);

        Assert.Equal(0, client.FontInit(5, 12, 3));
        Assert.Equal(0, client.FontChar(5, 1, 0, R(0, 0, 2, 2), P(0, 0), 2, 4));
        Assert.Equal(0, client.FontChar(5, 1, 2, R(0, 0, 2, 2), P(0, 0), 0, 7));
        Assert.Equal(0, client.FontChar(5, 1, 3, R(0, 0, 2, 2), P(0, 0), 0, 9));
        Assert.Equal(0, client.FontChar(5, 1, -1, R(0, 0, 2, 2), P(0, 0), 0, 9));
        Assert.Equal(4, client.TextWidth(5, "\u0000"));
        Assert.Equal(7, client.TextWidth(5, "\u0002"));
        Assert.Equal(0, client.TextWidth(5, "\u0003"));
        Assert.Equal(11, client.TextWidth(5, "\u0000\u0002\u0003"));
        Assert.Equal(0, client.TextWidth(99, "\u0000"));
        Assert.Equal(0, client.Flush());
        Assert.Single(writes);
        Assert.Equal((byte)'i', writes[0][0]);

        // Re-initialising the same id replaces the width/valid tables.
        var (client2, writes2) = Make();
        client2.FontInit(5, 12, 2);
        client2.FontChar(5, 1, 0, R(0, 0, 2, 2), P(0, 0), 0, 4);
        Assert.Equal(4, client2.TextWidth(5, "\u0000"));
        client2.FontInit(5, 14, 1);
        Assert.Equal(0, client2.TextWidth(5, "\u0000"));
        client2.FontChar(5, 1, 0, R(0, 0, 2, 2), P(0, 0), 0, 6);
        Assert.Equal(6, client2.TextWidth(5, "\u0000"));
        client2.Flush();
        Assert.Single(writes2);
    }

    [Fact]
    public void String_culls_by_clip_and_handles_utf16_indices()
    {
        static (Draw9Client Client, List<byte[]> Writes) FontClient()
        {
            var (client, writes) = Make();
            client.FontInit(5, 10, 128);
            client.FontChar(5, 1, 'a', R(0, 0, 2, 2), P(0, 0), 0, 5);
            client.Flush();
            writes.Clear();
            return (client, writes);
        }

        // The box for "a" at (10,20) is x=10..16, y=10..30.
        var (inside, insideWrites) = FontClient();
        inside.Clip(0, 0, R(15, 0, 100, 100));
        inside.Flush();
        insideWrites.Clear();
        inside.String(0, 1, 5, P(10, 20), R(0, 0, 100, 100), P(0, 0), "a");
        inside.Flush();
        Assert.Single(insideWrites);

        var (top, topWrites) = FontClient();
        top.Clip(0, 0, R(0, 0, 100, 25));
        top.Flush();
        topWrites.Clear();
        top.String(0, 1, 5, P(10, 20), R(0, 0, 100, 100), P(0, 0), "a");
        top.Flush();
        Assert.Single(topWrites);

        var (bottom, bottomWrites) = FontClient();
        bottom.Clip(0, 0, R(0, 15, 100, 100));
        bottom.Flush();
        bottomWrites.Clear();
        bottom.String(0, 1, 5, P(10, 20), R(0, 0, 100, 100), P(0, 0), "a");
        bottom.Flush();
        Assert.Single(bottomWrites);

        var (outside, outsideWrites) = FontClient();
        outside.Clip(0, 0, R(0, 0, 5, 5));
        outside.Flush();
        outsideWrites.Clear();
        outside.String(0, 1, 5, P(10, 20), R(0, 0, 100, 100), P(0, 0), "a");
        outside.Flush();
        Assert.Empty(outsideWrites);

        var (unknownFont, unknownWrites) = Make();
        unknownFont.String(0, 1, 99, P(1, 2), R(0, 0, 10, 10), P(0, 0), "x");
        unknownFont.Flush();
        Assert.Single(unknownWrites);

        static List<ushort> Decode(Draw9Client client, List<byte[]> writes, string text)
        {
            client.String(0, 1, 99, P(1, 2), R(0, 0, 10, 10), P(0, 0), text);
            client.Flush();
            Assert.NotEmpty(writes);
            var target = new StringCapture();
            Assert.Equal(0, Draw9Codec.Execute(new Draw9Connection(target),
                writes[^1], out var error));
            Assert.Null(error);
            return target.Indices;
        }

        var (u1, w1) = Make();
        Assert.Equal(new ushort[] { 'a', 'b' }, Decode(u1, w1, "a\uD83D\uDE00b"));
        var (u2, w2) = Make();
        Assert.Equal(new ushort[] { 'x', 0xD83D }, Decode(u2, w2, "x\uD83D"));
        var (u3, w3) = Make();
        Assert.Equal(new ushort[] { 0xD83D, 'x' }, Decode(u3, w3, "\uD83Dx"));
        var (u4, w4) = Make();
        Assert.Equal(new ushort[] { 0xDE00 }, Decode(u4, w4, "\uDE00"));
    }
}
