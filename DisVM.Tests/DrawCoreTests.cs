using DisVM;
using DisVM.Draw;

namespace DisVM.Tests;

public class DrawCoreTests
{
    private static string FixtureRoot => Path.Combine(AppContext.BaseDirectory, "fixtures");

    [Fact]
    public void Chans_descriptors_and_rect_arithmetic()
    {
        Assert.Equal(1, DrawChans.Grey1.Depth);
        Assert.Equal(8, DrawChans.Grey8.Depth);
        Assert.Equal(24, DrawChans.RGB24.Depth);
        Assert.Equal(32, DrawChans.RGBA32.Depth);
        Assert.Equal("rgba", DrawChans.RGBA32.ToString());
        Assert.Equal(9, DrawChans.BytesPerLine(DRect.Rect(0, 0, 9, 1), 8));

        var r = DRect.Rect(10, 10, 0, 0).Canon();
        Assert.Equal(DRect.Rect(0, 0, 10, 10), r);
        Assert.Equal(DRect.Rect(2, 2, 8, 8), r.Inset(2));
        Assert.True(DRect.Rect(1, 1, 2, 2).Inside(r));
        Assert.Equal(DRect.Rect(5, 5, 10, 10), r.Intersect(DRect.Rect(5, 5, 20, 20)));
    }

    [Fact]
    public void Image_allocation_pixels_and_formats()
    {
        var heap = new DisHeap(WordSize.Bits64);
        var d = heap.NewDisplay(8, 8);
        var img = d.NewImage(DRect.Rect(0, 0, 4, 3), DrawChans.RGB24, 0, unchecked((int)0xff0000ff));
        Assert.Equal(4, img.Width);
        Assert.Equal(3, img.Height);
        Assert.Equal(0xffff0000u, img.GetRgba(0, 0)); // canonical ARGB red

        img.SetRgba(1, 1, 0x800000ffu);
        Assert.Equal(0x800000ffu, img.GetRgba(1, 1));
        var data = new byte[4 * 3 * 3];
        int n = DrawRenderer.ReadPixels(img, dr(0, 0, 4, 3), data);
        Assert.Equal(36, n);
        Assert.Equal(0xff, data[0]);
        Assert.Equal(0x00, data[1]);
        Assert.Equal(0x00, data[2]);

        static DRect dr(int x0, int y0, int x1, int y1) => DRect.Rect(x0, y0, x1, y1);
    }

    [Fact]
    public void Source_over_blends_exact_pixels()
    {
        var heap = new DisHeap(WordSize.Bits64);
        var d = heap.NewDisplay(4, 4);
        var dst = d.NewImage(DRect.Rect(0, 0, 2, 1), DrawChans.RGBA32, 0, unchecked((int)0xff0000ff));
        var src = d.NewImage(DRect.Rect(0, 0, 1, 1), DrawChans.RGBA32, 0, unchecked((int)0x0000ffff));
        src.SetRgba(0, 0, 0x800000ffu); // blue, alpha 0x80
        Assert.Equal(0x800000ffu, src.GetRgba(0, 0));

        DrawRenderer.Draw(dst, DRect.Rect(0, 0, 2, 1), src, null, new DPoint(0, 0));

        Assert.Equal(0xff7f0080u, dst.GetRgba(0, 0));
        Assert.Equal(0xffff0000u, dst.GetRgba(1, 0)); // source does not replicate
    }

    [Fact]
    public void Clip_region_is_respected()
    {
        var heap = new DisHeap(WordSize.Bits64);
        var d = heap.NewDisplay(4, 4);
        var img = d.NewImage(DRect.Rect(0, 0, 4, 4), DrawChans.RGBA32, 0, unchecked((int)0x000000ff));
        img.ClipR = DRect.Rect(1, 1, 3, 3);

        DrawRenderer.FillRect(img, DRect.Rect(0, 0, 4, 4), DisImage.ColorToRgba(unchecked((int)0xff0000ff)));

        Assert.Equal(0xff000000u, img.GetRgba(0, 0));
        Assert.Equal(0xffff0000u, img.GetRgba(1, 1));
        Assert.Equal(0xff000000u, img.GetRgba(3, 3));
    }

    [Fact]
    public void Draw_places_source_at_offset_and_repeats()
    {
        var heap = new DisHeap(WordSize.Bits64);
        var d = heap.NewDisplay(6, 4);
        var dst = d.NewImage(DRect.Rect(0, 0, 6, 2), DrawChans.RGBA32, 0, unchecked((int)0x000000ff));
        var src = d.NewImage(DRect.Rect(0, 0, 2, 1), DrawChans.RGBA32, 1, unchecked((int)0x00ff00ff));
        src.SetRgba(0, 0, 0xffffffffu);
        src.SetRgba(1, 0, 0xffff0000u);

        DrawRenderer.Draw(dst, DRect.Rect(0, 0, 4, 1), src, null, new DPoint(1, 0), DrawOp.S);

        Assert.Equal(0xffff0000u, dst.GetRgba(0, 0));
        Assert.Equal(0xffffffffu, dst.GetRgba(1, 0));
        Assert.Equal(0xffff0000u, dst.GetRgba(2, 0));
        Assert.Equal(0xffffffffu, dst.GetRgba(3, 0));
    }

