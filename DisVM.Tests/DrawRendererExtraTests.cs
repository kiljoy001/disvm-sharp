using DisVM;
using DisVM.Draw;

namespace DisVM.Tests;

public sealed class DrawRendererExtraTests
{
    private static (DisHeap Heap, DisDisplay Display) Display(int w = 16, int h = 16)
    {
        var heap = new DisHeap(WordSize.Bits64);
        return (heap, heap.NewDisplay(w, h));
    }

    private static DisImage Image(DisDisplay d, int x0, int y0, int x1, int y1, DrawChans? chans = null,
        int repl = 0, uint fill = 0)
    {
        var img = d.NewImage(DRect.Rect(x0, y0, x1, y1), chans ?? DrawChans.RGBA32, repl, 0);
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
                img.SetRgba(x, y, fill);
        return img;
    }

    private static List<(int X, int Y)> Pixels(DisImage img)
    {
        var list = new List<(int, int)>();
        for (int y = img.R.Min.Y; y < img.R.Max.Y; y++)
            for (int x = img.R.Min.X; x < img.R.Max.X; x++)
                if (img.GetRgba(x, y) != 0) list.Add((x, y));
        return list;
    }

    [Fact]
    public void ApplyOp_handles_clear_source_full_alpha_zero_alpha_and_partial_over()
    {
        uint d = 0xff804020u;
        uint s = 0x80402010u;
        Assert.Equal(0u, DrawRenderer.ApplyOp(d, s, null, DrawOp.Clear));
        Assert.Equal(0x80402010u, DrawRenderer.ApplyOp(d, s, null, DrawOp.S));
        Assert.Equal(d, DrawRenderer.ApplyOp(d, 0x00010203u, null, DrawOp.SoverD));
        Assert.Equal(d, DrawRenderer.ApplyOp(d, 0x00010203u, 0x00000000u, DrawOp.SoverD));
        Assert.Equal(0xff123456u, DrawRenderer.ApplyOp(d, 0xff123456u, null, DrawOp.SoverD));
        Assert.Equal(0xff5f2f17u, DrawRenderer.ApplyOp(d, 0x80402010u, null, DrawOp.SoverD));
        Assert.Equal(0x80402010u, DrawRenderer.ApplyOp(0, 0x80402010u, null, DrawOp.SoverD));
        Assert.Equal(0xffffffffu, DrawRenderer.ApplyOp(d, 0xffffffffu, null, DrawOp.SoverD));
        // Matte alpha scales source alpha: 0x80 * 0x80 / 255 = 64.
        uint matte = 0x80402010u;
        uint sMatte = 0x80ffffffu;
        uint expectedS = (64u << 24) | 0x00ffffffu;
        Assert.Equal(expectedS, DrawRenderer.ApplyOp(d, sMatte, matte, DrawOp.S));
        uint expectedOver = 0xffc0a060u;
        // D full white-ish 0xff804020, S 0xffffffff scaled alpha 64:
        // oa=64+255*191/255=255; or=(255*64+128*255*191/255)/255=(16320+24448)/255=159? check formula below.
        uint ia = 255 - 64;
        uint oa = 64 + 255 * ia / 255;
        uint or_ = (255u * 64 + 0x80u * 255 * ia / 255) / oa;
        uint og = (255u * 64 + 0x40u * 255 * ia / 255) / oa;
        uint ob = (255u * 64 + 0x20u * 255 * ia / 255) / oa;
        expectedOver = (oa << 24) | (or_ << 16) | (og << 8) | ob;
        Assert.Equal(expectedOver, DrawRenderer.ApplyOp(d, sMatte, matte, DrawOp.SoverD));
    }

