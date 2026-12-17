using DisVM;
using DisVM.Draw;

namespace DisVM.Tests;

public sealed class DrawTypesAndObjectsExtraTests
{
    [Fact]
    public void Point_arithmetic_equality_and_rect_containment()
    {
        var p = new DPoint(5, 7);
        var q = new DPoint(2, 3);
        Assert.Equal(new DPoint(7, 10), p.Add(q));
        Assert.Equal(new DPoint(3, 4), p.Sub(q));
        Assert.Equal(new DPoint(10, 14), p.Mul(2));
        Assert.Equal(new DPoint(2, 3), p.Div(2));
        Assert.True(p.Eq(new DPoint(5, 7)));
        Assert.False(p.Eq(new DPoint(5, 8)));
        Assert.False(p.Eq(new DPoint(6, 7)));
        var r = DRect.Rect(2, 3, 6, 8);
        Assert.True(new DPoint(2, 3).In(r));
        Assert.True(new DPoint(5, 7).In(r));
        Assert.False(new DPoint(1, 3).In(r));
        Assert.False(new DPoint(6, 3).In(r));
        Assert.False(new DPoint(2, 2).In(r));
        Assert.False(new DPoint(2, 8).In(r));
        Assert.Equal(4, r.Dx);
        Assert.Equal(5, r.Dy);
        Assert.Equal(new DPoint(4, 5), r.Size);
        Assert.True(r.Contains(new DPoint(2, 3)));
        Assert.False(r.Contains(new DPoint(6, 3)));
    }

    [Fact]
    public void Rect_canon_eq_inside_intersect_overlaps_combine_inset_clip()
    {
        var r = DRect.Rect(10, 20, 2, 6);
        Assert.Equal(DRect.Rect(2, 6, 10, 20), r.Canon());
        Assert.True(DRect.Rect(2, 6, 10, 20).Eq(DRect.Rect(2, 6, 10, 20)));
        Assert.False(DRect.Rect(2, 6, 10, 20).Eq(DRect.Rect(3, 6, 10, 20)));
        Assert.False(DRect.Rect(2, 6, 10, 20).Eq(DRect.Rect(2, 6, 10, 21)));

        var outer = DRect.Rect(0, 0, 10, 10);
        Assert.True(outer.Inside(DRect.Rect(0, 0, 10, 10)));
        Assert.True(DRect.Rect(1, 2, 9, 8).Inside(outer));
        Assert.False(outer.Inside(DRect.Rect(1, 0, 10, 10)));
        Assert.False(outer.Inside(DRect.Rect(0, 1, 10, 10)));
        Assert.False(outer.Inside(DRect.Rect(0, 0, 9, 10)));
        Assert.False(outer.Inside(DRect.Rect(0, 0, 10, 9)));

        Assert.Equal(DRect.Rect(5, 5, 10, 10), outer.Intersect(DRect.Rect(5, 5, 20, 20)));
        Assert.Equal(DRect.Rect(10, 10, 10, 10), outer.Intersect(DRect.Rect(10, 10, 20, 20)));
        Assert.Equal(DRect.Rect(0, 0, 0, 0), outer.Intersect(DRect.Rect(11, 11, 20, 20)));
        Assert.Equal(DRect.Rect(0, 0, 0, 0), outer.Intersect(DRect.Rect(5, 11, 20, 20)));
        Assert.Equal(DRect.Rect(0, 0, 0, 0), outer.Intersect(DRect.Rect(11, 5, 20, 20)));

        Assert.True(outer.Overlaps(DRect.Rect(9, 9, 20, 20)));
        Assert.False(outer.Overlaps(DRect.Rect(10, 0, 20, 10)));
        Assert.False(outer.Overlaps(DRect.Rect(0, 10, 10, 20)));
        Assert.False(outer.Overlaps(DRect.Rect(20, 20, 30, 30)));

        Assert.Equal(DRect.Rect(0, 0, 20, 20), outer.Combine(DRect.Rect(5, 5, 20, 20)));
        Assert.Equal(DRect.Rect(1, 2, 11, 12), outer.AddPt(new DPoint(1, 2)));
        Assert.Equal(DRect.Rect(-1, -2, 9, 8), outer.SubPt(new DPoint(1, 2)));
        Assert.Equal(DRect.Rect(2, 2, 8, 8), outer.Inset(2));

        var (clip, clipped) = outer.Clip(DRect.Rect(2, 3, 8, 7));
        Assert.True(clipped);
        Assert.Equal(DRect.Rect(2, 3, 8, 7), clip);
        var (same, notClipped) = outer.Clip(DRect.Rect(0, 0, 10, 10));
        Assert.False(notClipped);
        Assert.Equal(outer, same);
    }