    [Fact]
    public void Replicated_color_source_fills_vertically()
    {
        var heap = new DisHeap(WordSize.Bits64);
        var d = heap.NewDisplay(64, 48);
        var dst = d.NewImage(DRect.Rect(0, 0, 64, 48), DrawChans.RGBA32, 0, unchecked((int)0xffffffff));
        var src = d.Color(unchecked((int)0xff0000ff));
        DrawRenderer.Draw(dst, dst.R, src, d.White, new DPoint(0, 0));
        Assert.Equal(0xffff0000u, dst.GetRgba(0, 0));
        Assert.Equal(0xffff0000u, dst.GetRgba(63, 47));
    }

    [Fact]
    public void Lines_ellipses_polygons_and_borders_are_pixel_exact()
    {
        var heap = new DisHeap(WordSize.Bits64);
        var d = heap.NewDisplay(16, 16);
        var img = d.NewImage(DRect.Rect(0, 0, 16, 16), DrawChans.RGBA32, 0, 0);
        uint red = 0xffff0000u;

        DrawRenderer.Line(img, new DPoint(1, 1), new DPoint(5, 1), red);
        Assert.Equal(red, img.GetRgba(3, 1));
        Assert.Equal(0u, img.GetRgba(3, 2));

        DrawRenderer.FillEllipse(img, new DPoint(10, 5), 3, 3, red);
        Assert.Equal(red, img.GetRgba(10, 5));
        Assert.Equal(red, img.GetRgba(7, 5));
        Assert.Equal(0u, img.GetRgba(6, 5));

        var tri = new[] { new DPoint(1, 10), new DPoint(6, 10), new DPoint(3, 14) };
        DrawRenderer.FillPoly(img, tri, red);
        Assert.Equal(red, img.GetRgba(3, 11));
        Assert.Equal(0u, img.GetRgba(1, 14));

        var border = d.NewImage(DRect.Rect(0, 0, 8, 8), DrawChans.RGBA32, 0, 0);
        DrawRenderer.Border(border, border.R, 2, red);
        Assert.Equal(red, border.GetRgba(0, 0));
        Assert.Equal(red, border.GetRgba(7, 7));
        Assert.Equal(0u, border.GetRgba(4, 4));
    }

    [Fact]
    public void Font_loads_metrics_and_renders_exact_glyph_pixels()
    {
        var heap = new DisHeap(WordSize.Bits64);
        var d = heap.NewDisplay(32, 16);
        var font = FontLoader.Open(d, Path.Combine(FixtureRoot, "fonts", "ascii.6x10.font"));

        Assert.Equal(10, font.Height);
        Assert.Equal(8, font.Ascent);
        Assert.Equal(18, font.Width("abc")); // ascii.6x10 advances are 6 px
        Assert.Equal(DRect.Rect(0, 0, 18, 10), font.BBox("abc"));

        var dst = d.NewImage(DRect.Rect(0, 0, 16, 12), DrawChans.RGBA32, 0, 0);
        var white = d.White;
        var end = DrawRenderer.Text(dst, new DPoint(0, 0), white, DPoint.Zero, font, "A");
        Assert.Equal(6, end.X);

        var sf = font.FindSubfont('A')!;
        var fc = sf.Chars['A' - sf.Min];
        int nextX = sf.Chars['A' - sf.Min + 1].X;
        int baseY = font.Ascent - sf.Ascent;
        for (int gy = 0; gy < fc.Bottom - fc.Top; gy++)
            for (int gx = 0; gx < nextX - fc.X; gx++)
            {
                uint expected = (sf.Bits.GetRgba(fc.X + gx, fc.Top + gy) >> 24) & 0xff;
                uint actual = (dst.GetRgba(fc.Left + gx, baseY + fc.Top + gy) >> 24) & 0xff;
                Assert.Equal(expected, actual);
            }
    }

    [Fact]
    public void Display_and_images_are_heap_objects()
    {
        var heap = new DisHeap(WordSize.Bits64);
        var d = heap.NewDisplay(4, 4);
        var standalone = d.NewImage(DRect.Rect(0, 0, 2, 2), DrawChans.RGBA32, 0, unchecked((int)0xffffffff));

        heap.Collect(d);
        Assert.True(heap.IsAlive(d));
        Assert.True(heap.IsAlive(d.Image));
        Assert.False(heap.IsAlive(standalone));
    }
}