    [Fact]
    public void Draw_clips_offsets_source_and_matte_bounds_and_replicates()
    {
        var (_, d) = Display(8, 8);
        var dst = Image(d, 0, 0, 8, 8, fill: 0xff0000ffu);
        var src = Image(d, 2, 1, 4, 3); // 2x2 at non-zero min
        src.SetRgba(2, 1, 0xff112233u);
        src.SetRgba(3, 1, 0xff445566u);
        src.SetRgba(2, 2, 0xff778899u);
        src.SetRgba(3, 2, 0xffaabbccu);

        DrawRenderer.Draw(dst, DRect.Rect(1, 2, 4, 5), src, null, new DPoint(2, 1), DrawOp.S);
        Assert.Equal(0xff112233u, dst.GetRgba(1, 2));
        Assert.Equal(0xff445566u, dst.GetRgba(2, 2));
        Assert.Equal(0xff0000ffu, dst.GetRgba(3, 2)); // outside source
        Assert.Equal(0xff778899u, dst.GetRgba(1, 3));
        Assert.Equal(0xffaabbccu, dst.GetRgba(2, 3));
        Assert.Equal(0xff0000ffu, dst.GetRgba(1, 4)); // sy >= max

        // Empty intersections leave the destination untouched.
        DrawRenderer.Draw(dst, DRect.Rect(20, 0, 22, 2), src, null, new DPoint(2, 1), DrawOp.S);
        DrawRenderer.Draw(dst, DRect.Rect(0, 0, 0, 4), src, null, new DPoint(2, 1), DrawOp.S);
        DrawRenderer.Draw(dst, DRect.Rect(0, 0, 4, 0), src, null, new DPoint(2, 1), DrawOp.S);
        Assert.Equal(0xff0000ffu, dst.GetRgba(0, 0));

        // ClipR is intersected too.
        dst.ClipR = DRect.Rect(1, 1, 3, 3);
        var dst2 = Image(d, 0, 0, 4, 4, fill: 0xff0000ffu);
        dst2.ClipR = DRect.Rect(1, 1, 3, 3);
        var solid = Image(d, 0, 0, 4, 4, fill: 0xff123456u);
        DrawRenderer.Draw(dst2, DRect.Rect(0, 0, 4, 4), solid, null, new DPoint(0, 0), DrawOp.S);
        Assert.Equal(0xff123456u, dst2.GetRgba(1, 1));
        Assert.Equal(0xff123456u, dst2.GetRgba(2, 2));
        Assert.Equal(0xff0000ffu, dst2.GetRgba(0, 0)); // outside ClipR
        Assert.Equal(0xff0000ffu, dst2.GetRgba(3, 3));

        // Replication wraps negative offsets and positive offsets modulo source dimensions.
        var rep = Image(d, 1, 1, 3, 3, repl: 1);
        rep.SetRgba(1, 1, 0xff000001u);
        rep.SetRgba(2, 1, 0xff000002u);
        rep.SetRgba(1, 2, 0xff000003u);
        rep.SetRgba(2, 2, 0xff000004u);
        var rdest = Image(d, 0, 0, 4, 4, fill: 0xff000000u);
        DrawRenderer.Draw(rdest, DRect.Rect(0, 0, 4, 4), rep, null, new DPoint(0, 0), DrawOp.S);
        // sx/sy start at0, wrap to 2 (Mod(0-1,2)=1 -> min+1=2).
        Assert.Equal(0xff000004u, rdest.GetRgba(0, 0));
        Assert.Equal(0xff000003u, rdest.GetRgba(1, 0));
        Assert.Equal(0xff000002u, rdest.GetRgba(0, 1));
        Assert.Equal(0xff000001u, rdest.GetRgba(1, 1));

        // Matte bounds: skip when matte coordinate is outside in x or y, unless replicated.
        var mdst = Image(d, 0, 0, 4, 4, fill: 0xff0000ffu);
        var m = Image(d, 1, 1, 3, 3, fill: 0xffffffffu); // 2x2 opaque white matte
        var s2 = Image(d, 0, 0, 4, 4, fill: 0xffffffffu);
        DrawRenderer.Draw(mdst, DRect.Rect(0, 0, 4, 4), s2, m, new DPoint(1, 1), DrawOp.SoverD);
        Assert.Equal(0xffffffffu, mdst.GetRgba(0, 0)); // maps to (1,1) inside matte
        Assert.Equal(0xffffffffu, mdst.GetRgba(1, 0)); // maps to (2,1) inside
        Assert.Equal(0xff0000ffu, mdst.GetRgba(2, 0)); // mx=3 outside matte x
        Assert.Equal(0xff0000ffu, mdst.GetRgba(0, 2)); // my=3 outside matte y
        var mrep = Image(d, 1, 1, 3, 3, repl: 1, fill: 0xffffffffu);
        var mrdst = Image(d, 0, 0, 4, 4, fill: 0xff000000u);
        DrawRenderer.Draw(mrdst, DRect.Rect(0, 0, 4, 4), s2, mrep, new DPoint(0, 0), DrawOp.SoverD);
        Assert.Equal(0xffffffffu, mrdst.GetRgba(0, 0));
    }

    [Fact]
    public void FillRect_and_rounded_disc_line_and_plot_clip()
    {
        var (_, d) = Display(10, 10);
        var img = Image(d, 0, 0, 10, 10);
        DrawRenderer.FillRect(img, DRect.Rect(1, 2, 4, 5), unchecked((int)0x11223344));
        Assert.Equal(0x44112233u, img.GetRgba(1, 2));
        Assert.Equal(0x44112233u, img.GetRgba(3, 4));
        Assert.Equal(0u, img.GetRgba(4, 4));
        Assert.Equal(0u, img.GetRgba(1, 5));
        img.ClipR = DRect.Rect(2, 2, 3, 3);
        DrawRenderer.FillRect(img, DRect.Rect(0, 0, 10, 10), 0xffffffffu);
        Assert.Equal(0xffffffffu, img.GetRgba(2, 2));
        Assert.Equal(0u, img.GetRgba(1, 1));

        var line = Image(d, 0, 0, 8, 8);
        DrawRenderer.Line(line, new DPoint(1, 1), new DPoint(5, 1), 0xffffffffu);
        Assert.Equal(0xffffffffu, line.GetRgba(1, 1));
        Assert.Equal(0xffffffffu, line.GetRgba(5, 1));
        Assert.Equal(0u, line.GetRgba(5, 2));
        DrawRenderer.Line(line, new DPoint(5, 1), new DPoint(1, 1), 0xffffffffu);
        DrawRenderer.Line(line, new DPoint(2, 2), new DPoint(2, 6), 0xffffffffu);
        DrawRenderer.Line(line, new DPoint(2, 6), new DPoint(2, 2), 0xffffffffu);
        Assert.Equal(0xffffffffu, line.GetRgba(2, 2));
        Assert.Equal(0xffffffffu, line.GetRgba(2, 6));

        var disc = Image(d, 0, 0, 9, 9);
        DrawRenderer.Line(disc, new DPoint(4, 4), new DPoint(4, 4), 0xffffffffu, 2);
        var expected = new List<(int, int)>();
        for (int y = -2; y <= 2; y++)
            for (int x = -2; x <= 2; x++)
                if (x * x + y * y <= 4) expected.Add((4 + x, 4 + y));
        Assert.Equal(expected.OrderBy(p => p.Item2).ThenBy(p => p.Item1).ToList(), Pixels(disc).OrderBy(p => p.Item2).ThenBy(p => p.Item1).ToList());
        var point = Image(d, 0, 0, 3, 3);
        DrawRenderer.Line(point, new DPoint(1, 1), new DPoint(1, 1), 0xffffffffu, -1);
        Assert.Equal(0xffffffffu, point.GetRgba(1, 1));
        // Plot respects both image and clip bounds.
        var clipped = Image(d, 0, 0, 4, 4);
        clipped.ClipR = DRect.Rect(0, 0, 2, 2);
        DrawRenderer.Line(clipped, new DPoint(0, 0), new DPoint(3, 3), 0xffffffffu);
        Assert.Equal(0xffffffffu, clipped.GetRgba(0, 0));
        Assert.Equal(0xffffffffu, clipped.GetRgba(1, 1));
        Assert.Equal(0u, clipped.GetRgba(2, 2));
        Assert.Equal(0u, clipped.GetRgba(3, 3));
    }

