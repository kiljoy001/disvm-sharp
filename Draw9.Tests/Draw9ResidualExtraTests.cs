using System.Reflection;
using Draw9;

namespace Draw9.Tests;

public sealed class Draw9ResidualExtraTests
{
    private static Draw9Rect R(int x0, int y0, int x1, int y1) => new(x0, y0, x1, y1);
    private static Draw9Point P(int x, int y) => new(x, y);

    private static void Alloc(Draw9MemoryTarget t, uint id, int w, int h,
        uint color = 0, int repl = 0, Draw9Rect? clip = null)
    {
        var r = R(0, 0, w, h);
        Assert.Equal(0, t.ImageAlloc(id, 0, 0, Draw9Constants.RGBA32, repl, r, clip ?? r, color));
    }

    private static void WritePixels(Draw9MemoryTarget t, uint id, int w, int h, uint[] px)
    {
        var bytes = new byte[px.Length * 4];
        for (int i = 0; i < px.Length; i++)
        {
            uint v = px[i];
            bytes[i * 4] = (byte)(v >> 24);
            bytes[i * 4 + 1] = (byte)(v >> 16);
            bytes[i * 4 + 2] = (byte)(v >> 8);
            bytes[i * 4 + 3] = (byte)v;
        }
        Assert.Equal(0, t.ImageWrite(id, R(0, 0, w, h), bytes));
    }

    private sealed class FailingImageInfo : Draw9Target
    {
        public override int ImageWrite(uint id, Draw9Rect r, ReadOnlySpan<byte> data) => 0;
        public override int ImageRead(uint id, Draw9Rect r, Span<byte> data) => 0;
    }

    private sealed class SpanTarget : Draw9Target
    {
        public int WriteLen = -1;
        public int ReadLen = -1;
        public override int ImageInfo(uint id, out Draw9Rect r, out uint chan)
        {
            r = R(0, 0, 100, 100);
            chan = Draw9Constants.RGBA32;
            return 0;
        }
        public override int ImageWrite(uint id, Draw9Rect r, ReadOnlySpan<byte> data)
        {
            WriteLen = data.Length;
            return 0;
        }
        public override int ImageRead(uint id, Draw9Rect r, Span<byte> data)
        {
            ReadLen = data.Length;
            data.Fill(7);
            return 0;
        }
    }

    private static int Exec(byte[] data, Draw9Target target, out string? err, Draw9Reply? reply = null) =>
        Draw9Codec.Execute(new Draw9Connection(target) { Reply = reply }, data, out err);

    [Fact]
    public void Codec_need_and_truncation_and_imageinfo_failure_edges()
    {
        var need = typeof(Draw9Codec).GetMethod("Need", BindingFlags.Static | BindingFlags.NonPublic)!;
        bool Call(int off, int n, int len) => (bool)need.Invoke(null, new object[] { off, n, len })!;
        Assert.True(Call(0, 0, 0));
        Assert.False(Call(-1, 0, 0));
        Assert.False(Call(0, -1, 0));
        Assert.False(Call(1, 0, 0));
        Assert.True(Call(1, 0, 1));
        Assert.False(Call(2, 0, 1));
        Assert.False(Call(1, 1, 1));
        Assert.True(Call(1, 2, 3));

        // A StringBg header cut before its full header must report truncated string.
        var shortBg = new byte[41];
        shortBg[0] = (byte)Draw9Command.StringBg;
        Assert.Equal(-1, Exec(shortBg, new FailingImageInfo(), out var err));
        Assert.Equal("truncated string", err);

        // ImageInfo failures happen before the target's write/read callback.
        var write = new Draw9Buffer();
        Draw9Codec.EncodeWrite(write, 1, R(0, 0, 1, 1), new byte[4]);
        Assert.Equal(-1, Exec(write.ToArray(), new FailingImageInfo(), out err));
        Assert.Equal("target failed", err);
        var read = new Draw9Buffer();
        Draw9Codec.EncodeRead(read, 1, R(0, 0, 1, 1));
        Assert.Equal(-1, Exec(read.ToArray(), new FailingImageInfo(), out err));
        Assert.Equal("target failed", err);

        // Truncated first X coordinate in a two-point polygon.
        var poly = new Draw9Buffer();
        poly.PutByte((int)Draw9Command.FillPoly);
        poly.PutUInt32(0);
        poly.PutUInt16(1);
        poly.PutUInt32(0);
        poly.PutUInt32(0);
        poly.PutUInt32(0);
        poly.PutUInt32(1);
        poly.PutPoint(P(0, 0));
        poly.PutPoint(P(0, 0));
        Assert.Equal(-1, Exec(poly.ToArray(), new SpanTarget(), out err));
        Assert.Equal("truncated polygon points", err);

        // Truncated X as a high-bit coordinate with a valid inline Y still fails.
        var poly2 = new Draw9Buffer();
        poly2.PutByte((int)Draw9Command.FillPoly);
        poly2.PutUInt32(0);
        poly2.PutUInt16(1);
        poly2.PutUInt32(0);
        poly2.PutUInt32(0);
        poly2.PutUInt32(0);
        poly2.PutUInt32(1);
        poly2.PutPoint(P(0, 0));
        poly2.PutPoint(P(0, 0));
        poly2.PutByte(0x80);
        poly2.PutByte(0x00);
        Assert.Equal(-1, Exec(poly2.ToArray(), new SpanTarget(), out err));
        Assert.Equal("truncated polygon points", err);

        // Non-zero rect origins must not change the overflow-limit arithmetic.
        var target = new SpanTarget();
        var largeOrigin = R(0, 300_000_000, 1, 300_000_001);
        var w = new Draw9Buffer();
        Draw9Codec.EncodeWrite(w, 1, largeOrigin, new byte[4]);
        Assert.Equal(0, Exec(w.ToArray(), target, out err));
        Assert.Null(err);
        Assert.Equal(4, target.WriteLen);
        byte[]? reply = null;
        var r = new Draw9Buffer();
        Draw9Codec.EncodeRead(r, 1, largeOrigin);
        Assert.Equal(0, Exec(r.ToArray(), target, out err, data => { reply = data; return 0; }));
        Assert.Null(err);
        Assert.Equal(4, target.ReadLen);
        Assert.Equal(25, reply!.Length);
    }