    [Fact]
    public void Chans_depth_alpha_bytes_per_line_from_string_and_tostring()
    {
        Assert.Equal(1, DrawChans.Grey1.Depth);
        Assert.Equal(2, DrawChans.Grey2.Depth);
        Assert.Equal(4, DrawChans.Grey4.Depth);
        Assert.Equal(8, DrawChans.Grey8.Depth);
        Assert.Equal(8, DrawChans.CMap8.Depth);
        Assert.Equal(16, DrawChans.RGB15.Depth);
        Assert.Equal(16, DrawChans.RGB16.Depth);
        Assert.Equal(24, DrawChans.RGB24.Depth);
        Assert.Equal(32, DrawChans.RGBA32.Depth);
        Assert.Equal(32, DrawChans.ARGB32.Depth);
        Assert.Equal(32, DrawChans.XRGB32.Depth);

        Assert.False(DrawChans.Grey8.HasAlpha);
        Assert.False(DrawChans.RGB24.HasAlpha);
        Assert.True(DrawChans.RGBA32.HasAlpha);
        Assert.True(DrawChans.ARGB32.HasAlpha);
        Assert.False(DrawChans.XRGB32.HasAlpha);
        // Alpha channel in each of the four byte positions.
        Assert.True(new DrawChans((DrawChans.CAlpha << 4 | 8)).HasAlpha);
        Assert.True(new DrawChans((DrawChans.CAlpha << 4 | 8) << 8).HasAlpha);
        Assert.True(new DrawChans((DrawChans.CAlpha << 4 | 8) << 16).HasAlpha);
        Assert.True(new DrawChans((DrawChans.CAlpha << 4 | 8) << 24).HasAlpha);
        Assert.False(new DrawChans(0).HasAlpha);

        Assert.Equal(9, DrawChans.BytesPerLine(DRect.Rect(0, 0, 9, 1), 8));
        Assert.Equal(8, DrawChans.BytesPerLine(DRect.Rect(1, 0, 9, 1), 8));
        Assert.Equal(2, DrawChans.BytesPerLine(DRect.Rect(-2, 0, 4, 1), 1));
        Assert.Equal(5, DrawChans.BytesPerLine(DRect.Rect(-1, 0, 4, 1), 8));
        Assert.Equal(10, DrawChans.BytesPerLine(DRect.Rect(10, 0, 20, 1), 8));
        Assert.Equal(8, DrawChans.BytesPerLine(DRect.Rect(-8, 0, 0, 1), 8));

        var map = new (string S, DrawChans C, string Out)[]
        {
            ("k1", DrawChans.Grey1, "k1"), ("g1", DrawChans.Grey1, "k1"),
            ("k2", DrawChans.Grey2, "k2"), ("g2", DrawChans.Grey2, "k2"),
            ("k4", DrawChans.Grey4, "k4"), ("g4", DrawChans.Grey4, "k4"),
            ("k8", DrawChans.Grey8, "k8"), ("g8", DrawChans.Grey8, "k8"),
            ("m8", DrawChans.CMap8, "m8"),
            ("rgb", DrawChans.RGB24, "rgb"), ("rgba", DrawChans.RGBA32, "rgba"),
            ("argb", DrawChans.ARGB32, "argb"), ("xrgb", DrawChans.XRGB32, "xrgb"),
        };
        foreach (var (s, c, o) in map)
        {
            Assert.Equal(c, DrawChans.FromString(s));
            Assert.Equal(o, c.ToString());
        }
        Assert.Equal("0x00000000", new DrawChans(0).ToString());
        Assert.Equal("0x12345678", new DrawChans(0x12345678).ToString());
        var ex = Assert.Throws<NotSupportedException>(() => DrawChans.FromString("zz"));
        Assert.Equal("unsupported Draw chans 'zz'", ex.Message);
    }