    [Fact]
    public void FillEllipse_ellipse_poly_poly_and_border_geometry()
    {
        var (_, d) = Display(20, 20);
        var img = Image(d, 0, 0, 20, 20);
        DrawRenderer.FillEllipse(img, new DPoint(10, 10), 0, 3, 0xffff0000u);
        DrawRenderer.FillEllipse(img, new DPoint(10, 10), 3, 0, 0xffff0000u);
        Assert.Equal(0u, img.GetRgba(10, 10));

        DrawRenderer.FillEllipse(img, new DPoint(10, 10), 3, 2, 0xffff0000u);
        // Reference fill.
        var expected = new HashSet<(int, int)>();
        for (int y = -2; y <= 2; y++)
        {
            double t = 1.0 - (double)(y * y) / 4.0;
            int w = (int)Math.Floor(3 * Math.Sqrt(t));
            for (int x = -w; x <= w; x++) expected.Add((10 + x, 10 + y));
        }
        for (int y = 0; y < 20; y++) for (int x = 0; x < 20; x++)
            Assert.Equal(expected.Contains((x, y)), img.GetRgba(x, y) == 0xffff0000u);

        var outline = Image(d, 0, 0, 20, 20);
        DrawRenderer.Ellipse(outline, new DPoint(10, 10), 3, 2, 0xff00ff00u, 0);
        Assert.Empty(Pixels(outline));
        DrawRenderer.Ellipse(outline, new DPoint(10, 10), 3, 2, 0xff00ff00u, 1);
        Assert.Equal(0xff00ff00u, outline.GetRgba(10, 8));
        Assert.Equal(0xff00ff00u, outline.GetRgba(10, 12));
        Assert.Equal(0xff00ff00u, outline.GetRgba(7, 10));
        Assert.Equal(0xff00ff00u, outline.GetRgba(13, 10));
        Assert.Equal(0xff00ff00u, outline.GetRgba(10, 10));
        Assert.True(Pixels(outline).Count > 8);

        var poly = Image(d, 0, 0, 20, 20);
        DrawRenderer.FillPoly(poly, new[] { new DPoint(1, 1), new DPoint(2, 2) }, 0xffffffffu);
        Assert.Empty(Pixels(poly));
        var tri = new[] { new DPoint(2, 2), new DPoint(10, 2), new DPoint(6, 9) };
        DrawRenderer.FillPoly(poly, tri, 0xffffffffu);
        for (int y = 2; y <= 9; y++)
        {
            var xs = new List<int>();
            for (int i = 0; i < tri.Length; i++)
            {
                var a = tri[i]; var b = tri[(i + 1) % tri.Length];
                if ((a.Y <= y && b.Y > y) || (b.Y <= y && a.Y > y))
                    xs.Add(a.X + (int)((long)(y - a.Y) * (b.X - a.X) / (b.Y - a.Y)));
            }
            xs.Sort();
            for (int x = 0; x < 20; x++)
            {
                bool inside = false;
                for (int i = 0; i + 1 < xs.Count; i += 2)
                    if (x >= xs[i] && x <= xs[i + 1]) inside = true;
                Assert.Equal(inside, poly.GetRgba(x, y) != 0);
            }
        }

        var border = Image(d, 0, 0, 10, 10);
        DrawRenderer.Border(border, DRect.Rect(1, 1, 9, 9), 0, 0xffffffffu);
        Assert.Empty(Pixels(border));
        DrawRenderer.Border(border, DRect.Rect(1, 1, 9, 9), 2, 0xffffffffu);
        Assert.Equal(0xffffffffu, border.GetRgba(1, 1));
        Assert.Equal(0xffffffffu, border.GetRgba(8, 8));
        Assert.Equal(0xffffffffu, border.GetRgba(2, 2));
        Assert.Equal(0u, border.GetRgba(3, 3));
        Assert.Equal(0u, border.GetRgba(0, 0));

        var path = Image(d, 0, 0, 12, 12);
        DrawRenderer.Poly(path, new[] { new DPoint(1, 1), new DPoint(8, 1), new DPoint(8, 8) }, 0xffffffffu);
        Assert.Equal(0xffffffffu, path.GetRgba(4, 1));
        Assert.Equal(0xffffffffu, path.GetRgba(8, 4));
        Assert.Equal(0xffffffffu, path.GetRgba(5, 5));
        Assert.Equal(0u, path.GetRgba(1, 8));
    }