    [Fact]
    public void Client_font_zero_and_invalid_string_char_width()
    {
        var writes = new List<byte[]>();
        var client = new Draw9Client(d => { writes.Add(d.ToArray()); return 0; });
        Assert.Equal(0, client.FontInit(3, 5, 0));
        Assert.Equal(0, client.TextWidth(3, "abc"));
        client.Flush();
        Assert.Single(writes);

        Assert.Equal(0, client.FontInit(3, 5, 1));
        Assert.Equal(0, client.FontChar(3, 1, 0, R(0, 0, 2, 2), P(0, 0), 0, 2));
        client.Flush();
        writes.Clear();
        // Character index == NChars and beyond does not add width or throw.
        Assert.Equal(0, client.String(0, 1, 3, P(0, 0), R(0, 0, 100, 100), P(0, 0), "\u0001"));
        Assert.Equal(0, client.String(0, 1, 3, P(0, 0), R(0, 0, 100, 100), P(0, 0), "\u00c8"));
        client.Flush();
        Assert.NotEmpty(writes);
    }

    [Fact]
    public void Memory_clip_lines_bounds_and_putpx_null()
    {
        var t = Draw9MemoryTarget.Create(8, 8);
        Alloc(t, 1, 8, 8, 0, clip: R(2, 2, 5, 5));
        Alloc(t, 2, 1, 1, 0xFFFFFFFFu);
        Assert.Equal(0, t.Line(1, P(0, 2), P(7, 2), 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        Assert.Equal(0u, t.Pixel(1, 1, 2));
        Assert.Equal(0xFFFFFFFFu, t.Pixel(1, 2, 2));
        Assert.Equal(0xFFFFFFFFu, t.Pixel(1, 4, 2));
        Assert.Equal(0u, t.Pixel(1, 5, 2));
        Assert.Equal(0, t.Line(1, P(3, 0), P(3, 7), 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        Assert.Equal(0u, t.Pixel(1, 3, 1));
        Assert.Equal(0xFFFFFFFFu, t.Pixel(1, 3, 2));
        Assert.Equal(0xFFFFFFFFu, t.Pixel(1, 3, 4));
        Assert.Equal(0u, t.Pixel(1, 3, 5));

        // Lines crossing all four image edges call PutPx with out-of-image coordinates.
        var t2 = Draw9MemoryTarget.Create(8, 8);
        Alloc(t2, 1, 8, 8);
        Alloc(t2, 2, 1, 1, 0xFFFFFFFFu);
        Assert.Equal(0, t2.Line(1, P(-2, 1), P(2, 1), 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        Assert.Equal(0xFFFFFFFFu, t2.Pixel(1, 0, 1));
        Assert.Equal(0xFFFFFFFFu, t2.Pixel(1, 2, 1));
        Assert.Equal(0, t2.Line(1, P(5, 3), P(10, 3), 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        Assert.Equal(0xFFFFFFFFu, t2.Pixel(1, 7, 3));
        Assert.Equal(0u, t2.Pixel(1, 0, 4));
        Assert.Equal(0, t2.Line(1, P(2, -2), P(2, 1), 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        Assert.Equal(0xFFFFFFFFu, t2.Pixel(1, 2, 0));
        Assert.Equal(0, t2.Line(1, P(4, 5), P(4, 10), 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        Assert.Equal(0xFFFFFFFFu, t2.Pixel(1, 4, 7));
        Assert.Equal(0u, t2.Pixel(1, 0, 0));

        var wideClip = Draw9MemoryTarget.Create(6, 6);
        Alloc(wideClip, 1, 4, 4, 0, clip: R(-5, -5, 10, 10));
        Alloc(wideClip, 2, 1, 1, 0xFFFFFFFFu);
        Assert.Equal(0, wideClip.Line(1, P(-2, 1), P(2, 1), 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        Assert.Equal(0xFFFFFFFFu, wideClip.Pixel(1, 0, 1));
        Assert.Equal(0u, wideClip.Pixel(1, 0, 0));
        Assert.Equal(0, wideClip.Line(1, P(3, 1), P(9, 1), 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        Assert.Equal(0xFFFFFFFFu, wideClip.Pixel(1, 3, 1));
        Assert.Equal(0, wideClip.Line(1, P(1, -2), P(1, 2), 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        Assert.Equal(0xFFFFFFFFu, wideClip.Pixel(1, 1, 0));
        Assert.Equal(0, wideClip.Line(1, P(2, 3), P(2, 9), 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        Assert.Equal(0xFFFFFFFFu, wideClip.Pixel(1, 2, 3));
        Assert.Equal(0, wideClip.Line(1, P(4, 3), P(4, 9), 0, 0, 0, 2, P(0, 0), Draw9Op.S));

        var clipY = Draw9MemoryTarget.Create(6, 6);
        Alloc(clipY, 1, 4, 4, 0, clip: R(0, 2, 4, 2));
        Alloc(clipY, 2, 1, 1, 0xFFFFFFFFu);
        Assert.Equal(0, clipY.Draw(1, 2, 0, R(0, 0, 4, 4), P(0, 0), P(0, 0), Draw9Op.S));
        Assert.Equal(0xFFFFFFFFu, clipY.Pixel(1, 0, 0));

        var putPx = typeof(Draw9MemoryTarget).GetMethod("PutPx",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        putPx.Invoke(null, new object?[] { null, 0, 0, 1u, 255, Draw9Op.SoverD });
    }

    [Fact]
    public void Memory_write_read_bad_rects_with_matching_lengths()
    {
        var t = Draw9MemoryTarget.Create(4, 4);
        Alloc(t, 1, 4, 4);
        var rects = new[] { R(-1, 0, 1, 1), R(0, -1, 1, 1), R(0, 0, 5, 1), R(0, 0, 1, 5) };
        foreach (var bad in rects)
        {
            int len = Math.Max(0, (bad.MaxX - bad.MinX) * (bad.MaxY - bad.MinY) * 4);
            Assert.Equal(-1, t.ImageWrite(1, bad, new byte[len]));
            Assert.Equal(-1, t.ImageRead(1, bad, new byte[len]));
        }
    }

    [Fact]
    public void Memory_self_copy_mask_coords_and_solid_operations()
    {
        var t = Draw9MemoryTarget.Create(6, 4);
        Alloc(t, 1, 5, 3);
        var pixels = new uint[15];
        for (int y = 0; y < 3; y++)
            for (int x = 0; x < 5; x++)
                pixels[y * 5 + x] = (uint)(0x10000000 * (x + 1) + 0x01000000 * (y + 1) + 0xFF);
        WritePixels(t, 1, 5, 3, pixels);
        Assert.Equal(0, t.Draw(1, 1, 0, R(1, 0, 4, 2), P(1, 1), P(0, 0), Draw9Op.S));
        // Rows 0..1 get source rows 1..2 columns 1..3.
        Assert.Equal(pixels[1 * 5 + 1], t.Pixel(1, 1, 0));
        Assert.Equal(pixels[1 * 5 + 3], t.Pixel(1, 3, 0));
        Assert.Equal(pixels[2 * 5 + 1], t.Pixel(1, 1, 1));
        Assert.Equal(pixels[2 * 5 + 3], t.Pixel(1, 3, 1));
        var tmin = Draw9MemoryTarget.Create(6, 5);
        Alloc(tmin, 1, 5, 4);
        var p20 = new uint[20];
        for (int y = 0; y < 4; y++)
            for (int x = 0; x < 5; x++)
                p20[y * 5 + x] = (uint)(0x01000000 * (x + 1) + 0x10000000 * (y + 1) + 0xFF);
        WritePixels(tmin, 1, 5, 4, p20);
        Assert.Equal(0, tmin.Draw(1, 1, 0, R(1, 1, 4, 3), P(1, 0), P(0, 0), Draw9Op.S));
        Assert.Equal(p20[0 * 5 + 1], tmin.Pixel(1, 1, 1));
        Assert.Equal(p20[1 * 5 + 1], tmin.Pixel(1, 1, 2));
        Assert.Equal(p20[1 * 5 + 3], tmin.Pixel(1, 3, 2));

        // Mask coordinates start at mp + (x-minx, y-miny).
        var mt = Draw9MemoryTarget.Create(6, 6);
        Alloc(mt, 1, 6, 6);
        Alloc(mt, 2, 1, 1, 0xFFFFFFFFu);
        Alloc(mt, 3, 4, 4);
        var mask = new uint[16];
        mask[1 * 4 + 1] = 0xFF0000FFu;
        mask[2 * 4 + 2] = 0xFF0000FFu;
        mask[1 * 4 + 0] = 0xFF0000FFu;
        mask[0 * 4 + 1] = 0xFF0000FFu;
        mask[2 * 4 + 3] = 0xFF0000FFu;
        mask[3 * 4 + 2] = 0xFF0000FFu;
        WritePixels(mt, 3, 4, 4, mask);
        Assert.Equal(0, mt.Draw(1, 2, 3, R(1, 1, 3, 3), P(0, 0), P(1, 1), Draw9Op.S));
        Assert.Equal(0xFFFFFFFFu, mt.Pixel(1, 1, 1));
        Assert.Equal(0u, mt.Pixel(1, 2, 1));
        Assert.Equal(0u, mt.Pixel(1, 1, 2));
        Assert.Equal(0xFFFFFFFFu, mt.Pixel(1, 2, 2));

        // Transparent solid source leaves destination; Clear still clears.
        var st = Draw9MemoryTarget.Create(4, 4);
        Alloc(st, 1, 4, 4, 0x112233FFu);
        Alloc(st, 2, 1, 1, 0x00000000u);
        Assert.Equal(0, st.Draw(1, 2, 0, R(0, 0, 2, 2), P(0, 0), P(0, 0), Draw9Op.S));
        Assert.Equal(0x112233FFu, st.Pixel(1, 0, 0));
        Alloc(st, 3, 1, 1, 0x12345600u);
        Assert.Equal(0, st.Draw(1, 3, 0, R(0, 0, 2, 2), P(0, 0), P(0, 0), Draw9Op.S));
        Assert.Equal(0x112233FFu, st.Pixel(1, 0, 0));
        Assert.Equal(0, st.Draw(1, 2, 0, R(0, 0, 2, 2), P(0, 0), P(0, 0), Draw9Op.Clear));
        Assert.Equal(0u, st.Pixel(1, 0, 0));
    }

    [Fact]
    public void Memory_line_slopes_and_putpx_null_and_ellipse_edges()
    {
        static Draw9MemoryTarget LineTarget(out uint dst, out uint src)
        {
            var t = Draw9MemoryTarget.Create(12, 12);
            Alloc(t, 1, 12, 12);
            Alloc(t, 2, 1, 1, 0xFFFFFFFFu);
            dst = 1;
            src = 2;
            return t;
        }

        var t = LineTarget(out var dst, out var src);
        Assert.Equal(0, t.Line(dst, P(0, 0), P(1, 2), 0, 0, 0, src, P(0, 0), Draw9Op.S));
        Assert.Equal(0xFFFFFFFFu, t.Pixel(dst, 0, 0));
        Assert.Equal(0xFFFFFFFFu, t.Pixel(dst, 0, 1));
        Assert.Equal(0xFFFFFFFFu, t.Pixel(dst, 1, 2));
        Assert.Equal(0u, t.Pixel(dst, 1, 0));

        var t2 = LineTarget(out dst, out src);
        Assert.Equal(0, t2.Line(dst, P(0, 0), P(2, 1), 0, 0, 0, src, P(0, 0), Draw9Op.S));
        Assert.Equal(0xFFFFFFFFu, t2.Pixel(dst, 0, 0));
        Assert.Equal(0xFFFFFFFFu, t2.Pixel(dst, 1, 0));
        Assert.Equal(0xFFFFFFFFu, t2.Pixel(dst, 2, 1));

        var t3 = LineTarget(out dst, out src);
        Assert.Equal(0, t3.Line(dst, P(0, 0), P(2, 2), 0, 0, 0, src, P(0, 0), Draw9Op.S));
        Assert.Equal(0xFFFFFFFFu, t3.Pixel(dst, 0, 0));
        Assert.Equal(0xFFFFFFFFu, t3.Pixel(dst, 1, 1));
        Assert.Equal(0xFFFFFFFFu, t3.Pixel(dst, 2, 2));
        Assert.Equal(0u, t3.Pixel(dst, 1, 0));

        var zeroE = Draw9MemoryTarget.Create(12, 12);
        Alloc(zeroE, 1, 12, 12);
        Alloc(zeroE, 2, 1, 1, 0xFFFFFFFFu);
        Assert.Equal(0, zeroE.Ellipse(1, 2, P(6, 6), 0, 4, 0, P(0, 0), 0, 0, Draw9Op.S));
        Assert.Equal(0, zeroE.Ellipse(1, 2, P(6, 6), 4, 0, 0, P(0, 0), 0, 0, Draw9Op.S));
        Assert.Equal(0u, zeroE.Pixel(1, 6, 6));
        Assert.Equal(0u, zeroE.Pixel(1, 6, 2));

        var et = Draw9MemoryTarget.Create(16, 16);
        Alloc(et, 1, 16, 16);
        Alloc(et, 2, 1, 1, 0xFFFFFFFFu);
        Assert.Equal(0, et.Ellipse(1, 2, P(8, 8), 6, 3, 0, P(0, 0), 0, 0, Draw9Op.S));
        Assert.Equal(0xFFFFFFFFu, et.Pixel(1, 8, 8));
        Assert.Equal(0xFFFFFFFFu, et.Pixel(1, 14, 8));
        Assert.Equal(0xFFFFFFFFu, et.Pixel(1, 2, 8));
        Assert.Equal(0xFFFFFFFFu, et.Pixel(1, 8, 11));
        Assert.Equal(0xFFFFFFFFu, et.Pixel(1, 8, 5));
        Assert.Equal(0u, et.Pixel(1, 13, 10));
        Assert.Equal(0u, et.Pixel(1, 10, 12));

        var thick = Draw9MemoryTarget.Create(16, 16);
        Alloc(thick, 1, 16, 16);
        Alloc(thick, 2, 1, 1, 0xFFFFFFFFu);
        Assert.Equal(0, thick.Ellipse(1, 2, P(8, 8), 5, 5, 2, P(0, 0), 0, 0, Draw9Op.S));
        Assert.Equal(0u, thick.Pixel(1, 8, 8));
        Assert.Equal(0u, thick.Pixel(1, 11, 8));
        Assert.Equal(0xFFFFFFFFu, thick.Pixel(1, 12, 8));
        Assert.Equal(0xFFFFFFFFu, thick.Pixel(1, 8, 3));

        var filledThick = Draw9MemoryTarget.Create(16, 16);
        Alloc(filledThick, 1, 16, 16);
        Alloc(filledThick, 2, 1, 1, 0xFFFFFFFFu);
        Assert.Equal(0, filledThick.Ellipse(1, 2, P(8, 8), 3, 3, 5, P(0, 0), 0, 0, Draw9Op.S));
        Assert.Equal(0xFFFFFFFFu, filledThick.Pixel(1, 8, 8));

        // thick == a or thick == b still fills the center; thick > radius too.
        var innerOne = Draw9MemoryTarget.Create(16, 16);
        Alloc(innerOne, 1, 16, 16);
        Alloc(innerOne, 2, 1, 1, 0xFFFFFFFFu);
        Assert.Equal(0, innerOne.Ellipse(1, 2, P(8, 8), 4, 4, 3, P(0, 0), 0, 0, Draw9Op.S));
        Assert.Equal(0u, innerOne.Pixel(1, 8, 8));
        foreach (var (ea, eb, thk) in new[] { (3u, 5u, 3u), (5u, 3u, 3u), (3u, 5u, 5u), (3u, 3u, 5u) })
        {
            var tz = Draw9MemoryTarget.Create(16, 16);
            Alloc(tz, 1, 16, 16);
            Alloc(tz, 2, 1, 1, 0xFFFFFFFFu);
            Assert.Equal(0, tz.Ellipse(1, 2, P(8, 8), ea, eb, thk, P(0, 0), 0, 0, Draw9Op.S));
            Assert.Equal(0xFFFFFFFFu, tz.Pixel(1, 8, 8));
        }

        // Thick ellipse source sampling uses sp + target coordinates.
        var thickPat = Draw9MemoryTarget.Create(12, 12);
        Alloc(thickPat, 1, 12, 12);
        Alloc(thickPat, 2, 8, 8);
        var px2 = new uint[64];
        for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++)
                px2[y * 8 + x] = ((uint)(x + 1) << 16) | ((uint)(y + 1) << 8) | 0xFFu;
        WritePixels(thickPat, 2, 8, 8, px2);
        Assert.Equal(0, thickPat.Ellipse(1, 2, P(3, 3), 4, 4, 2, P(1, 1), 0, 0, Draw9Op.S));
        Assert.Equal(px2[4 * 8 + 7], thickPat.Pixel(1, 6, 3));

        // Ellipse source sampling uses sp + target coordinates.
        var pat = Draw9MemoryTarget.Create(12, 12);
        Alloc(pat, 1, 12, 12);
        Alloc(pat, 2, 8, 8);
        var px = new uint[64];
        for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++)
                px[y * 8 + x] = ((uint)(x + 1) << 16) | ((uint)(y + 1) << 8) | 0xFFu;
        WritePixels(pat, 2, 8, 8, px);
        Assert.Equal(0, pat.Ellipse(1, 2, P(4, 4), 2, 2, 0, P(1, 1), 0, 0, Draw9Op.S));
        Assert.Equal(px[5 * 8 + 5], pat.Pixel(1, 4, 4));
        Assert.Equal(px[5 * 8 + 3], pat.Pixel(1, 2, 4));
    }

    [Fact]
    public void Memory_fillpoly_star_evenodd_and_clipping()
    {
        var pts = new[] { P(4, 1), P(6, 9), P(1, 4), P(10, 4), P(3, 9) };
        var t = Draw9MemoryTarget.Create(12, 12);
        Alloc(t, 1, 12, 12);
        Alloc(t, 2, 1, 1, 0xFFFFFFFFu);
        Assert.Equal(0, t.FillPoly(1, pts, 1, 2, P(0, 0), Draw9Op.S));
        Assert.Equal(0xFFFFFFFFu, t.Pixel(1, 4, 4));
        Assert.Equal(0u, t.Pixel(1, 3, 4));
        Assert.Equal(0xFFFFFFFFu, t.Pixel(1, 5, 5));
        Assert.Equal(0u, t.Pixel(1, 3, 5));
        Assert.Equal(0u, t.Pixel(1, 4, 7));
        Assert.Equal(0xFFFFFFFFu, t.Pixel(1, 5, 7));

        var t0 = Draw9MemoryTarget.Create(12, 12);
        Alloc(t0, 1, 12, 12);
        Alloc(t0, 2, 1, 1, 0xFFFFFFFFu);
        Assert.Equal(0, t0.FillPoly(1, pts, 0, 2, P(0, 0), Draw9Op.S));
        Assert.Equal(0xFFFFFFFFu, t0.Pixel(1, 3, 4));
        Assert.Equal(0xFFFFFFFFu, t0.Pixel(1, 9, 4));
        Assert.Equal(0xFFFFFFFFu, t0.Pixel(1, 3, 5));
        Assert.Equal(0xFFFFFFFFu, t0.Pixel(1, 4, 7));

        // Concave U-shape: an internal span with winding count zero must stay empty.
        var u = Draw9MemoryTarget.Create(10, 10);
        Alloc(u, 1, 10, 10);
        Alloc(u, 2, 1, 1, 0xFFFFFFFFu);
        var uShape = new[] { P(1, 1), P(8, 1), P(8, 8), P(6, 8), P(6, 4), P(3, 4), P(3, 8), P(1, 8) };
        Assert.Equal(0, u.FillPoly(1, uShape, 0, 2, P(0, 0), Draw9Op.S));
        Assert.Equal(0xFFFFFFFFu, u.Pixel(1, 2, 6));
        Assert.Equal(0u, u.Pixel(1, 4, 6));
        Assert.Equal(0xFFFFFFFFu, u.Pixel(1, 7, 6));

        // Span end x1 is exclusive.
        var tri = Draw9MemoryTarget.Create(10, 10);
        Alloc(tri, 1, 10, 10);
        Alloc(tri, 2, 1, 1, 0xFFFFFFFFu);
        Assert.Equal(0, tri.FillPoly(1, new[] { P(1, 1), P(6, 1), P(1, 6) }, 1, 2, P(0, 0), Draw9Op.S));
        Assert.Equal(0xFFFFFFFFu, tri.Pixel(1, 4, 2));
        Assert.Equal(0u, tri.Pixel(1, 5, 2));
    }

    [Fact]
    public void Memory_font_growth_bounds_and_pixel_helpers()
    {
        var t = Draw9MemoryTarget.Create(32, 32);
        Alloc(t, 1, 8, 8, 0);
        Alloc(t, 2, 4, 4, 0);
        var white = Enumerable.Repeat(0xFFFFFFFFu, 16).ToArray();
        WritePixels(t, 2, 4, 4, white);

        // 4096 is allowed; 4097 is not.
        Assert.Equal(0, t.FontInit(3, 4096, 5));
        Assert.Equal(-1, t.FontInit(3, 4097, 5));
        Assert.Equal(-1, t.FontChar(3, 2, -1, R(0, 0, 1, 1), P(0, 0), 0, 1));
        Assert.Equal(-1, t.FontChar(3, 2, 4096, R(0, 0, 1, 1), P(0, 0), 0, 1));
        Assert.Equal(0, t.FontChar(3, 2, 3, R(2, 2, 1, 1), P(0, 0), 0, 1));
        Assert.Equal(0, t.FontChar(3, 2, 3, R(0, 0, 1, 1), P(0, 1), 0, 1));

        // Growing a glyph table on index == NChars preserves previous glyphs.
        var grow = Draw9MemoryTarget.Create(32, 32);
        Alloc(grow, 1, 8, 8, 0);
        Alloc(grow, 2, 4, 4, 0);
        WritePixels(grow, 2, 4, 4, white);
        Assert.Equal(0, grow.FontInit(4, 2, 5));
        Assert.Equal(0, grow.FontChar(4, 2, 0, R(0, 0, 25, 2), P(0, 0), 0, 2));
        Assert.Equal(0, grow.FontChar(4, 2, 2, R(2, 0, 4, 2), P(0, 0), 0, 2));
        Assert.Equal(0, grow.String(1, 0, 4, P(2, 10), R(0, 0, 8, 8), P(0, 0), new ushort[] { 2 }, 0, P(0, 0)));
        Assert.Equal(0xFFFFFFFFu, grow.Pixel(1, 2, 5));
        Assert.Equal(0, grow.String(1, 0, 4, P(2, 5), R(0, 0, 8, 8), P(0, 0), new ushort[] { 0 }, 0, P(0, 0)));
        Assert.Equal(0xFFFFFFFFu, grow.Pixel(1, 2, 5));

        // Adjacent glyphs: loops stop at MaxX/MaxY and do not overwrite neighbours.
        var adj = Draw9MemoryTarget.Create(32, 32);
        Alloc(adj, 1, 8, 8, 0);
        Alloc(adj, 2, 4, 4);
        Alloc(adj, 3, 4, 4);
        Alloc(adj, 4, 4, 4);
        var red4 = new uint[16]; var green4 = new uint[16]; var blue4 = new uint[16];
        for (int y = 0; y < 4; y++)
            for (int x = 0; x < 4; x++)
            {
                if (x < 2 && y < 2) red4[y * 4 + x] = 0xFF0000FFu;
                if (x < 2 && y >= 2) green4[y * 4 + x] = 0x00FF00FFu;
                if (x >= 2 && y < 2) blue4[y * 4 + x] = 0x0000FFFFu;
            }
        WritePixels(adj, 2, 4, 4, red4);
        WritePixels(adj, 3, 4, 4, green4);
        WritePixels(adj, 4, 4, 4, blue4);
        Assert.Equal(0, adj.FontInit(5, 95, 5));
        Assert.Equal(0, adj.FontChar(5, 2, 0, R(0, 0, 2, 2), P(0, 0), 0, 2));
        Assert.Equal(0, adj.FontChar(5, 3, 1, R(0, 2, 2, 4), P(0, 0), 0, 2));
        Assert.Equal(0, adj.FontChar(5, 4, 2, R(2, 0, 4, 2), P(0, 0), 0, 2));
        // Force glyph 0 to overwrite after glyphs 1 and 2.
        Assert.Equal(0, adj.FontChar(5, 2, 0, R(0, 0, 2, 2), P(0, 0), 0, 2));
        Assert.Equal(0, adj.String(1, 0, 5, P(0, 10), R(0, 0, 8, 8), P(0, 0), new ushort[] { 1 }, 0, P(0, 0)));
        Assert.Equal(0x00FF00FFu, adj.Pixel(1, 0, 7));
        Assert.Equal(0x00FF00FFu, adj.Pixel(1, 1, 7));
        var adj2 = Draw9MemoryTarget.Create(32, 32);
        Alloc(adj2, 1, 12, 12, 0);
        Alloc(adj2, 2, 6, 6);
        Alloc(adj2, 3, 6, 6);
        Alloc(adj2, 4, 6, 6);
        var red6 = new uint[36]; var green6 = new uint[36]; var blue6 = new uint[36];
        for (int y = 0; y < 6; y++)
            for (int x = 0; x < 6; x++)
            {
                if (x < 2 && y < 2) red6[y * 6 + x] = 0xFF0000FFu;
                if (x < 2 && y >= 2) green6[y * 6 + x] = 0x00FF00FFu;
                if (x >= 2 && y < 2) blue6[y * 6 + x] = 0x0000FFFFu;
                if (x < 2 && y >= 4) blue6[y * 6 + x] = 0x0000FFFFu;
                if (x >= 4 && y < 2) green6[y * 6 + x] = 0x00FF00FFu;
            }
        WritePixels(adj2, 2, 6, 6, red6);
        WritePixels(adj2, 3, 6, 6, green6);
        WritePixels(adj2, 4, 6, 6, blue6);
        Assert.Equal(0, adj2.FontInit(5, 95, 5));
        Assert.Equal(0, adj2.FontChar(5, 2, 0, R(0, 0, 2, 2), P(0, 0), 0, 2));
        Assert.Equal(0, adj2.FontChar(5, 3, 1, R(0, 2, 2, 4), P(0, 0), 0, 2));
        Assert.Equal(0, adj2.FontChar(5, 4, 2, R(2, 0, 4, 2), P(0, 0), 0, 2));
        Assert.Equal(0, adj2.FontChar(5, 4, 3, R(4, 0, 6, 2), P(0, 0), 0, 2));
        Assert.Equal(0, adj2.FontChar(5, 4, 4, R(0, 4, 2, 6), P(0, 0), 0, 2));
        Assert.Equal(0, adj2.FontChar(5, 2, 0, R(0, 0, 2, 2), P(0, 0), 0, 2));
        Assert.Equal(0, adj2.String(1, 0, 5, P(0, 10), R(0, 0, 12, 12), P(0, 0), new ushort[] { 1, 2 }, 0, P(0, 0)));
        Assert.Equal(0x00FF00FFu, adj2.Pixel(1, 0, 7));
        Assert.Equal(0x0000FFFFu, adj2.Pixel(1, 2, 5));
        Assert.Equal(0u, adj2.Pixel(1, 2, 7));
        Assert.Equal(0u, adj2.Pixel(1, 4, 5));
        Assert.Equal(0u, adj2.Pixel(1, 5, 5));
        Assert.Equal(0u, adj2.Pixel(1, 0, 9));

        // Growing the font atlas preserves old pixels; one-axis growth also works.
        var oldGlyph = Draw9MemoryTarget.Create(64, 64);
        Alloc(oldGlyph, 1, 64, 64, 0);
        Alloc(oldGlyph, 2, 4, 4, 0);
        WritePixels(oldGlyph, 2, 4, 4, white);
        Assert.Equal(0, oldGlyph.FontInit(6, 95, 5));
        Assert.Equal(0, oldGlyph.FontChar(6, 2, 0, R(0, 0, 2, 2), P(0, 0), 0, 2));
        // Only width grows beyond 1536.
        Assert.Equal(0, oldGlyph.FontChar(6, 2, 1, R(1534, 0, 1537, 2), P(1, 0), 0, 2));
        Assert.Equal(0, oldGlyph.String(1, 0, 6, P(5, 35), R(0, 0, 64, 64), P(0, 0), new ushort[] { 0 }, 0, P(0, 0)));
        Assert.Equal(0xFFFFFFFFu, oldGlyph.Pixel(1, 5, 30));
        Assert.Equal(0xFFFFFFFFu, oldGlyph.Pixel(1, 6, 31));
        Assert.Equal(0u, oldGlyph.Pixel(1, 7, 30));

        // Width-only growth glyph is actually visible in the grown atlas.
        Assert.Equal(0, oldGlyph.String(1, 0, 6, P(5, 35), R(0, 0, 64, 64), P(0, 0), new ushort[] { 1 }, 0, P(0, 0)));
        Assert.Equal(0xFFFFFFFFu, oldGlyph.Pixel(1, 5, 30));
        Assert.Equal(0xFFFFFFFFu, oldGlyph.Pixel(1, 7, 30));
        // Height-only growth glyph.
        Alloc(oldGlyph, 7, 4, 4, 0);
        WritePixels(oldGlyph, 7, 4, 4, white);
        Assert.Equal(0, oldGlyph.FontChar(6, 7, 2, R(0, 30, 2, 33), P(1, 1), 0, 2));
        Assert.Equal(0, oldGlyph.String(1, 0, 6, P(5, 35), R(0, 0, 64, 64), P(0, 0), new ushort[] { 2 }, 0, P(0, 0)));
        Assert.Equal(0xFFFFFFFFu, oldGlyph.Pixel(1, 5, 60));
        Assert.Equal(0xFFFFFFFFu, oldGlyph.Pixel(1, 6, 62));

        // Copying rows on growth preserves a glyph away from row zero.
        var rowGlyph = Draw9MemoryTarget.Create(64, 64);
        Alloc(rowGlyph, 1, 64, 64, 0);
        Alloc(rowGlyph, 2, 4, 4, 0);
        WritePixels(rowGlyph, 2, 4, 4, white);
        Assert.Equal(0, rowGlyph.FontInit(8, 95, 5));
        Assert.Equal(0, rowGlyph.FontChar(8, 2, 0, R(0, 5, 2, 7), P(0, 1), 0, 2));
        Assert.Equal(0, rowGlyph.FontChar(8, 2, 1, R(1534, 0, 1537, 2), P(1, 0), 0, 2));
        Assert.Equal(0, rowGlyph.String(1, 0, 8, P(5, 35), R(0, 0, 64, 64), P(0, 0), new ushort[] { 0 }, 0, P(0, 0)));
        Assert.Equal(0xFFFFFFFFu, rowGlyph.Pixel(1, 5, 35));
        Assert.Equal(0xFFFFFFFFu, rowGlyph.Pixel(1, 6, 36));

        // One-axis inverted FontChar rect returns 0 without storing a glyph.
        var badRect = Draw9MemoryTarget.Create(16, 8);
        Alloc(badRect, 1, 8, 8, 0);
        Alloc(badRect, 2, 4, 4, 0);
        WritePixels(badRect, 2, 4, 4, white);
        Assert.Equal(0, badRect.FontInit(9, 10, 5));
        Assert.Equal(0, badRect.FontChar(9, 2, 0, R(2, 2, 1, 3), P(0, 0), 0, 5));
        Assert.Equal(0, badRect.FontChar(9, 2, 1, R(0, 0, 2, 2), P(0, 0), 0, 2));
        Assert.Equal(0, badRect.String(1, 0, 9, P(0, 10), R(0, 0, 8, 8), P(0, 0),
            new ushort[] { 0, 1 }, 0, P(0, 0)));
        Assert.Equal(0xFFFFFFFFu, badRect.Pixel(1, 0, 5));
        Assert.Equal(0u, badRect.Pixel(1, 5, 5));
        Assert.Equal(0, t.FontChar(3, 2, 3, R(2, 2, 1, 3), P(0, 0), 0, 1));
        Assert.Equal(0, t.FontChar(3, 2, 3, R(2, 2, 3, 1), P(0, 0), 0, 1));
    }

    [Fact]
    public void Memory_font_reflection_boundaries_and_sgr()
    {
        var t = Draw9MemoryTarget.Create(64, 64);
        Alloc(t, 1, 32, 32, 0);
        Alloc(t, 2, 4, 4, 0);
        WritePixels(t, 2, 4, 4, Enumerable.Repeat(0x804020FFu, 16).ToArray());
        Assert.Equal(0, t.FontInit(3, 4, 5));
        Assert.Equal(0, t.FontChar(3, 2, 0, R(0, 0, 2, 2), P(0, 0), 0, 2));

        var fonts = (System.Collections.IDictionary)typeof(Draw9MemoryTarget)
            .GetField("_fonts", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(t)!;
        object font = fonts[3u]!;
        var fontType = font.GetType();
        var pixel = typeof(Draw9MemoryTarget).GetMethod("FontPixel",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        uint Get(int x, int y) => (uint)pixel.Invoke(null, new[] { font, x, y })!;
        Assert.Equal(0x804020FFu, Get(0, 0));
        Assert.Equal(0u, Get(-1, 0));
        Assert.Equal(0u, Get(0, -1));
        Assert.Equal(0u, Get(1536, 0));
        Assert.Equal(0u, Get(0, 32));
        Assert.Equal(0u, Get(1535, 31));

        var put = typeof(Draw9MemoryTarget).GetMethod("FontPut",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        put.Invoke(null, new object[] { font, 1, 1, 0x11223344u });
        Assert.Equal(0x11223344u, Get(1, 1));
        put.Invoke(null, new object[] { font, -1, 1, 0x99999999u });
        put.Invoke(null, new object[] { font, 1, -1, 0x99999999u });
        put.Invoke(null, new object[] { font, 1536, 0, 0x99999999u });
        put.Invoke(null, new object[] { font, 0, 32, 0x99999999u });
        Assert.Equal(0u, Get(1536, 0));
        Assert.Equal(0x804020FFu, Get(0, 1));

        // Non-zero glyph origin in font atlas vs p=(0,0) source-cell dialect.
        var src = Draw9MemoryTarget.Create(16, 16);
        Alloc(src, 1, 16, 16, 0);
        Alloc(src, 2, 4, 4, 0);
        var pattern = new[]
        {
            0x010101FFu, 0x020202FFu, 0x030303FFu, 0x040404FFu,
            0x111111FFu, 0x121212FFu, 0x131313FFu, 0x141414FFu,
            0x212121FFu, 0x222222FFu, 0x232323FFu, 0x242424FFu,
            0x313131FFu, 0x323232FFu, 0x333333FFu, 0x343434FFu,
        };
        WritePixels(src, 2, 4, 4, pattern);
        Assert.Equal(0, src.FontInit(3, 10, 5));
        // p=(0,0): cell coordinates map to source coordinates x,y directly.
        Assert.Equal(0, src.FontChar(3, 2, 0, R(2, 2, 4, 4), P(0, 0), 0, 2));
        Assert.Equal(0, src.String(1, 0, 3, P(2, 10), R(0, 0, 16, 16), P(0, 0), new ushort[] { 0 }, 0, P(0, 0)));
        // glyph cell (2,2)-(4,4) sampled source (2,2).. = 0x232323FF at top-left.
        Assert.Equal(0x232323FFu, src.Pixel(1, 2, 7));
        // p.X != 0, p.Y == 0 is not the source-cell dialect.
        Assert.Equal(0, src.FontInit(4, 10, 5));
        Assert.Equal(0, src.FontChar(4, 2, 0, R(0, 0, 2, 2), P(1, 0), 0, 2));
        Assert.Equal(0, src.String(1, 0, 4, P(2, 10), R(0, 0, 16, 16), P(0, 0), new ushort[] { 0 }, 0, P(0, 0)));
        // sampled source x=1..2,y=0..1
        Assert.Equal(0x020202FFu, src.Pixel(1, 2, 5));

        // Non-solid source sampling with a non-zero glyph MinY and sp.Y.
        Assert.Equal(0, src.FontInit(9, 20, 5));
        Assert.Equal(0, src.FontChar(9, 2, 0, R(0, 2, 2, 4), P(1, 0), 0, 2));
        Assert.Equal(0, src.String(1, 2, 9, P(2, 12), R(0, 0, 16, 16), P(1, 0),
            new ushort[] { 0 }, 0, P(0, 0)));
        // glyph cells at atlas x0..1,y2..3 from source x1..2,y0..1;
        // target x=2..3,y=9..10; glyph rect MinY=2; sp=(1,0) ->
        // sample src(sp.X+left+gx, sp.Y+MinY+gy) = src(1+gx, 2+gy)
        Assert.Equal(pattern[2 * 4 + 1], src.Pixel(1, 2, 9));
        Assert.Equal(pattern[3 * 4 + 2], src.Pixel(1, 3, 10));

        // Background glyph loops stop at gw/gh; adjacent pixels stay transparent.
        var bgOut = Draw9MemoryTarget.Create(16, 8);
        Alloc(bgOut, 1, 8, 8, 0);
        Alloc(bgOut, 2, 1, 1, 0xFFFFFFFFu);
        Alloc(bgOut, 3, 4, 4, 0);
        WritePixels(bgOut, 3, 4, 4, new[]
        {
            0x010101FFu, 0x010101FFu, 0x010101FFu, 0x010101FFu,
            0x020202FFu, 0x020202FFu, 0x020202FFu, 0x020202FFu,
            0x030303FFu, 0x030303FFu, 0x030303FFu, 0x030303FFu,
            0x040404FFu, 0x040404FFu, 0x040404FFu, 0x040404FFu,
        });
        Alloc(bgOut, 4, 4, 4, 0);
        WritePixels(bgOut, 4, 4, 4, Enumerable.Repeat(0xFFFFFFFFu, 16).ToArray());
        Assert.Equal(0, bgOut.FontInit(5, 10, 5));
        Assert.Equal(0, bgOut.FontChar(5, 3, 0, R(0, 0, 2, 2), P(0, 0), 0, 2));
        Assert.Equal(0, bgOut.String(1, 2, 5, P(1, 10), R(0, 0, 8, 8), P(0, 0),
            new ushort[] { 0 }, 4, P(1, 1)));
        Assert.Equal(0u, bgOut.Pixel(1, 3, 5));
        Assert.Equal(0u, bgOut.Pixel(1, 1, 7));

        // bgid=0 does not use the screen as a background even when the screen is nonzero.
        var screen = Draw9MemoryTarget.Create(16, 16);
        // Paint the screen (image 0) white so an accidental screen background is visible.
        Assert.Equal(0, screen.ImageWrite(0, R(0, 0, 4, 4),
            Enumerable.Repeat((byte)0xFF, 64).ToArray()));
        Alloc(screen, 3, 2, 2, 0);
        var glyph = new[]
        {
            0xFFFFFFFFu, 0x00000000u,
            0x00000000u, 0x00000000u,
        };
        WritePixels(screen, 3, 2, 2, glyph);
        Assert.Equal(0, screen.FontInit(5, 10, 5));
        Assert.Equal(0, screen.FontChar(5, 3, 0, R(0, 0, 2, 2), P(0, 0), 0, 2));
        Alloc(screen, 1, 8, 8, 0);
        Assert.Equal(0, screen.String(1, 0, 5, P(0, 10), R(0, 0, 8, 8), P(0, 0), new ushort[] { 0 }, 0, P(0, 0)));
        Assert.Equal(0xFFFFFFFFu, screen.Pixel(1, 0, 5));
        Assert.Equal(0u, screen.Pixel(1, 1, 5));
        Assert.Equal(0u, screen.Pixel(1, 0, 6));

        // Invalid glyph with one zero dimension is skipped by StringBounds.
        Assert.Equal(0, screen.FontInit(6, 4, 5));
        Assert.Equal(0, screen.FontChar(6, 3, 0, R(0, 0, 2, 0), P(0, 0), 0, 2));
        Assert.Equal(0, screen.FontChar(6, 3, 1, R(0, 0, 0, 2), P(0, 0), 0, 2));
        Assert.Equal(0, screen.FontChar(6, 3, 2, R(0, 0, 2, 2), P(0, 0), 0, 2));
        Assert.Equal(0, screen.FontChar(6, 3, 3, R(1, 1, 3, 3), P(0, 0), 0, 2));
        var bounds = screen.StringBounds(6, P(1, 10), new ushort[] { 0, 1, 4, 2, 3 });
        Assert.Equal(R(5, 5, 9, 8), bounds);
    }
}