    [Fact]
    public void DisImage_pixels_color_conversion_pack_and_display_helpers()
    {
        var heap = new DisHeap(WordSize.Bits64);
        var d = heap.NewDisplay(16, 16);
        Assert.Equal(16, d.Rect.Max.X);
        Assert.Equal("", d.Image.Name);
        var img = d.NewImage(DRect.Rect(2, 3, 6, 6), DrawChans.RGBA32, 0, 0);
        Assert.Equal("", img.Name);
        img.Name = "pic";
        Assert.Equal("pic", img.Name);
        Assert.Equal(0u, img.GetRgba(1, 3));
        Assert.Equal(0u, img.GetRgba(2, 2));
        Assert.Equal(0u, img.GetRgba(6, 3));
        Assert.Equal(0u, img.GetRgba(6, 5));
        Assert.Equal(0u, img.GetRgba(2, 6));
        Assert.Equal(0u, img.GetRgba(5, 6));
        img.SetRgba(1, 3, 0x11111111u);
        img.SetRgba(2, 2, 0x22222222u);
        img.SetRgba(6, 3, 0x33333333u);
        img.SetRgba(2, 6, 0x44444444u);
        Assert.Equal(0u, img.GetRgba(2, 3));
        img.SetRgba(2, 3, 0x12345678u);
        img.SetPixel(new DPoint(5, 5), 0xAABBCCDDu);
        Assert.Equal(0x12345678u, img.GetPixel(new DPoint(2, 3)));
        Assert.Equal(0xAABBCCDDu, img.GetRgba(5, 5));
        Assert.Equal(new uint[] { 0x12345678u, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0xAABBCCDDu }, img.ToRgbaArray());
        var clone = img.ToRgbaArray();
        clone[0] = 0;
        Assert.Equal(0x12345678u, img.GetRgba(2, 3));

        foreach (var (c, expectedRgba) in new (int, uint)[]
        {
            (0x12345678, 0x78123456u),
            (unchecked((int)0xff00ff00), 0x00ff00ffu),
            (0x01020304, 0x04010203u),
            (-1, 0xffffffffu),
        })
        {
            Assert.Equal(expectedRgba, DisImage.ColorToRgba(c));
            Assert.Equal(c, DisImage.RgbaToColor(expectedRgba));
        }

        var rgb24 = d.NewImage(DRect.Rect(0, 0, 1, 1), DrawChans.RGB24, 0, 0);
        var xrgb = d.NewImage(DRect.Rect(0, 0, 1, 1), DrawChans.XRGB32, 0, 0);
        var rgbaImg = d.NewImage(DRect.Rect(0, 0, 1, 1), DrawChans.RGBA32, 0, 0);
        var argbImg = d.NewImage(DRect.Rect(0, 0, 1, 1), DrawChans.ARGB32, 0, 0);
        var grey = d.NewImage(DRect.Rect(0, 0, 1, 1), DrawChans.Grey8, 0, 0);
        Assert.Equal(0xff123456u, rgb24.Pack(0x80123456u));
        Assert.Equal(0xff123456u, xrgb.Pack(0x80123456u));
        Assert.Equal(0x80123456u, rgbaImg.Pack(0x80123456u));
        Assert.Equal(0x80123456u, argbImg.Pack(0x80123456u));
        Assert.Equal(0x80123456u, grey.Pack(0x80123456u));

        var color = d.Color(unchecked((int)0x80123456u));
        Assert.Equal(DisImage.ColorToRgba(unchecked((int)0x80123456u)), color.GetRgba(0, 0));
        var rgb = d.Rgb(0x12, 0x34, 0x56);
        Assert.Equal(0xff123456u, rgb.GetRgba(0, 0));
        Assert.Same(d.Image, d.NamedImage("screen"));
        Assert.Null(d.NamedImage("other"));
        Assert.Same(d, d.Image.Display);
    }

    [Fact]
    public void Font_subfont_lookup_width_bbox_and_advance_edges()
    {
        var heap = new DisHeap(WordSize.Bits64);
        var d = heap.NewDisplay(8, 8);
        var bits = d.NewImage(DRect.Rect(0, 0, 4, 4), DrawChans.RGBA32, 0, 0);
        var font = new DisFont("test", 12, 9, d);
        var low = new DisSubfont(65, 67, 10, 8, bits,
            new[] { new FontChar(0, 0, 1, 0, 2), new FontChar(2, 0, 1, 0, 3), new FontChar(5, 0, 1, 0, 4), new FontChar(9, 0, 1, 0, 0) }, "low");
        var high = new DisSubfont(100, 105, 10, 8, bits,
            new[] { new FontChar(0, 0, 1, 0, 5), new FontChar(5, 0, 1, 0, 6) }, "high");
        font.Subfonts.Add(low);
        font.Subfonts.Add(high);
        Assert.Same(low, font.FindSubfont(65));
        Assert.Same(low, font.FindSubfont(67));
        Assert.Null(font.FindSubfont(64));
        Assert.Same(high, font.FindSubfont(100));
        Assert.Null(font.FindSubfont(106));
        Assert.Null(font.FindSubfont(200));

        Assert.Equal(2, low.Advance(65));
        Assert.Equal(3, low.Advance(66));
        Assert.Equal(0, low.Advance(64));
        Assert.Equal(0, low.Advance(70));
        Assert.Equal(0, low.Advance(65 - 100));

        Assert.Equal(9, font.Width("ABC"));
        Assert.Equal(7, font.Width("A\u0064")); // A width2 + d width5
        Assert.Equal(2, font.Width("A\u00e9")); // unknown rune skipped
        Assert.Equal(DRect.Rect(0, 0, 9, 12), font.BBox("ABC"));
    }

    [Fact]
    public void Font_advance_upper_bound_returns_zero()
    {
        var heap = new DisHeap(WordSize.Bits64);
        var d = heap.NewDisplay(4, 4);
        var img = d.NewImage(DRect.Rect(0, 0, 4, 4), DrawChans.RGBA32, 0, 0);
        var font = new DisFont("f", 6, 5, d);
        font.Subfonts.Add(new DisSubfont(65, 67, 1, 1, img, new[]
        {
            new FontChar(0, 0, 1, 0, 3),
            new FontChar(3, 0, 1, 0, 4),
            new FontChar(7, 0, 1, 0, 5),
        }, "s"));
        Assert.Equal(0, font.Subfonts[0].Advance(64));
        Assert.Equal(3, font.Subfonts[0].Advance(65));
        Assert.Equal(4, font.Subfonts[0].Advance(66));
        Assert.Equal(5, font.Subfonts[0].Advance(67));
        Assert.Equal(0, font.Subfonts[0].Advance(68)); // i == Chars.Length
    }
}