    [Fact]
    public void Text_draws_glyphs_blends_clips_color_and_advances()
    {
        var (_, d) = Display(12, 12);
        var bits = Image(d, 0, 0, 6, 2);
        bits.SetRgba(0, 0, 0xffffffffu);
        bits.SetRgba(1, 0, 0x00000000u);
        bits.SetRgba(0, 1, 0x80000000u);
        bits.SetRgba(1, 1, 0x40000000u);
        bits.SetRgba(2, 0, 0xff000000u);
        bits.SetRgba(3, 0, 0xff000000u);
        bits.SetRgba(4, 0, 0x00000000u);
        bits.SetRgba(2, 1, 0x80000000u);
        bits.SetRgba(3, 1, 0x80000000u);
        bits.SetRgba(4, 1, 0x00000000u);
        var font = new DisFont("custom", 6, 5, d);
        var sf = new DisSubfont(65, 67, 4, 3, bits, new[]
        {
            new FontChar(0, 0, 2, 0, 2),
            new FontChar(2, 0, 2, 1, 3),
            new FontChar(5, 0, 2, 0, 0),
        }, "sf");
        font.Subfonts.Add(sf);

        var dst = Image(d, 1, 1, 9, 9, fill: 0xff000000u);
        var end = DrawRenderer.Text(dst, new DPoint(2, 2), null, DPoint.Zero, font, "AB");
        Assert.Equal(new DPoint(7, 2), end);
        // A: baseY=2+5-3=4; mask255 white over black is white; mask128 over opaque black
        // yields opaque mid-grey; mask64 yields opaque dark grey.
        Assert.Equal(0xffffffffu, dst.GetRgba(2, 4));
        Assert.Equal(0xff000000u, dst.GetRgba(3, 4));
        Assert.Equal(0xff808080u, dst.GetRgba(2, 5));
        Assert.Equal(0xff404040u, dst.GetRgba(3, 5));
        // B starts at pen 4, Left=1 -> x=5; glyph width3 from bits x=2..4.
        Assert.Equal(0xffffffffu, dst.GetRgba(5, 4));
        Assert.Equal(0xffffffffu, dst.GetRgba(6, 4));
        Assert.Equal(0xff808080u, dst.GetRgba(5, 5));

        // Unsupported glyph index (C is sentinel-only) and unknown runes do not advance.
        var unknownDst = Image(d, 1, 1, 9, 9, fill: 0xff000000u);
        var unknownEnd = DrawRenderer.Text(unknownDst, new DPoint(2, 2), null, DPoint.Zero, font, "C\u00e9");
        Assert.Equal(new DPoint(2, 2), unknownEnd);
        Assert.Equal(0xff000000u, unknownDst.GetRgba(2, 4));

        // Source color and sp advance per glyph.
        var src = Image(d, 0, 0, 4, 1);
        src.SetRgba(0, 0, 0x80ff0000u); // red half alpha
        src.SetRgba(2, 0, 0xff00ff00u); // green opaque
        dst = Image(d, 1, 1, 9, 9, fill: 0xff000000u);
        DrawRenderer.Text(dst, new DPoint(2, 2), src, new DPoint(0, 0), font, "AB");
        // A red alpha 0x80 over opaque black stays opaque with red 0x80; B green opaque.
        Assert.Equal(0xff800000u, dst.GetRgba(2, 4));
        Assert.Equal(0xff00ff00u, dst.GetRgba(5, 4));

        // ClipR is respected.
        var clipped = Image(d, 1, 1, 9, 9, fill: 0xff000000u);
        clipped.ClipR = DRect.Rect(1, 1, 4, 6);
        DrawRenderer.Text(clipped, new DPoint(2, 2), null, DPoint.Zero, font, "A");
        Assert.Equal(0xffffffffu, clipped.GetRgba(2, 4));
        Assert.Equal(0xff000000u, clipped.GetRgba(3, 4));
    }

    [Theory]
    [InlineData("rgb")]
    [InlineData("xrgb")]
    [InlineData("rgba")]
    [InlineData("argb")]
    [InlineData("grey")]
    public void ReadPixels_and_WritePixels_formats_bounds_and_truncation(string format)
    {
        var chans = format == "grey" ? DrawChans.Grey8 : DrawChans.FromString(format);
        var (_, d) = Display();
        var img = Image(d, 2, 3, 5, 5, chans); // 3x2 at offset
        img.SetRgba(2, 3, 0x11223344u);
        img.SetRgba(3, 3, 0x55667788u);
        img.SetRgba(4, 3, 0x99aabbccu);
        img.SetRgba(2, 4, 0xddeeff00u);
        img.SetRgba(3, 4, 0x01020304u);
        img.SetRgba(4, 4, 0xff102030u);
        int bpp = chans == DrawChans.RGB24 || chans == DrawChans.XRGB32 ? 3
            : chans == DrawChans.RGBA32 || chans == DrawChans.ARGB32 ? 4 : 1;
        var data = new byte[6 * bpp];
        int n = DrawRenderer.ReadPixels(img, DRect.Rect(2, 3, 5, 5), data);
        Assert.Equal(6 * bpp, n);
        var expected = new List<byte>();
        foreach (var (x, y) in new[] { (2, 3), (3, 3), (4, 3), (2, 4), (3, 4), (4, 4) })
        {
            uint p = img.GetRgba(x, y);
            if (bpp == 3) expected.AddRange(new[] { (byte)(p >> 16), (byte)(p >> 8), (byte)p });
            else if (bpp == 4) expected.AddRange(new[] { (byte)(p >> 16), (byte)(p >> 8), (byte)p, (byte)(p >> 24) });
            else expected.Add((byte)(p >> 16));
        }
        Assert.Equal(expected.ToArray(), data);

        // Truncated buffer returns bytes written so far, including exact-size boundary.
        var partial = new byte[6 * bpp];
        Array.Fill(partial, (byte)0xAA);
        int expectPartial = bpp == 1 ? 1 : bpp * 2 - 1;
        n = DrawRenderer.ReadPixels(img, DRect.Rect(2, 3, 5, 5), partial.AsSpan(0, expectPartial).ToArray());
        Assert.Equal(expectPartial - (expectPartial % bpp), n);
        if (bpp > 1)
        {
            var oneLess = new byte[bpp * 2 - 1];
            Assert.Equal(bpp, DrawRenderer.ReadPixels(img, DRect.Rect(2, 3, 5, 5), oneLess));
        }
        else
        {
            Assert.Equal(1, DrawRenderer.ReadPixels(img, DRect.Rect(2, 3, 5, 5), new byte[1]));
            Assert.Equal(0, DrawRenderer.ReadPixels(img, DRect.Rect(2, 3, 5, 5), Array.Empty<byte>()));
        }

        // Clip intersection only.
        var sub = new byte[20];
        int got = DrawRenderer.ReadPixels(img, DRect.Rect(3, 3, 100, 100), sub);
        Assert.Equal(bpp * 4, got); // x3,4 y3,4

        // WritePixels roundtrip and truncation.
        var dst = Image(d, 2, 3, 5, 5, chans, fill: 0);
        var round = new byte[6 * bpp];
        for (int i = 0; i < round.Length; i++) round[i] = (byte)(i * 37 + 5);
        int w = DrawRenderer.WritePixels(dst, DRect.Rect(2, 3, 5, 5), round);
        Assert.Equal(round.Length, w);
        var readBack = new byte[6 * bpp];
        Assert.Equal(round.Length, DrawRenderer.ReadPixels(dst, DRect.Rect(2, 3, 5, 5), readBack));
        if (bpp == 4)
        {
            // Gray/opaque alpha is stored as given; RGB formats force alpha 0xff and roundtrip drops alpha.
            Assert.Equal(round, readBack);
        }
        else if (bpp == 3)
        {
            for (int i = 0; i < 6; i++)
                Assert.Equal(round.AsSpan(i * 3, 3).ToArray(), readBack.AsSpan(i * 3, 3).ToArray());
        }
        else
        {
            for (int i = 0; i < 6; i++)
                Assert.Equal(round[i], readBack[i]);
        }

        var shortBuf = new byte[round.Length - 1];
        Array.Copy(round, shortBuf, shortBuf.Length);
        var dst2 = Image(d, 2, 3, 5, 5, chans, fill: 0);
        int ws = DrawRenderer.WritePixels(dst2, DRect.Rect(2, 3, 5, 5), shortBuf);
        Assert.Equal(5 * bpp, ws);
        // Check exact pixel values for each format on one sample.
        var sample = bpp == 3 ? new byte[] { 0x12, 0x34, 0x56 }
            : bpp == 4 ? new byte[] { 0x12, 0x34, 0x56, 0x78 } : new byte[] { 0x9a };
        var one = Image(d, 0, 0, 1, 1, chans, fill: 0);
        Assert.Equal(bpp, DrawRenderer.WritePixels(one, DRect.Rect(0, 0, 1, 1), sample));
        uint expectedPixel = chans == DrawChans.RGB24 || chans == DrawChans.XRGB32 ? 0xff123456u
            : chans == DrawChans.RGBA32 || chans == DrawChans.ARGB32 ? 0x78123456u
            : 0xff9a9a9au;
        Assert.Equal(expectedPixel, one.GetRgba(0, 0));
        Assert.Equal(0, DrawRenderer.WritePixels(one, DRect.Rect(0, 0, 1, 1), Array.Empty<byte>()));
    }
}

