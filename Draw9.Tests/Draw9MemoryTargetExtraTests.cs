using Draw9;

namespace Draw9.Tests;

public sealed class Draw9MemoryTargetExtraTests
{
    private static Draw9Rect R(int x0, int y0, int x1, int y1) => new(x0, y0, x1, y1);
    private static Draw9Point P(int x, int y) => new(x, y);

    private static Draw9MemoryTarget NewTarget(int w = 8, int h = 8) =>
        Draw9MemoryTarget.Create(w, h);

    private static void Alloc(Draw9MemoryTarget t, uint id, int w, int h,
        uint color = 0, int repl = 0, Draw9Rect? clip = null, Draw9Rect? rect = null)
    {
        var r = rect ?? R(0, 0, w, h);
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

    [Fact]
    public void Create_and_invalid_ids()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Draw9MemoryTarget.Create(0, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => Draw9MemoryTarget.Create(2, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Draw9MemoryTarget.Create(-1, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => Draw9MemoryTarget.Create(2, -1));

        var t = NewTarget();
        Assert.Equal(-1, t.ImageAlloc(64, 0, 0, Draw9Constants.RGBA32, 0, R(0, 0, 1, 1), R(0, 0, 1, 1), 0));
        Assert.Equal(-1, t.ImageFree(64));
        Assert.Equal(-1, t.ImageInfo(64, out var r, out uint chan));
        Assert.Equal(default, r);
        Assert.Equal(0u, chan);
        Assert.Equal(-1, t.ImageClip(64, 0, R(0, 0, 1, 1)));
        Assert.Equal(-1, t.ImageWrite(64, R(0, 0, 1, 1), new byte[4]));
        Assert.Equal(-1, t.ImageRead(64, R(0, 0, 1, 1), new byte[4]));
        Assert.Equal(-1, t.Draw(64, 0, 0, R(0, 0, 1, 1), P(0, 0), P(0, 0), Draw9Op.SoverD));
        Assert.Equal(-1, t.Draw(0, 64, 0, R(0, 0, 1, 1), P(0, 0), P(0, 0), Draw9Op.SoverD));
        Assert.Equal(-1, t.Draw(0, 0, 64, R(0, 0, 1, 1), P(0, 0), P(0, 0), Draw9Op.SoverD));
        Assert.Equal(-1, t.Line(64, P(0, 0), P(1, 0), 0, 0, 0, 0, P(0, 0), Draw9Op.SoverD));
        Assert.Equal(-1, t.Line(0, P(0, 0), P(1, 0), 0, 0, 0, 64, P(0, 0), Draw9Op.SoverD));
        Assert.Equal(-1, t.Ellipse(64, 0, P(0, 0), 1, 1, 0, P(0, 0), 0, 0, Draw9Op.SoverD));
        Assert.Equal(0u, t.Pixel(64, 0, 0));
        Assert.Null(t.Pixels(64, out int w, out int h));
        Assert.Equal(0, w);
        Assert.Equal(0, h);
        Assert.False(t.Dirty);
        Assert.Equal(0, t.Visible());
        Assert.True(t.Dirty);
    }

    [Fact]
    public void Allocation_dimensions_clip_repl_and_info()
    {
        var t = NewTarget(8, 8);
        Assert.Equal(-1, t.ImageAlloc(1, 0, 0, Draw9Constants.RGBA32, 0, R(0, 0, 0, 2), R(0, 0, 1, 1), 0));
        Assert.Equal(-1, t.ImageAlloc(1, 0, 0, Draw9Constants.RGBA32, 0, R(0, 0, 2, 0), R(0, 0, 1, 1), 0));
        Assert.Equal(-1, t.ImageAlloc(1, 0, 0, Draw9Constants.RGBA32, 0, R(2, 2, 1, 4), R(0, 0, 1, 1), 0));
        Assert.Equal(0, t.ImageAlloc(1, 0, 0, Draw9Constants.RGBA32, 0,
            R(2, 3, 5, 7), R(0, 0, 3, 4), 0x11223344));
        Assert.Equal(0, t.ImageInfo(1, out var r, out uint chan));
        Assert.Equal(R(2, 3, 5, 7), r);
        Assert.Equal(Draw9Constants.RGBA32, chan);
        Assert.NotNull(t.Pixels(1, out int w, out int h));
        Assert.Equal(3, w);
        Assert.Equal(4, h);
        Assert.Equal(0x11223344u, t.Pixel(1, 0, 0));
        Assert.Equal(0x11223344u, t.Pixel(1, 2, 3));
        Assert.Equal(0u, t.Pixel(1, -1, 0));
        Assert.Equal(0u, t.Pixel(1, 0, -1));
        Assert.Equal(0u, t.Pixel(1, 3, 0));
        Assert.Equal(0u, t.Pixel(1, 0, 4));
        Assert.Equal(0x11223344u, t.Pixel(1, 1, 1));

        // An empty clip falls back to the image rect; either empty axis triggers the fallback.
        var t2 = NewTarget(6, 6);
        Alloc(t2, 1, 4, 4, 0, clip: R(0, 0, 4, 4));
        Alloc(t2, 2, 4, 4, 0, clip: R(2, 2, 2, 4));
        Alloc(t2, 3, 4, 4, 0, clip: R(2, 0, 2, 4));
        Alloc(t2, 4, 4, 4, 0, clip: R(0, 0, 4, 4));
        Assert.Equal(0, t2.ImageAlloc(9, 0, 0, Draw9Constants.RGBA32, 0,
            R(0, 0, 1, 1), R(0, 0, 1, 1), 0xFFFFFFFF));
        const uint solid = 9;
        Assert.Equal(0, t2.Draw(2, solid, 0, R(0, 0, 4, 4), P(0, 0), P(0, 0), Draw9Op.SoverD));
        Assert.Equal(0xFFFFFFFFu, t2.Pixel(2, 0, 0));
        Assert.Equal(0, t2.Draw(3, solid, 0, R(0, 0, 4, 4), P(0, 0), P(0, 0), Draw9Op.SoverD));
        Assert.Equal(0xFFFFFFFFu, t2.Pixel(3, 0, 0));

        // Non-empty clips restrict drawing and can be replaced.
        var t3 = NewTarget(6, 6);
        Alloc(t3, 1, 4, 4, 0, clip: R(1, 1, 3, 3));
        Alloc(t3, 2, 1, 1, 0xFFFF00FFu);
        Assert.Equal(0, t3.Draw(1, 2, 0, R(0, 0, 4, 4), P(0, 0), P(0, 0), Draw9Op.SoverD));
        Assert.Equal(0xFFFF00FFu, t3.Pixel(1, 1, 1));
        Assert.Equal(0xFFFF00FFu, t3.Pixel(1, 2, 2));
        Assert.Equal(0u, t3.Pixel(1, 0, 0));
        Assert.Equal(0u, t3.Pixel(1, 3, 1));
        Assert.Equal(0, t3.ImageClip(1, 0, R(0, 0, 1, 1)));
        Assert.Equal(0, t3.Draw(1, 2, 0, R(0, 0, 4, 4), P(0, 0), P(0, 0), Draw9Op.SoverD));
        Assert.Equal(0xFFFF00FFu, t3.Pixel(1, 0, 0));
        Assert.Equal(0xFFFF00FFu, t3.Pixel(1, 1, 1));
        Alloc(t3, 3, 1, 1, 0xFF00FFFFu);
        Assert.Equal(0, t3.Draw(1, 3, 0, R(0, 0, 4, 4), P(0, 0), P(0, 0), Draw9Op.SoverD));
        Assert.Equal(0xFF00FFFFu, t3.Pixel(1, 0, 0));
        Assert.Equal(0xFFFF00FFu, t3.Pixel(1, 1, 1));

        // Free clears pixels and invalidates the image; freeing twice is harmless.
        Assert.Equal(0, t3.ImageFree(1));
        Assert.Equal(-1, t3.ImageInfo(1, out _, out _));
        Assert.Equal(0, t3.ImageFree(1));

        // Invalid image allocs return -1.
        Assert.Equal(-1, t.ImageAlloc(1, 0, 0, Draw9Constants.RGBA32, 0, R(0, 0, 0, 0), R(0, 0, 1, 1), 0));
    }

    [Fact]
    public void Image_write_and_read_validate_bounds_and_round_trip()
    {
        var t = NewTarget(4, 4);
        Alloc(t, 1, 4, 4);
        var bytes = Enumerable.Range(1, 64).Select(i => (byte)i).ToArray();
        Assert.Equal(0, t.ImageWrite(1, R(0, 0, 4, 4), bytes));
        Assert.Equal(0x01020304u, t.Pixel(1, 0, 0));
        Assert.Equal(0x3D3E3F40u, t.Pixel(1, 3, 3));
        var read = new byte[64];
        Assert.Equal(0, t.ImageRead(1, R(0, 0, 4, 4), read));
        Assert.Equal(bytes, read);

        // Non-zero origin exercises the width/height and offset arithmetic.
        Alloc(t, 2, 4, 4);
        Assert.Equal(0, t.ImageWrite(2, R(1, 2, 3, 4), bytes[..16]));
        Assert.Equal(0x01020304u, t.Pixel(2, 1, 2));
        Assert.Equal(0x0D0E0F10u, t.Pixel(2, 2, 3));
        Assert.Equal(0u, t.Pixel(2, 0, 0));
        var partial = new byte[16];
        Assert.Equal(0, t.ImageRead(2, R(1, 2, 3, 4), partial));
        Assert.Equal(bytes[..16], partial);

        foreach (var bad in new[]
        {
            R(-1, 0, 1, 1), R(0, -1, 1, 1), R(0, 0, 5, 1), R(0, 0, 1, 5),
            R(3, 0, 1, 2), R(0, 3, 2, 1),
        })
        {
            Assert.Equal(-1, t.ImageWrite(2, bad, new byte[16]));
            Assert.Equal(-1, t.ImageRead(2, bad, new byte[16]));
        }

        Assert.Equal(-1, t.ImageWrite(2, R(0, 0, 2, 2), new byte[15]));
        Assert.Equal(-1, t.ImageRead(2, R(0, 0, 2, 2), new byte[15]));
        Assert.Equal(-1, t.ImageWrite(2, R(0, 0, 2, 2), new byte[17]));
        Assert.Equal(-1, t.ImageRead(2, R(0, 0, 2, 2), new byte[17]));
        Assert.Equal(-1, t.ImageWrite(2, R(0, 0, 2, 2), new byte[15]));

        // Zero width/height is allowed with an empty payload.
        Assert.Equal(0, t.ImageWrite(2, R(1, 1, 1, 2), ReadOnlySpan<byte>.Empty));
        Assert.Equal(0, t.ImageWrite(2, R(1, 1, 2, 1), ReadOnlySpan<byte>.Empty));
        Assert.Equal(0, t.ImageRead(2, R(1, 1, 1, 2), Span<byte>.Empty));
        Assert.Equal(0, t.ImageRead(2, R(1, 1, 2, 1), Span<byte>.Empty));

        Assert.Equal(-1, t.ImageWrite(99, R(0, 0, 1, 1), new byte[4]));
        Assert.Equal(-1, t.ImageRead(99, R(0, 0, 1, 1), new byte[4]));
    }

    [Fact]
    public void Over_compose_mask_and_literal_alpha_values()
    {
        var t = NewTarget();
        Alloc(t, 1, 4, 4, 0);
        Alloc(t, 2, 1, 1, 0xC8643280u); // sr=200 sg=100 sb=50 sa=128
        Assert.Equal(0, t.ImageWrite(1, R(0, 0, 1, 1), new byte[] { 0x28, 0x50, 0x78, 0xC0 }));
        Assert.Equal(0, t.Draw(1, 2, 0, R(0, 0, 1, 1), P(0, 0), P(0, 0), Draw9Op.SoverD));
        Assert.Equal(0x835B50DFu, t.Pixel(1, 0, 0));

        // Same source through an OF pattern op falls back to Over.
        Assert.Equal(0, t.ImageWrite(1, R(0, 0, 1, 1), new byte[] { 0x28, 0x50, 0x78, 0xC0 }));
        Assert.Equal(0, t.Draw(1, 2, 0, R(0, 0, 1, 1), P(0, 0), P(0, 0), Draw9Op.DoverS));
        Assert.Equal(0x835B50DFu, t.Pixel(1, 0, 0));

        // Mask alpha 128 scales the source alpha before composing.
        Alloc(t, 3, 1, 1, 0x80808080u);
        Assert.Equal(0, t.ImageWrite(1, R(0, 0, 1, 1), new byte[] { 0x28, 0x50, 0x78, 0xC0 }));
        Assert.Equal(0, t.Draw(1, 2, 3, R(0, 0, 1, 1), P(0, 0), P(0, 0), Draw9Op.S));
        Assert.Equal(0x595662CFu, t.Pixel(1, 0, 0));

        // A zero-alpha mask leaves the destination even for Clear.
        Alloc(t, 4, 1, 1, 0x00000000u);
        Assert.Equal(0, t.ImageWrite(1, R(0, 0, 1, 1), new byte[] { 0x11, 0x22, 0x33, 0x44 }));
        Assert.Equal(0, t.Draw(1, 2, 4, R(0, 0, 1, 1), P(0, 0), P(0, 0), Draw9Op.Clear));
        Assert.Equal(0x11223344u, t.Pixel(1, 0, 0));

        // D leaves the destination, Clear zeroes, S with opaque source replaces,
        // and S with translucent source blends.
        Assert.Equal(0, t.ImageWrite(1, R(0, 0, 1, 1), new byte[] { 0x11, 0x22, 0x33, 0x44 }));
        Assert.Equal(0, t.Draw(1, 2, 0, R(0, 0, 1, 1), P(0, 0), P(0, 0), Draw9Op.D));
        Assert.Equal(0x11223344u, t.Pixel(1, 0, 0));
        Assert.Equal(0, t.Draw(1, 2, 0, R(0, 0, 1, 1), P(0, 0), P(0, 0), Draw9Op.Clear));
        Assert.Equal(0u, t.Pixel(1, 0, 0));
        Assert.Equal(0, t.Draw(1, 2, 0, R(0, 0, 1, 1), P(0, 0), P(0, 0), Draw9Op.S));
        Assert.Equal(0xC8643280u, t.Pixel(1, 0, 0));

        Alloc(t, 5, 1, 1, 0x112233FFu);
        Alloc(t, 6, 1, 1, 0x12345680u);
        Assert.Equal(0, t.Draw(1, 6, 0, R(0, 0, 1, 1), P(0, 0), P(0, 0), Draw9Op.S));
        Assert.NotEqual(0x112233FFu, t.Pixel(1, 0, 0));
        Assert.NotEqual(0x12345680u, t.Pixel(1, 0, 0));

        // Source/destination/mask aliasing and empty source alpha.
        Alloc(t, 7, 1, 1, 0xFF000000u);
        Assert.Equal(0, t.ImageWrite(1, R(0, 0, 1, 1), new byte[] { 0x11, 0x22, 0x33, 0xFF }));
        Assert.Equal(0, t.Draw(1, 7, 0, R(0, 0, 1, 1), P(0, 0), P(0, 0), Draw9Op.S));
        Assert.Equal(0x112233FFu, t.Pixel(1, 0, 0));
        Assert.Equal(0, t.Draw(1, 6, 0, R(0, 0, 0, 0), P(0, 0), P(0, 0), Draw9Op.S));
        Assert.Equal(-1, t.Draw(1, 99, 0, R(0, 0, 1, 1), P(0, 0), P(0, 0), Draw9Op.SoverD));
    }

    [Fact]
    public void Replicated_source_tiling_and_negative_sampling()
    {
        var t = NewTarget(6, 4);
        Alloc(t, 1, 4, 4, 0);
        Alloc(t, 2, 2, 2, 0, repl: 1);
        var a = 0xAA0000FFu; var b = 0x00BB00FFu;
        var c = 0x0000CCFFu; var d = 0xDDDDDDFFu;
        WritePixels(t, 2, 2, 2, new[] { a, b, c, d });

        // sp=(-1,-1) tiles from the bottom-right corner.
        Assert.Equal(0, t.Draw(1, 2, 0, R(0, 0, 4, 4), P(-1, -1), P(0, 0), Draw9Op.S));
        Assert.Equal(d, t.Pixel(1, 0, 0));
        Assert.Equal(c, t.Pixel(1, 1, 0));
        Assert.Equal(d, t.Pixel(1, 2, 0));
        Assert.Equal(b, t.Pixel(1, 0, 1));
        Assert.Equal(a, t.Pixel(1, 1, 1));
        Assert.Equal(d, t.Pixel(1, 0, 2));

        // Sampling exactly at W/H wraps; sampling beyond wraps by modulo.
        var t2 = NewTarget(4, 4);
        Alloc(t2, 1, 4, 4, 0);
        Alloc(t2, 2, 2, 2, 0, repl: 1);
        WritePixels(t2, 2, 2, 2, new[] { a, b, c, d });
        Assert.Equal(0, t2.Draw(1, 2, 0, R(0, 0, 2, 2), P(2, 0), P(0, 0), Draw9Op.S));
        Assert.Equal(a, t2.Pixel(1, 0, 0));
        Assert.Equal(c, t2.Pixel(1, 0, 1));
        var t2b = NewTarget(4, 4);
        Alloc(t2b, 1, 4, 4, 0);
        Alloc(t2b, 2, 2, 2, 0, repl: 1);
        WritePixels(t2b, 2, 2, 2, new[] { a, b, c, d });
        Assert.Equal(0, t2b.Draw(1, 2, 0, R(0, 0, 2, 2), P(0, 2), P(0, 0), Draw9Op.S));
        Assert.Equal(a, t2b.Pixel(1, 0, 0));
        Assert.Equal(c, t2b.Pixel(1, 0, 1));

        // A non-replicated source returns transparent outside its bounds.
        var t3 = NewTarget(4, 4);
        Alloc(t3, 1, 4, 4, 0);
        Alloc(t3, 2, 2, 2, 0, repl: 0);
        WritePixels(t3, 2, 2, 2, new[] { a, b, c, d });
        Assert.Equal(0, t3.Draw(1, 2, 0, R(0, 0, 2, 2), P(-1, 0), P(0, 0), Draw9Op.S));
        Assert.Equal(0u, t3.Pixel(1, 0, 0));
        Assert.Equal(a, t3.Pixel(1, 1, 0));

        // A 1x1 image is treated as a paint source even with repl=0; 1x2 and 2x1 are not.
        var t4 = NewTarget(4, 4);
        Alloc(t4, 1, 4, 4, 0);
        Alloc(t4, 2, 1, 1, 0, repl: 0);
        Assert.Equal(0, t4.ImageWrite(2, R(0, 0, 1, 1), new byte[] { 0xAA, 0xBB, 0xCC, 0xFF }));
        Assert.Equal(0, t4.Draw(1, 2, 0, R(0, 0, 3, 3), P(2, 2), P(0, 0), Draw9Op.S));
        Assert.Equal(0xAABBCCFFu, t4.Pixel(1, 0, 0));
        Assert.Equal(0xAABBCCFFu, t4.Pixel(1, 2, 2));

        var t5 = NewTarget(4, 4);
        Alloc(t5, 1, 4, 4, 0);
        Alloc(t5, 2, 1, 2, 0, repl: 0);
        WritePixels(t5, 2, 1, 2, new[] { a, c });
        Assert.Equal(0, t5.Draw(1, 2, 0, R(0, 0, 2, 1), P(0, 0), P(0, 0), Draw9Op.S));
        Assert.Equal(a, t5.Pixel(1, 0, 0));
        Assert.Equal(0u, t5.Pixel(1, 1, 0));
        var t6 = NewTarget(4, 4);
        Alloc(t6, 1, 4, 4, 0);
        Alloc(t6, 2, 2, 1, 0, repl: 0);
        WritePixels(t6, 2, 2, 1, new[] { a, b });
        Assert.Equal(0, t6.Draw(1, 2, 0, R(0, 0, 1, 2), P(0, 0), P(0, 0), Draw9Op.S));
        Assert.Equal(a, t6.Pixel(1, 0, 0));
        Assert.Equal(0u, t6.Pixel(1, 0, 1));
    }

    private static bool DrawsInside(bool clip)
    {
        var t = NewTarget(4, 4);
        Alloc(t, 1, 4, 4, 0, clip: clip ? R(1, 1, 3, 3) : R(0, 0, 4, 4));
        Alloc(t, 2, 1, 1, 0xFFFFFFFFu);
        Assert.Equal(0, t.Draw(1, 2, 0, R(0, 0, 4, 4), P(0, 0), P(0, 0), Draw9Op.S));
        return t.Pixel(1, 1, 1) == 0xFFFFFFFFu;
    }

    [Fact]
    public void Clip_edges_and_self_copy_and_rect_intersection()
    {
        var t = NewTarget(6, 6);
        Alloc(t, 1, 4, 4, 0, clip: R(1, 1, 3, 3));
        Alloc(t, 2, 1, 1, 0xFFFFFFFFu);
        Assert.Equal(0, t.Draw(1, 2, 0, R(0, 0, 4, 4), P(0, 0), P(0, 0), Draw9Op.S));
        Assert.Equal(0xFFFFFFFFu, t.Pixel(1, 1, 1));
        Assert.Equal(0xFFFFFFFFu, t.Pixel(1, 2, 2));
        Assert.Equal(0u, t.Pixel(1, 0, 0));
        Assert.Equal(0u, t.Pixel(1, 0, 1));
        Assert.Equal(0u, t.Pixel(1, 1, 0));
        Assert.Equal(0u, t.Pixel(1, 3, 1));
        Assert.Equal(0u, t.Pixel(1, 1, 3));

        // Inverted rectangles return 0 and change nothing; clipped intersections
        // only touch the destination clip.
        var t2 = NewTarget(6, 6);
        Alloc(t2, 1, 4, 4, 0, clip: R(1, 1, 3, 3));
        Alloc(t2, 2, 1, 1, 0xFFFFFFFFu);
        Assert.Equal(0, t2.Draw(1, 2, 0, R(2, 0, 1, 1), P(0, 0), P(0, 0), Draw9Op.S));
        Assert.Equal(0, t2.Draw(1, 2, 0, R(0, 2, 1, 1), P(0, 0), P(0, 0), Draw9Op.S));
        Assert.Equal(0, t2.Draw(1, 2, 0, R(0, 0, 4, 4), P(0, 0), P(0, 0), Draw9Op.S));
        Assert.Equal(0u, t2.Pixel(1, 0, 0));
        Assert.Equal(0xFFFFFFFFu, t2.Pixel(1, 1, 1));
        Assert.Equal(0xFFFFFFFFu, t2.Pixel(1, 2, 2));
        Assert.Equal(0u, t2.Pixel(1, 3, 3));

        // Overlapping self-copy snapshots the source before writing.
        var t3 = NewTarget(4, 1);
        Alloc(t3, 1, 4, 1);
        WritePixels(t3, 1, 4, 1, new[] { 0xAA0000FFu, 0x00BB00FFu, 0x0000CCFFu, 0xFFFF00FFu });
        Assert.Equal(0, t3.Draw(1, 1, 0, R(1, 0, 4, 1), P(0, 0), P(0, 0), Draw9Op.S));
        Assert.Equal(0xAA0000FFu, t3.Pixel(1, 0, 0));
        Assert.Equal(0xAA0000FFu, t3.Pixel(1, 1, 0));
        Assert.Equal(0x00BB00FFu, t3.Pixel(1, 2, 0));
        Assert.Equal(0x0000CCFFu, t3.Pixel(1, 3, 0));

        // Non-zero destination origin and non-zero source offset sample correctly.
        var t4 = NewTarget(6, 6);
        Alloc(t4, 1, 4, 4, 0);
        Alloc(t4, 2, 2, 2, 0);
        WritePixels(t4, 2, 2, 2, new[]
        {
            0x010203FFu, 0x040506FFu,
            0x070809FFu, 0x0A0B0CFFu,
        });
        Assert.Equal(0, t4.Draw(1, 2, 0, R(1, 1, 4, 4), P(1, 1), P(0, 0), Draw9Op.S));
        Assert.Equal(0u, t4.Pixel(1, 0, 0));
        Assert.Equal(0x0A0B0CFFu, t4.Pixel(1, 1, 1));
        Assert.Equal(0u, t4.Pixel(1, 2, 1));
        Assert.Equal(0u, t4.Pixel(1, 3, 3));

        var t5 = NewTarget(4, 4);
        Alloc(t5, 1, 4, 4, 0);
        Alloc(t5, 2, 2, 2, 0);
        WritePixels(t5, 2, 2, 2, new[]
        {
            0x010203FFu, 0x040506FFu,
            0x070809FFu, 0x0A0B0CFFu,
        });
        Assert.Equal(0, t5.Draw(1, 2, 0, R(0, 0, 2, 2), P(0, 0), P(0, 0), Draw9Op.SoverD));
        Assert.Equal(0x010203FFu, t5.Pixel(1, 0, 0));
        Assert.Equal(0x040506FFu, t5.Pixel(1, 1, 0));
        Assert.Equal(0x070809FFu, t5.Pixel(1, 0, 1));
        Assert.Equal(0x0A0B0CFFu, t5.Pixel(1, 1, 1));

        // Mask source coordinates start at mp.
        var t6 = NewTarget(4, 4);
        Alloc(t6, 1, 4, 4, 0);
        Alloc(t6, 2, 1, 1, 0xFFFFFFFFu);
        Alloc(t6, 3, 2, 2, 0);
        WritePixels(t6, 3, 2, 2, new[]
        {
            0xFF0000FFu, 0x00000000u,
            0x00000000u, 0xFF0000FFu,
        });
        Assert.Equal(0, t6.Draw(1, 2, 3, R(0, 0, 2, 2), P(0, 0), P(0, 0), Draw9Op.S));
        Assert.Equal(0xFFFFFFFFu, t6.Pixel(1, 0, 0));
        Assert.Equal(0u, t6.Pixel(1, 1, 0));
        Assert.Equal(0u, t6.Pixel(1, 0, 1));
        var t7 = NewTarget(4, 4);
        Alloc(t7, 1, 4, 4, 0);
        Alloc(t7, 2, 1, 1, 0xFFFFFFFFu);
        Alloc(t7, 3, 2, 2, 0);
        WritePixels(t7, 3, 2, 2, new[]
        {
            0xFF0000FFu, 0x00000000u,
            0x00000000u, 0xFF0000FFu,
        });
        Assert.Equal(0, t7.Draw(1, 2, 3, R(0, 0, 1, 1), P(0, 0), P(1, 1), Draw9Op.S));
        Assert.Equal(0xFFFFFFFFu, t7.Pixel(1, 0, 0));
        Assert.Equal(0, t7.Draw(1, 2, 3, R(0, 0, 2, 2), P(0, 0), P(0, 0), Draw9Op.S));
        Assert.Equal(0u, t7.Pixel(1, 1, 0));

        // Solid fast path: Clear, D, opaque, transparent, and translucent source.
        var t8 = NewTarget(4, 4);
        Alloc(t8, 1, 4, 4, 0);
        Alloc(t8, 2, 1, 1, 0x00000000u, repl: 0);
        Assert.Equal(0, t8.Draw(1, 2, 0, R(0, 0, 2, 2), P(0, 0), P(0, 0), Draw9Op.S));
        Assert.Equal(0u, t8.Pixel(1, 0, 0));
        Alloc(t8, 3, 1, 1, 0x12345680u, repl: 0);
        Assert.Equal(0, t8.Draw(1, 3, 0, R(0, 0, 2, 2), P(0, 0), P(0, 0), Draw9Op.S));
        var beforeD = t8.Pixel(1, 0, 0);
        Assert.NotEqual(0u, beforeD);
        Assert.Equal(0, t8.Draw(1, 3, 0, R(0, 0, 2, 2), P(0, 0), P(0, 0), Draw9Op.D));
        Assert.Equal(beforeD, t8.Pixel(1, 0, 0));
        Alloc(t8, 4, 1, 1, 0xFFFFFFFFu, repl: 0);
        Assert.Equal(0, t8.Draw(1, 4, 0, R(0, 0, 2, 2), P(0, 0), P(0, 0), Draw9Op.S));
        Assert.Equal(0xFFFFFFFFu, t8.Pixel(1, 0, 0));
        Assert.Equal(0, t8.Draw(1, 4, 0, R(0, 0, 2, 2), P(0, 0), P(0, 0), Draw9Op.Clear));
        Assert.Equal(0u, t8.Pixel(1, 0, 0));

        Assert.True(DrawsInside(true));
        Assert.True(DrawsInside(false));
    }

    [Fact]
    public void Line_and_polygon_paths()
    {
        var t = NewTarget(12, 12);
        Alloc(t, 1, 12, 12, 0);
        Alloc(t, 2, 1, 1, 0xFFFFFFFFu);
        Assert.Equal(0, t.Line(1, P(0, 0), P(5, 0), 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        for (int x = 0; x <= 5; x++) Assert.Equal(0xFFFFFFFFu, t.Pixel(1, x, 0));
        Assert.Equal(0u, t.Pixel(1, 6, 0));

        var t2 = NewTarget(12, 12);
        Alloc(t2, 1, 12, 12, 0);
        Alloc(t2, 2, 1, 1, 0xFFFFFFFFu);
        Assert.Equal(0, t2.Line(1, P(9, 9), P(6, 6), 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        for (int i = 6; i <= 9; i++) Assert.Equal(0xFFFFFFFFu, t2.Pixel(1, i, i));

        var t3 = NewTarget(12, 12);
        Alloc(t3, 1, 12, 12, 0);
        Alloc(t3, 2, 1, 1, 0xFFFFFFFFu);
        Assert.Equal(0, t3.Line(1, P(5, 2), P(5, 7), 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        for (int y = 2; y <= 7; y++) Assert.Equal(0xFFFFFFFFu, t3.Pixel(1, 5, y));
        Assert.Equal(0u, t3.Pixel(1, 4, 2));

        var t4 = NewTarget(12, 12);
        Alloc(t4, 1, 12, 12, 0);
        Alloc(t4, 2, 1, 1, 0xFFFFFFFFu);
        Assert.Equal(0, t4.Line(1, P(4, 4), P(4, 4), 0, 0, 1, 2, P(0, 0), Draw9Op.S));
        for (int y = 3; y <= 5; y++)
            for (int x = 3; x <= 5; x++)
                Assert.Equal(0xFFFFFFFFu, t4.Pixel(1, x, y));
        Assert.Equal(0u, t4.Pixel(1, 2, 4));
        Assert.Equal(-1, t4.Line(1, P(0, 0), P(1, 0), 0, 0, unchecked((uint)-1), 2, P(0, 0), Draw9Op.S));
        Assert.Equal(0, t4.Line(1, P(0, 0), P(1, 0), 0, 0, 100, 2, P(0, 0), Draw9Op.S));

        var t5 = NewTarget(12, 12);
        Alloc(t5, 1, 12, 12, 0);
        Alloc(t5, 2, 1, 1, 0xFFFFFFFFu);
        Assert.Equal(0, t5.Poly(1, ReadOnlySpan<Draw9Point>.Empty, 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        Assert.Equal(0, t5.Poly(1, new[] { P(1, 1) }, 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        Assert.Equal(0u, t5.Pixel(1, 1, 1));
        Assert.Equal(0, t5.Poly(1, new[] { P(1, 1), P(1, 4), P(4, 4) }, 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        Assert.Equal(0xFFFFFFFFu, t5.Pixel(1, 1, 2));
        Assert.Equal(0xFFFFFFFFu, t5.Pixel(1, 3, 4));
        Assert.Equal(-1, t5.Poly(99, new[] { P(0, 0), P(1, 1) }, 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        Assert.Equal(-1, t5.Poly(1, new[] { P(0, 0), P(1, 1) }, 0, 0, 0, 99, P(0, 0), Draw9Op.S));
    }

    [Fact]
    public void Fill_polygon_evenodd_winding_and_clipping()
    {
        var t = NewTarget(10, 10);
        Alloc(t, 1, 10, 10, 0, clip: R(1, 1, 3, 3));
        Alloc(t, 2, 1, 1, 0xFFFFFFFFu);
        var pts = new[] { P(0, 0), P(8, 0), P(0, 8) };
        Assert.Equal(0, t.FillPoly(1, pts, 1, 2, P(0, 0), Draw9Op.S));
        Assert.Equal(0u, t.Pixel(1, 0, 0));
        Assert.Equal(0xFFFFFFFFu, t.Pixel(1, 1, 1));
        Assert.Equal(0xFFFFFFFFu, t.Pixel(1, 2, 1));
        Assert.Equal(0u, t.Pixel(1, 3, 3));

        var t2 = NewTarget(10, 10);
        Alloc(t2, 1, 10, 10, 0);
        Alloc(t2, 2, 1, 1, 0xFFFFFFFFu);
        Assert.Equal(0, t2.FillPoly(1, new[] { P(0, 0), P(1, 0) }, 1, 2, P(0, 0), Draw9Op.S));
        Assert.Equal(0, t2.FillPoly(1, ReadOnlySpan<Draw9Point>.Empty, 1, 2, P(0, 0), Draw9Op.S));
        Assert.Equal(0, t2.FillPoly(1, new[] { P(1, 1), P(6, 1), P(1, 6) }, 1, 2, P(0, 0), Draw9Op.S));
        Assert.Equal(0xFFFFFFFFu, t2.Pixel(1, 2, 2));
        Assert.Equal(0u, t2.Pixel(1, 5, 5));
        Assert.Equal(0u, t2.Pixel(1, 0, 0));

        var t3 = NewTarget(10, 10);
        Alloc(t3, 1, 10, 10, 0);
        Alloc(t3, 2, 1, 1, 0xFFFFFFFFu);
        Assert.Equal(0, t3.FillPoly(1, new[] { P(1, 1), P(6, 1), P(1, 6) }, 0, 2, P(0, 0), Draw9Op.S));
        Assert.Equal(0xFFFFFFFFu, t3.Pixel(1, 2, 2));
        Assert.Equal(0u, t3.Pixel(1, 5, 5));

        // A concave arrow exercises edge crossings and winding counts.
        var arrow = new[]
        {
            P(1, 1), P(8, 1), P(5, 5), P(8, 8), P(1, 8), P(4, 5),
        };
        var t4 = NewTarget(10, 10);
        Alloc(t4, 1, 10, 10, 0);
        Alloc(t4, 2, 1, 1, 0xFFFFFFFFu);
        Assert.Equal(0, t4.FillPoly(1, arrow, 1, 2, P(0, 0), Draw9Op.S));
        Assert.Equal(0xFFFFFFFFu, t4.Pixel(1, 2, 2));
        Assert.Equal(0xFFFFFFFFu, t4.Pixel(1, 4, 5));
        Assert.Equal(0u, t4.Pixel(1, 7, 5));
        var t5 = NewTarget(10, 10);
        Alloc(t5, 1, 10, 10, 0);
        Alloc(t5, 2, 1, 1, 0xFFFFFFFFu);
        Assert.Equal(0, t5.FillPoly(1, arrow, 0, 2, P(0, 0), Draw9Op.S));
        Assert.Equal(0xFFFFFFFFu, t5.Pixel(1, 2, 2));
        Assert.Equal(0u, t5.Pixel(1, 7, 5));

        Assert.Equal(-1, t5.FillPoly(99, arrow, 1, 2, P(0, 0), Draw9Op.S));
        Assert.Equal(-1, t5.FillPoly(1, arrow, 1, 99, P(0, 0), Draw9Op.S));

        // Source sampled with sp offset in FillSpan.
        var t6 = NewTarget(6, 6);
        Alloc(t6, 1, 6, 6, 0);
        Alloc(t6, 2, 4, 4, 0);
        var srcPixels = new uint[16];
        for (int y = 0; y < 4; y++)
            for (int x = 0; x < 4; x++)
                srcPixels[y * 4 + x] = ((uint)((x + 1) * 0x10000 + (y + 1) * 0x100) | 0xFF);
        WritePixels(t6, 2, 4, 4, srcPixels);
        Assert.Equal(0, t6.FillPoly(1, new[] { P(1, 1), P(5, 1), P(1, 5) }, 1, 2, P(1, 1), Draw9Op.S));
        Assert.Equal(srcPixels[2 * 4 + 2], t6.Pixel(1, 1, 1));
        Assert.Equal(srcPixels[2 * 4 + 3], t6.Pixel(1, 2, 1));
        Assert.Equal(srcPixels[3 * 4 + 2], t6.Pixel(1, 1, 2));
    }

    [Fact]
    public void Ellipse_filled_and_thick_and_edges()
    {
        var t = NewTarget(16, 16);
        Alloc(t, 1, 16, 16, 0);
        Alloc(t, 2, 1, 1, 0xFFFFFFFFu);
        Assert.Equal(0, t.Ellipse(1, 2, P(8, 8), 4, 4, 0, P(0, 0), 0, 0, Draw9Op.S));
        Assert.Equal(0xFFFFFFFFu, t.Pixel(1, 8, 8));
        Assert.Equal(0xFFFFFFFFu, t.Pixel(1, 4, 8));
        Assert.Equal(0xFFFFFFFFu, t.Pixel(1, 12, 8));
        Assert.Equal(0xFFFFFFFFu, t.Pixel(1, 8, 4));
        Assert.Equal(0xFFFFFFFFu, t.Pixel(1, 8, 12));
        Assert.Equal(0u, t.Pixel(1, 3, 8));
        Assert.Equal(0u, t.Pixel(1, 8, 3));
        Assert.Equal(0, t.Ellipse(1, 2, P(8, 8), 0, 4, 0, P(0, 0), 0, 0, Draw9Op.S));
        Assert.Equal(0, t.Ellipse(1, 2, P(8, 8), 4, 0, 0, P(0, 0), 0, 0, Draw9Op.S));

        var t2 = NewTarget(16, 16);
        Alloc(t2, 1, 16, 16, 0);
        Alloc(t2, 2, 1, 1, 0xFFFFFFFFu);
        Assert.Equal(0, t2.Ellipse(1, 2, P(8, 8), 5, 5, 2, P(0, 0), 0, 0, Draw9Op.S));
        Assert.Equal(0u, t2.Pixel(1, 8, 8));
        Assert.Equal(0xFFFFFFFFu, t2.Pixel(1, 8, 3));
        Assert.Equal(0xFFFFFFFFu, t2.Pixel(1, 3, 8));
        Assert.Equal(0u, t2.Pixel(1, 8, 1));
        Assert.Equal(-1, t2.Ellipse(99, 2, P(8, 8), 2, 2, 0, P(0, 0), 0, 0, Draw9Op.S));
        Assert.Equal(-1, t2.Ellipse(1, 99, P(8, 8), 2, 2, 0, P(0, 0), 0, 0, Draw9Op.S));
    }

    [Fact]
    public void Font_init_char_growth_bounds_and_string_paths()
    {
        var t = NewTarget(16, 16);
        Alloc(t, 1, 8, 8, 0); // dest
        Alloc(t, 2, 1, 1, 0xFF00FF80u); // solid src
        Alloc(t, 3, 4, 4, 0); // glyph source atlas
        WritePixels(t, 3, 4, 4, new[]
        {
            0xAA0000FFu, 0x00BB0080u, 0u, 0u,
            0x0000CC00u, 0xFFFFFF80u, 0u, 0u,
            0u, 0u, 0u, 0u,
            0u, 0u, 0u, 0u,
        });
        Assert.Equal(-1, t.FontInit(4, 0, 5));
        Assert.Equal(-1, t.FontInit(4, 4097, 5));
        Assert.Equal(-1, t.FontChar(99, 3, 65, R(0, 0, 1, 1), P(0, 0), 0, 1));
        Assert.Equal(-1, t.FontChar(4, 99, 65, R(0, 0, 1, 1), P(0, 0), 0, 1));
        Assert.Equal(-1, t.FontChar(4, 3, -1, R(0, 0, 1, 1), P(0, 0), 0, 1));
        Assert.Equal(-1, t.FontChar(4, 3, 4096, R(0, 0, 1, 1), P(0, 0), 0, 1));
        Assert.Equal(0, t.FontInit(4, 95, 5));
        Assert.Equal(0, t.FontChar(4, 3, 65, R(0, 0, 2, 2), P(0, 0), 1, 3));
        Assert.Equal(0, t.FontChar(4, 3, 65, R(3, 3, 1, 1), P(0, 0), 1, 3));

        // Solid source path: glyph alpha masks the solid colour.
        Assert.Equal(0, t.String(1, 2, 4, P(5, 10), R(0, 0, 8, 8), P(0, 0), new ushort[] { 65 }, 0, P(0, 0)));
        Assert.Equal(0xFF00FF80u, t.Pixel(1, 6, 5));
        Assert.Equal(0xFF00FF40u, t.Pixel(1, 7, 5));
        Assert.Equal(0u, t.Pixel(1, 6, 6));
        Assert.Equal(0xFF00FF40u, t.Pixel(1, 7, 6));

        // srcId 0 paints with the glyph's own colour.
        Alloc(t, 5, 8, 8, 0);
        Assert.Equal(0, t.String(5, 0, 4, P(5, 10), R(0, 0, 8, 8), P(0, 0), new ushort[] { 65 }, 0, P(0, 0)));
        Assert.Equal(0xAA0000FFu, t.Pixel(5, 6, 5));
        Assert.Equal(0x00BB0040u, t.Pixel(5, 7, 5));
        Assert.Equal(0u, t.Pixel(5, 6, 6));
        Assert.Equal(0xFFFFFF40u, t.Pixel(5, 7, 6));

        // Non-solid source samples at sp + glyph left/rect.
        var t2 = NewTarget(16, 16);
        Alloc(t2, 1, 8, 8, 0);
        Alloc(t2, 2, 4, 4, 0);
        WritePixels(t2, 2, 4, 4, new[]
        {
            0x111111FFu, 0x222222FFu, 0x333333FFu, 0x444444FFu,
            0x555555FFu, 0x666666FFu, 0x777777FFu, 0x888888FFu,
            0x999999FFu, 0xAAAAAAAAu, 0xBBBBBBFFu, 0xCCCCCCFFu,
            0xDDDDDDFFu, 0xEEEEEEFFu, 0x123456FFu, 0x654321FFu,
        });
        Alloc(t2, 3, 4, 4, 0);
        WritePixels(t2, 3, 4, 4, new[]
        {
            0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu,
            0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu,
            0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu,
            0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu,
        });
        Assert.Equal(0, t2.FontInit(4, 95, 5));
        Assert.Equal(0, t2.FontChar(4, 3, 65, R(0, 0, 2, 2), P(2, 2), 1, 3));
        Assert.Equal(0, t2.String(1, 2, 4, P(5, 10), R(0, 0, 8, 8), P(1, 0), new ushort[] { 65 }, 0, P(0, 0)));
        Assert.Equal(0x333333FFu, t2.Pixel(1, 6, 5));
        Assert.Equal(0x444444FFu, t2.Pixel(1, 7, 5));
        Assert.Equal(0x777777FFu, t2.Pixel(1, 6, 6));
        Assert.Equal(0x888888FFu, t2.Pixel(1, 7, 6));

        // Background fill runs over the whole glyph cell, then the glyph overlays.
        var t3 = NewTarget(16, 16);
        Alloc(t3, 1, 8, 8, 0);
        Alloc(t3, 2, 1, 1, 0xFFFF00FFu);
        Alloc(t3, 3, 4, 4, 0);
        WritePixels(t3, 3, 4, 4, new[]
        {
            0xFFFFFFFFu, 0x00000000u, 0u, 0u,
            0x00000000u, 0x00000000u, 0u, 0u,
            0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u,
        });
        Alloc(t3, 4, 4, 4, 0);
        WritePixels(t3, 4, 4, 4, new[]
        {
            0x010101FFu, 0x020202FFu, 0x030303FFu, 0x040404FFu,
            0x050505FFu, 0x060606FFu, 0x070707FFu, 0x080808FFu,
            0x090909FFu, 0x0A0A0AFFu, 0x0B0B0BFFu, 0x0C0C0CFFu,
            0x0D0D0DFFu, 0x0E0E0EFFu, 0x0F0F0FFFu, 0x101010FFu,
        });
        Alloc(t3, 5, 8, 8, 0);
        Assert.Equal(0, t3.FontInit(6, 95, 5));
        Assert.Equal(0, t3.FontChar(6, 3, 65, R(0, 0, 2, 2), P(0, 0), 0, 2));
        Assert.Equal(0, t3.String(5, 2, 6, P(3, 10), R(0, 0, 8, 8), P(0, 0), new ushort[] { 65 }, 4, P(1, 1)));
        Assert.Equal(0xFFFF00FFu, t3.Pixel(5, 3, 5));
        Assert.Equal(0x070707FFu, t3.Pixel(5, 4, 5));
        Assert.Equal(0x0A0A0AFFu, t3.Pixel(5, 3, 6));
        Assert.Equal(0x0B0B0BFFu, t3.Pixel(5, 4, 6));

        // Invalid font/source/destination/bg are rejected.
        Assert.Equal(-1, t3.String(5, 2, 99, P(0, 0), R(0, 0, 8, 8), P(0, 0), new ushort[] { 65 }, 0, P(0, 0)));
        Assert.Equal(-1, t3.String(99, 2, 6, P(0, 0), R(0, 0, 8, 8), P(0, 0), new ushort[] { 65 }, 0, P(0, 0)));
        Assert.Equal(-1, t3.String(5, 99, 6, P(0, 0), R(0, 0, 8, 8), P(0, 0), new ushort[] { 65 }, 0, P(0, 0)));
        Assert.Equal(-1, t3.String(5, 2, 6, P(0, 0), R(0, 0, 8, 8), P(0, 0), new ushort[] { 65 }, 99, P(0, 0)));
        Assert.Equal(0, t3.String(5, 2, 6, P(0, 0), R(0, 0, 8, 8), P(0, 0),
            new ushort[] { 0, 200, 65 }, 0, P(0, 0)));

        // Invalid glyph characters and unset/zero-sized glyphs are skipped.
        var t4 = NewTarget(8, 8);
        Alloc(t4, 1, 8, 8, 0);
        Alloc(t4, 2, 1, 1, 0xFFFFFFFFu);
        Assert.Equal(0, t4.FontInit(3, 3, 5));
        Assert.Equal(0, t4.FontChar(3, 2, 0, R(0, 0, 0, 0), P(0, 0), 0, 1));
        Assert.Equal(0, t4.String(1, 2, 3, P(1, 1), R(0, 0, 8, 8), P(0, 0),
            new ushort[] { 0, 1, 2, 3, 500 }, 0, P(0, 0)));
        Assert.Equal(0u, t4.Pixel(1, 0, 0));

        // String advance adds glyph width; a second glyph lands after the first.
        var t5 = NewTarget(16, 8);
        Alloc(t5, 1, 16, 8, 0);
        Alloc(t5, 2, 4, 4, 0);
        WritePixels(t5, 2, 4, 4, new[]
        {
            0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu,
            0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu,
            0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu,
            0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu,
        });
        Assert.Equal(0, t5.FontInit(3, 95, 5));
        Assert.Equal(0, t5.FontChar(3, 2, 65, R(0, 0, 2, 2), P(0, 0), 1, 3));
        Assert.Equal(0, t5.FontChar(3, 2, 66, R(0, 0, 1, 1), P(0, 0), 2, 4));
        Assert.Equal(0, t5.String(1, 2, 3, P(0, 5), R(0, 0, 16, 8), P(0, 0),
            new ushort[] { 65, 66 }, 0, P(0, 0)));
        Assert.Equal(0xFFFFFFFFu, t5.Pixel(1, 1, 0)); // glyph 65 left=1
        Assert.Equal(0xFFFFFFFFu, t5.Pixel(1, 5, 0)); // p.X advanced 3, glyph 66 left=2

        // A glyph rect outside the initial 1536x32 atlas forces growth and remains visible.
        var t6 = NewTarget(64, 64);
        Alloc(t6, 1, 64, 64, 0);
        Alloc(t6, 2, 4, 4, 0);
        WritePixels(t6, 2, 4, 4, new[]
        {
            0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu,
            0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu,
            0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu,
            0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu,
        });
        Assert.Equal(0, t6.FontInit(7, 95, 5));
        Assert.Equal(0, t6.FontChar(7, 2, 65, R(1534, 30, 1537, 33), P(0, 1), 0, 3));
        Assert.Equal(0, t6.String(1, 0, 7, P(5, 35), R(0, 0, 64, 64), P(0, 0), new ushort[] { 65 }, 0, P(0, 0)));
        Assert.Equal(0xFFFFFFFFu, t6.Pixel(1, 5, 60));
        Assert.Equal(0xFFFFFFFFu, t6.Pixel(1, 7, 62));

        // StringBounds measures only valid, non-empty glyphs and advances by width.
        var t7 = NewTarget();
        Alloc(t7, 1, 16, 16, 0, repl: 1);
        Assert.Equal(0, t7.FontInit(4, 4, 10));
        Assert.Equal(R(3, 3, 3, 3), t7.StringBounds(4, P(3, 3), ReadOnlySpan<ushort>.Empty));
        Assert.Equal(R(3, 3, 3, 3), t7.StringBounds(99, P(3, 3), ReadOnlySpan<ushort>.Empty));
        Assert.Equal(0, t7.FontChar(4, 1, 0, R(0, 0, 4, 6), P(0, 0), 1, 5));
        Assert.Equal(0, t7.FontChar(4, 1, 1, R(2, 3, 6, 9), P(0, 0), -1, 7));
        Assert.Equal(0, t7.FontChar(4, 1, 3, R(1, 1, 1, 1), P(0, 0), 0, 2));
        var bounds = t7.StringBounds(4, P(10, 20), new ushort[] { 0, 1, 2, 3, 65535 });
        Assert.Equal(R(11, 10, 18, 19), bounds);
        var bounds2 = t7.StringBounds(4, P(10, 20), new ushort[] { 0 });
        Assert.Equal(R(11, 10, 15, 16), bounds2);
    }
}