public sealed class DrawRendererMoreTests
{
    private static DisImage Image(DisDisplay d, int x0, int y0, int x1, int y1, int repl = 0, uint fill = 0)
    {
        var img = d.NewImage(DRect.Rect(x0, y0, x1, y1), DrawChans.RGBA32, repl, 0);
        for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++) img.SetRgba(x, y, fill);
        return img;
    }

    private static List<(int X, int Y)> RefLine(int x0, int y0, int x1, int y1)
    {
        int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
        int dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
        int err = dx + dy, x = x0, y = y0;
        var set = new HashSet<(int, int)>();
        while (true)
        {
            set.Add((x, y));
            if (x == x1 && y == y1) break;
            int e2 = 2 * err;
            if (e2 >= dy) { err += dy; x += sx; }
            if (e2 <= dx) { err += dx; y += sy; }
        }
        return set.OrderBy(p => p.Item2).ThenBy(p => p.Item1).ToList();
    }

    [Fact]
    public void Draw_clipping_bounds_matte_sides_and_replication_with_nonzero_origin()
    {
        var heap = new DisHeap(WordSize.Bits64);
        var d = heap.NewDisplay(8, 8);
        var dst = Image(d, 0, 0, 8, 8, fill: 0xff000000u);
        var src = Image(d, 0, 0, 8, 8, fill: 0xffffffffu);
        DrawRenderer.Draw(dst, DRect.Rect(1, 1, 3, 3), src, null, new DPoint(1, 1));
        Assert.Equal(0xffffffffu, dst.GetRgba(2, 2));
        Assert.Equal(0xff000000u, dst.GetRgba(3, 1));
        Assert.Equal(0xff000000u, dst.GetRgba(1, 3));

        // Replication with origin (1,1) and size 2x3: negative modulo must map into range.
        var rep = Image(d, 1, 1, 3, 4, repl: 1);
        for (int y = 1; y < 4; y++) for (int x = 1; x < 3; x++)
            rep.SetRgba(x, y, 0xff000000u | (uint)((x - 1) * 16 + (y - 1) + 1));
        var rdst = Image(d, 0, 0, 6, 6, fill: 0);
        DrawRenderer.Draw(rdst, DRect.Rect(0, 0, 6, 6), rep, null, new DPoint(0, 0), DrawOp.S);
        // y=0 sy=0 -> Mod(-1,3)=2 -> row 3; x=0 sx=0 -> Mod(-1,2)=1 -> x=2 value 1*16+2+1=19
        Assert.Equal(0xff000000u | 19u, rdst.GetRgba(0, 0));
        // x=1 sx=1 -> Mod(0,2)=0 -> x=1 value 0+2+1=3
        Assert.Equal(0xff000000u | 3u, rdst.GetRgba(1, 0));
        // y=1 sy=1 -> Mod(0,3)=0 -> row1 value 1*16+0+1=17
        Assert.Equal(0xff000000u | 17u, rdst.GetRgba(0, 1));

        // Matte with all four outside sides and op S (skip must leave destination unchanged).
        var matte = Image(d, 1, 1, 3, 3, fill: 0xffffffffu);
        var mdst = Image(d, 0, 0, 4, 4, fill: 0xff0000ffu);
        var msrc = Image(d, 0, 0, 4, 4, fill: 0xffffffffu);
        DrawRenderer.Draw(mdst, DRect.Rect(0, 0, 4, 4), msrc, matte, new DPoint(0, 0), DrawOp.S);
        Assert.Equal(0xffffffffu, mdst.GetRgba(1, 1)); // inside
        Assert.Equal(0xff0000ffu, mdst.GetRgba(0, 1)); // mx < min
        Assert.Equal(0xff0000ffu, mdst.GetRgba(1, 0)); // my < min
        Assert.Equal(0xff0000ffu, mdst.GetRgba(3, 1)); // mx >= max
        Assert.Equal(0xff0000ffu, mdst.GetRgba(1, 3)); // my >= max

        // Non-zero r.Min with matte replication pattern.
        var mpat = Image(d, 1, 1, 3, 4, repl: 1);
        for (int y = 1; y < 4; y++) for (int x = 1; x < 3; x++)
            mpat.SetRgba(x, y, (uint)((x - 1) * 16 + (y - 1) + 1) << 24);
        var mdst2 = Image(d, 0, 0, 5, 5, fill: 0xff000000u);
        var msrc2 = Image(d, 0, 0, 5, 5, fill: 0xffffffffu);
        DrawRenderer.Draw(mdst2, DRect.Rect(1, 1, 5, 5), msrc2, mpat, new DPoint(1, 1), DrawOp.S);
        // At dest (1,1): mx=1+ (1-1)=1, my=1; maps matte (1,1) alpha1 -> source white with alpha1 => 0x01ffffff?
        Assert.Equal(1u << 24 | 0x00ffffffu, mdst2.GetRgba(1, 1));
        // dest (0,0) outside destination r (starts at1) unchanged
        Assert.Equal(0xff000000u, mdst2.GetRgba(0, 0));
        // At dest (2,1): mx=2 -> matte x=2 alpha17 -> output alpha17 white
        Assert.Equal(17u << 24 | 0x00ffffffu, mdst2.GetRgba(2, 1));
        // At dest (1,2): my=2 -> matte y=2 alpha3
        Assert.Equal(2u << 24 | 0x00ffffffu, mdst2.GetRgba(1, 2));
    }

    [Fact]
    public void Line_exhaustive_bresenham_and_disc_radii()
    {
        var heap = new DisHeap(WordSize.Bits64);
        var d = heap.NewDisplay(12, 12);
        foreach (var (x0, y0, x1, y1) in new[]
        {
            (0, 0, 5, 2), (5, 2, 0, 0), (2, 0, 0, 5), (0, 5, 2, 0),
            (3, 3, 0, 0), (0, 0, 3, 3), (1, 1, 1, 7), (1, 7, 1, 1),
            (2, 2, 9, 2), (9, 2, 2, 2), (0, 0, 7, 7), (7, 7, 0, 0),
            (1, 2, 10, 5), (10, 5, 1, 2), (4, 1, 1, 10), (1, 10, 4, 1),
        })
        {
            var img = Image(d, 0, 0, 12, 12);
            DrawRenderer.Line(img, new DPoint(x0, y0), new DPoint(x1, y1), 0xffffffffu);
            var actual = new List<(int, int)>();
            for (int y = 0; y < 12; y++) for (int x = 0; x < 12; x++)
                if (img.GetRgba(x, y) != 0) actual.Add((x, y));
            Assert.Equal(RefLine(x0, y0, x1, y1), actual);
        }
        foreach (int radius in new[] { -1, 0, 1, 2 })
        {
            var img = Image(d, 0, 0, 12, 12);
            DrawRenderer.Line(img, new DPoint(6, 6), new DPoint(6, 6), 0xffffffffu, radius);
            int r = Math.Max(0, radius);
            var expected = new List<(int, int)>();
            for (int y = -r; y <= r; y++) for (int x = -r; x <= r; x++)
                if (x * x + y * y <= r * r) expected.Add((6 + x, 6 + y));
            var actual = new List<(int, int)>();
            for (int y = 0; y < 12; y++) for (int x = 0; x < 12; x++)
                if (img.GetRgba(x, y) != 0) actual.Add((x, y));
            Assert.Equal(expected.OrderBy(p => p.Item2).ThenBy(p => p.Item1), actual);
        }
    }

    [Fact]
    public void Ellipse_outline_and_border_exact_pixels()
    {
        var heap = new DisHeap(WordSize.Bits64);
        var d = heap.NewDisplay(20, 20);
        var outline = Image(d, 0, 0, 20, 20);
        DrawRenderer.Ellipse(outline, new DPoint(10, 10), 3, 2, 0xff00ff00u, 1);
        var expected = new bool[20, 20];
        for (int y = -2; y <= 2; y++)
        {
            int h = (int)Math.Floor(3 * Math.Sqrt(Math.Max(0, 1.0 - (double)(y * y) / 4.0)));
            for (int x = 10 - h; x <= 10 + h; x++) expected[x, 10 + y] = true;
        }
        for (int x = -3; x <= 3; x++)
        {
            int h = (int)Math.Floor(2 * Math.Sqrt(Math.Max(0, 1.0 - (double)(x * x) / 9.0)));
            for (int y = 10 - h; y <= 10 + h; y++) expected[10 + x, y] = true;
        }
        for (int y = 0; y < 20; y++) for (int x = 0; x < 20; x++)
            Assert.Equal(expected[x, y], outline.GetRgba(x, y) != 0);

        var border = Image(d, 0, 0, 12, 12);
        DrawRenderer.Border(border, DRect.Rect(1, 1, 11, 11), 2, 0xffffffffu);
        Assert.Equal(0xffffffffu, border.GetRgba(6, 1)); // top middle
        Assert.Equal(0xffffffffu, border.GetRgba(6, 9)); // bottom middle (Max.Y - thickness=9..10)
        Assert.Equal(0xffffffffu, border.GetRgba(1, 6)); // left middle
        Assert.Equal(0xffffffffu, border.GetRgba(9, 6)); // right middle
        Assert.Equal(0u, border.GetRgba(5, 5));
        Assert.Equal(0xffffffffu, border.GetRgba(10, 10));
        Assert.Equal(0u, border.GetRgba(0, 0));
        var zero = Image(d, 0, 0, 12, 12);
        DrawRenderer.Border(zero, DRect.Rect(1, 1, 11, 11), 0, 0xffffffffu);
        Assert.Equal(0u, zero.GetRgba(1, 1));
    }

    [Fact]
    public void Text_negative_left_nonzero_top_full_grid_and_op_s_mask_zero()
    {
        var heap = new DisHeap(WordSize.Bits64);
        var d = heap.NewDisplay(12, 12);
        var bits = Image(d, 0, 0, 10, 6);
        for (int y = 0; y < 6; y++) for (int x = 0; x < 10; x++)
            bits.SetRgba(x, y, ((uint)((x * 31 + y * 17) % 256) << 24) | 0x00ffffffu);
        var font = new DisFont("custom", 6, 5, d);
        font.Subfonts.Add(new DisSubfont(65, 67, 4, 3, bits, new[]
        {
            new FontChar(2, 1, 3, -1, 2), // glyph 64: width1 height2, left -1
            new FontChar(3, 1, 3, 1, 3), // glyph 65: width? next X - 3
            new FontChar(8, 0, 1, 0, 0),
        }, "sf"));
        var dst = Image(d, 1, 1, 10, 10, fill: 0xff102030u);
        var src = Image(d, 0, 0, 3, 1);
        src.SetRgba(0, 0, 0x80abcdefu);
        src.SetRgba(2, 0, 0xc0fedcbau);
        DrawRenderer.Text(dst, new DPoint(2, 2), src, new DPoint(0, 0), font, "AB");
        // Reconstruct reference independently.
        var expected = new uint[9, 9];
        for (int y = 0; y < 9; y++) for (int x = 0; x < 9; x++) expected[x, y] = 0xff102030u;
        int pen = 2;
        var sp = new DPoint(0, 0);
        foreach (int rune in new[] { 65, 66 })
        {
            int idx = rune - 65;
            var fc = font.Subfonts[0].Chars[idx];
            uint color = src.GetRgba(sp.X, sp.Y);
            int nextX = font.Subfonts[0].Chars[idx + 1].X;
            for (int gy = 0; gy < fc.Bottom - fc.Top; gy++)
                for (int gx = 0; gx < nextX - fc.X; gx++)
                {
                    uint mask = (bits.GetRgba(fc.X + gx, fc.Top + gy) >> 24) & 0xff;
                    if (mask == 0) continue;
                    int x = pen + fc.Left + gx, y = 2 + 5 - 3 + fc.Top + gy;
                    if (!dst.R.Contains(new DPoint(x, y)) || !dst.ClipR.Contains(new DPoint(x, y))) continue;
                    uint pa = (((color >> 24) & 0xff) * mask) / 255;
                    uint pix = (pa << 24) | (color & 0x00ffffffu);
                    expected[x - 1, y - 1] = DrawRenderer.ApplyOp(expected[x - 1, y - 1], pix, null, DrawOp.SoverD);
                }
            pen += fc.Width;
            sp = sp.Add(new DPoint(fc.Width, 0));
        }
        for (int y = 1; y < 10; y++) for (int x = 1; x < 10; x++)
            Assert.Equal(expected[x - 1, y - 1], dst.GetRgba(x, y));

        // With op S and a zero-alpha glyph pixel, it must be skipped rather than written.
        var dstS = Image(d, 0, 0, 8, 8, fill: 0xff0000ffu);
        DrawRenderer.Text(dstS, new DPoint(1, 1), null, DPoint.Zero, font, "A", DrawOp.S);
        Assert.Equal(0xff0000ffu, dstS.GetRgba(1, 3)); // mask? glyph A at x=0.. maybe check unchanged outside drawn
        // Every glyph pixel of A with mask nonzero may change; make all bits transparent for a fresh test.
        var zeroBits = Image(d, 0, 0, 10, 6);
        var fontZero = new DisFont("z", 6, 5, d);
        fontZero.Subfonts.Add(new DisSubfont(65, 66, 4, 3, zeroBits, new[]
        {
            new FontChar(0, 0, 1, 0, 1), new FontChar(1, 0, 1, 0, 0),
        }, "z"));
        var z = Image(d, 0, 0, 4, 4, fill: 0xff00ff00u);
        DrawRenderer.Text(z, new DPoint(0, 0), null, DPoint.Zero, fontZero, "A", DrawOp.S);
        Assert.Equal(0xff00ff00u, z.GetRgba(0, 0));
    }

    [Fact]
    public void Read_write_pixels_clipped_rects_and_negative_origin()
    {
        var heap = new DisHeap(WordSize.Bits64);
        var d = heap.NewDisplay(8, 8);
        var img = Image(d, 2, 3, 5, 5, fill: 0xff112233u);
        // Rect extending beyond right/bottom must stop at image bounds.
        var buf = new byte[32];
        int n = DrawRenderer.ReadPixels(img, DRect.Rect(-10, -10, 100, 100), buf);
        Assert.Equal(6 * 4, n);
        Assert.Equal(new byte[] { 0x11, 0x22, 0x33, 0xff }, buf[..4]);
        // WritePixels partial intersection.
        var wbuf = new byte[6 * 4];
        for (int i = 0; i < wbuf.Length; i += 4)
        {
            wbuf[i] = 0x10; wbuf[i + 1] = 0x20; wbuf[i + 2] = 0x30; wbuf[i + 3] = 0x40;
        }
        var dst = Image(d, 2, 3, 5, 5);
        Assert.Equal(16, DrawRenderer.WritePixels(dst, DRect.Rect(3, 3, 100, 100),
            Enumerable.Repeat((byte)0x77, 20).ToArray()));
        Assert.Equal(0x00777777u, dst.GetRgba(4, 4) & 0x00ffffffu);
    }
}

public sealed class DrawRendererCoverageTests
{
    private static DisImage Image(DisDisplay d, DRect r, uint fill = 0)
    {
        var img = d.NewImage(r, DrawChans.RGBA32, 0, 0);
        for (int y = r.Min.Y; y < r.Max.Y; y++)
            for (int x = r.Min.X; x < r.Max.X; x++) img.SetRgba(x, y, fill);
        return img;
    }
    private static List<(int, int)> RefLine(int x0, int y0, int x1, int y1)
    {
        int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
        int dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
        int err = dx + dy, x = x0, y = y0;
        var set = new HashSet<(int, int)>();
        while (true)
        {
            set.Add((x, y));
            if (x == x1 && y == y1) break;
            int e2 = 2 * err;
            if (e2 >= dy) { err += dy; x += sx; }
            if (e2 <= dx) { err += dx; y += sy; }
        }
        return set.OrderBy(p => p.Item2).ThenBy(p => p.Item1).ToList();
    }

    [Fact]
    public void Nonzero_origins_replication_and_matte_mapping_exact()
    {
        var heap = new DisHeap(WordSize.Bits64);
        var d = heap.NewDisplay(20, 20);
        var dst = Image(d, DRect.Rect(0, 0, 12, 12), 0xff000000u);
        var src = d.NewImage(DRect.Rect(2, 3, 5, 8), DrawChans.RGBA32, 1, 0);
        for (int y = 3; y < 8; y++)
            for (int x = 2; x < 5; x++)
                src.SetRgba(x, y, 0xff000000u | (uint)((x & 0xf) << 16) | (uint)((y & 0xf) << 8) | 0x5a);
        var matte = d.NewImage(DRect.Rect(1, 2, 6, 7), DrawChans.RGBA32, 1, 0);
        for (int y = 2; y < 7; y++) for (int x = 1; x < 6; x++) matte.SetRgba(x, y, 0);
        matte.SetRgba(4, 5, 0xffffffffu);
        DrawRenderer.Draw(dst, DRect.Rect(3, 4, 7, 8), src, matte, new DPoint(4, 5), DrawOp.SoverD);
        uint SrcAt(int x, int y) => 0xff000000u | (uint)((x & 0xf) << 16) | (uint)((y & 0xf) << 8) | 0x5a;
        Assert.Equal(SrcAt(4, 5), dst.GetRgba(3, 4));
        for (int py = 4; py < 8; py++)
            for (int px = 3; px < 7; px++)
                if ((px, py) != (3, 4))
                    Assert.Equal(0xff000000u, dst.GetRgba(px, py));
    }

    [Fact]
    public void Line_bresenham_equality_boundaries_and_fillpoly_edge_row()
    {
        var heap = new DisHeap(WordSize.Bits64);
        var d = heap.NewDisplay(12, 12);
        foreach (var (x0, y0, x1, y1) in new[]
        {
            (0, 0, 2, 1), (2, 1, 0, 0), (0, 0, 1, 2), (1, 2, 0, 0),
            (0, 0, 4, 1), (4, 1, 0, 0), (1, 1, 3, 3), (3, 3, 1, 1),
        })
        {
            var img = Image(d, DRect.Rect(0, 0, 12, 12));
            DrawRenderer.Line(img, new DPoint(x0, y0), new DPoint(x1, y1), 0xffffffffu);
            var actual = new List<(int, int)>();
            for (int y = 0; y < 12; y++) for (int x = 0; x < 12; x++)
                if (img.GetRgba(x, y) != 0) actual.Add((x, y));
            Assert.Equal(RefLine(x0, y0, x1, y1), actual);
        }
        // A square polygon [1,1]-[5,5] must fill rows y=1..4 and not row y=5.
        var poly = Image(d, DRect.Rect(0, 0, 12, 12));
        DrawRenderer.FillPoly(poly, new[]
        {
            new DPoint(1, 1), new DPoint(5, 1), new DPoint(5, 5), new DPoint(1, 5),
        }, 0xffffffffu);
        Assert.Equal(0xffffffffu, poly.GetRgba(3, 1));
        Assert.Equal(0xffffffffu, poly.GetRgba(3, 4));
        Assert.Equal(0u, poly.GetRgba(3, 5));
        Assert.Equal(0u, poly.GetRgba(3, 0));
        // Border with zero and negative thickness leaves the image untouched.
        var border = Image(d, DRect.Rect(0, 0, 12, 12), 0xff000000u);
        DrawRenderer.Border(border, DRect.Rect(1, 1, 11, 11), 0, 0xffffffffu);
        DrawRenderer.Border(border, DRect.Rect(1, 1, 11, 11), -2, 0xffffffffu);
        for (int y = 0; y < 12; y++) for (int x = 0; x < 12; x++)
            Assert.Equal(0xff000000u, border.GetRgba(x, y));
    }

    private static DisFont GlyphFont(DisDisplay d, uint[] masks, int width, int height)
    {
        var bits = d.NewImage(DRect.Rect(0, 0, width, height), DrawChans.RGBA32, 0, 0);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                bits.SetRgba(x, y, (masks[y * width + x] << 24) | 0x00ffffffu);
        var font = new DisFont("f", height, height, d);
        font.Subfonts.Add(new DisSubfont(65, 66, height, height, bits, new[]
        {
            new FontChar(0, 0, (byte)height, 0, (byte)width),
            new FontChar(width, 0, 0, 0, 0),
        }, "s"));
        return font;
    }

    [Fact]
    public void Text_clipping_and_zero_mask_op_s()
    {
        var heap = new DisHeap(WordSize.Bits64);
        var d = heap.NewDisplay(10, 10);
        var font = GlyphFont(d, new uint[] { 255, 255, 255, 255 }, 2, 2);
        var dst = Image(d, DRect.Rect(0, 0, 10, 10), 0xff00ff00u);
        dst.ClipR = DRect.Rect(1, 1, 4, 4);
        DrawRenderer.Text(dst, DPoint.Zero, null, DPoint.Zero, font, "A");
        Assert.Equal(0xff00ff00u, dst.GetRgba(0, 0));
        Assert.Equal(0xffffffffu, dst.GetRgba(1, 1));

        // Zero mask pixel with op S must be skipped, not overwrite destination with transparent RGB.
        var maskFont = GlyphFont(d, new uint[] { 0, 255, 255, 0 }, 2, 2);
        var dstS = Image(d, DRect.Rect(0, 0, 4, 4), 0xff00ff00u);
        DrawRenderer.Text(dstS, DPoint.Zero, null, DPoint.Zero, maskFont, "A", DrawOp.S);
        Assert.Equal(0xff00ff00u, dstS.GetRgba(0, 0));
        Assert.Equal(0xff00ff00u, dstS.GetRgba(1, 1));
        Assert.Equal(0xffffffffu, dstS.GetRgba(1, 0));
        Assert.Equal(0xffffffffu, dstS.GetRgba(0, 1));
    }
}
