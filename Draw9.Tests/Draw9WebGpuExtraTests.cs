using System.Reflection;
using Draw9;

namespace Draw9.Tests;

public sealed class Draw9WebGpuExtraTests
{
    private static Draw9Rect R(int x0, int y0, int x1, int y1) => new(x0, y0, x1, y1);
    private static Draw9Point P(int x, int y) => new(x, y);

    private static void Alloc(Draw9WebGpuTarget t, uint id, int w, int h,
        uint color = 0, int repl = 0, Draw9Rect? clip = null)
    {
        var r = R(0, 0, w, h);
        Assert.Equal(0, t.ImageAlloc(id, 0, 0, Draw9Constants.RGBA32, repl, r, clip ?? r, color));
    }

    private static Draw9GpuFrame DrainFull(Draw9WebGpuTarget t)
    {
        var frame = t.Drain();
        Assert.Single(frame.Uploads);
        Assert.Equal(0u, frame.Uploads[0].Id);
        Assert.Equal(t.Width, frame.Uploads[0].W);
        Assert.Equal(t.Height, frame.Uploads[0].H);
        return frame;
    }

    [Fact]
    public void Constructor_and_frame_pending_and_visible()
    {
        var width = Assert.Throws<ArgumentOutOfRangeException>(() => new Draw9WebGpuTarget(0, 4));
        Assert.Equal("width", width.ParamName);
        var height = Assert.Throws<ArgumentOutOfRangeException>(() => new Draw9WebGpuTarget(4, 0));
        Assert.Equal("width", height.ParamName);
        Assert.Throws<ArgumentOutOfRangeException>(() => new Draw9WebGpuTarget(-1, 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Draw9WebGpuTarget(4, -1));

        var gpu = new Draw9WebGpuTarget(8, 8);
        Assert.False(gpu.FramePending);
        Assert.Equal(8, gpu.Width);
        Assert.Equal(8, gpu.Height);
        Assert.NotNull(gpu.Cpu);
        Assert.Equal(0, gpu.Visible());
        Assert.True(gpu.FramePending);
        var frame = DrainFull(gpu);
        Assert.True(frame.Visible);
        Assert.False(gpu.FramePending);
        Assert.False(gpu.Drain().Visible);

        Alloc(gpu, 1, 2, 2, 0);
        Alloc(gpu, 2, 1, 1, 0xFFFFFFFFu);
        Assert.Equal(0, gpu.Draw(2, 1, 0, R(0, 0, 1, 1), P(0, 0), P(0, 0), Draw9Op.SoverD));
        Assert.True(gpu.FramePending);
        var drawFrame = gpu.Drain();
        Assert.False(drawFrame.Visible);
        Assert.Single(drawFrame.Draws);
        Assert.False(gpu.FramePending);
    }

    [Fact]
    public void Alloc_clip_free_and_forwarded_methods()
    {
        var gpu = new Draw9WebGpuTarget(8, 8);
        DrainFull(gpu);
        Assert.Equal(-1, gpu.ImageAlloc(64, 0, 0, Draw9Constants.RGBA32, 0, R(0, 0, 1, 1), R(0, 0, 1, 1), 0));
        Assert.Empty(gpu.Drain().Uploads);

        Alloc(gpu, 1, 4, 4, 0x112233FFu, clip: R(1, 2, 3, 4));
        Assert.Equal(0, gpu.ImageInfo(1, out var info, out uint chan));
        Assert.Equal(R(0, 0, 4, 4), info);
        Assert.Equal(Draw9Constants.RGBA32, chan);
        var upload = Assert.Single(gpu.Drain().Uploads);
        Assert.Equal(1u, upload.Id);
        Assert.Equal(64, upload.Rgba.Length);
        Assert.Equal(0x11, upload.Rgba[0]);
        Assert.Equal(0x22, upload.Rgba[1]);
        Assert.Equal(0x33, upload.Rgba[2]);
        Assert.Equal(0xFF, upload.Rgba[3]);
        Assert.Equal(0x112233FFu, gpu.Pixel(1, 0, 0));
        Assert.Equal(0x112233FFu, gpu.Pixels(1, out int pw, out int ph)![0]);
        Assert.Equal(4, pw);
        Assert.Equal(4, ph);

        // A queued draw records the clip copied at allocation.
        Alloc(gpu, 2, 1, 1, 0xFFFFFFFFu);
        DrainImages(gpu);
        Assert.Equal(0, gpu.Draw(1, 2, 0, R(0, 0, 2, 2), P(0, 0), P(0, 0), Draw9Op.SoverD));
        var draw = Assert.Single(gpu.Drain().Draws);
        Assert.Equal(1, draw.ClipX0);
        Assert.Equal(2, draw.ClipY0);
        Assert.Equal(3, draw.ClipX1);
        Assert.Equal(4, draw.ClipY1);

        // An empty clip falls back to the allocation rect.
        Alloc(gpu, 3, 4, 4, 0, clip: R(3, 3, 3, 3));
        DrainImages(gpu);
        Assert.Equal(0, gpu.Draw(3, 2, 0, R(0, 0, 1, 1), P(0, 0), P(0, 0), Draw9Op.SoverD));
        draw = Assert.Single(gpu.Drain().Draws);
        Assert.Equal(0, draw.ClipX0);
        Assert.Equal(0, draw.ClipY0);
        Assert.Equal(4, draw.ClipX1);
        Assert.Equal(4, draw.ClipY1);

        // ImageClip updates the clip used by later draws.
        Assert.Equal(-1, gpu.ImageClip(99, 0, R(0, 0, 1, 1)));
        Assert.Equal(0, gpu.ImageClip(3, 0, R(1, 1, 2, 2)));
        Assert.Equal(0, gpu.Draw(3, 2, 0, R(1, 1, 2, 2), P(0, 0), P(0, 0), Draw9Op.SoverD));
        draw = Assert.Single(gpu.Drain().Draws);
        Assert.Equal(1, draw.ClipX0);
        Assert.Equal(1, draw.ClipY0);
        Assert.Equal(2, draw.ClipX1);
        Assert.Equal(2, draw.ClipY1);

        // ImageWrite marks only a successful image dirty.
        Assert.Equal(-1, gpu.ImageWrite(99, R(0, 0, 1, 1), new byte[4]));
        Assert.Empty(gpu.Drain().Uploads);
        Assert.Equal(0, gpu.ImageWrite(1, R(0, 0, 1, 1), new byte[] { 1, 2, 3, 4 }));
        upload = Assert.Single(gpu.Drain().Uploads);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, upload.Rgba[..4]);

        // ImageRead forwards and returns data.
        var read = new byte[4];
        Assert.Equal(0, gpu.ImageRead(1, R(0, 0, 1, 1), read));
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, read);
        Assert.Equal(0, gpu.Screen(0, 0, 0, 0));

        // Free removes the dirty id and clip; invalid frees report -1.
        Alloc(gpu, 4, 2, 2, 0);
        Assert.Equal(0, gpu.ImageFree(4));
        var dirty = (System.Collections.IEnumerable)typeof(Draw9WebGpuTarget)
            .GetField("_dirty", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(gpu)!;
        Assert.DoesNotContain(dirty.Cast<object>(), x => Equals(x, 4u));
        Assert.Empty(gpu.Drain().Uploads);
        Assert.Equal(-1, gpu.ImageFree(64));
        Assert.Equal(0, gpu.ImageFree(4));
        foreach (string fieldName in new[] { "_clipX0", "_clipY0", "_clipX1", "_clipY1" })
        {
            var dict = (System.Collections.IDictionary)typeof(Draw9WebGpuTarget)
                .GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(gpu)!;
            Assert.False(dict.Contains(4u));
        }
    }

    private static void DrainImages(Draw9WebGpuTarget gpu)
    {
        var frame = gpu.Drain();
        Assert.All(frame.Uploads, u => Assert.NotEqual(0u, u.Id));
    }

    private static (int X0, int Y0, int X1, int Y1) ScreenDirty(Draw9WebGpuTarget gpu)
    {
        var field = typeof(Draw9WebGpuTarget).GetField("_screenDirty",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        var value = ((int, int, int, int))field.GetValue(gpu)!;
        return value;
    }

    private static bool ScreenDirtyAny(Draw9WebGpuTarget gpu) =>
        (bool)typeof(Draw9WebGpuTarget).GetField("_screenDirtyAny",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(gpu)!;

    private static void MarkScreen(Draw9WebGpuTarget gpu, int x0, int y0, int x1, int y1)
    {
        var method = typeof(Draw9WebGpuTarget).GetMethod("MarkScreen",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        method.Invoke(gpu, new object[] { x0, y0, x1, y1 });
    }

    [Fact]
    public void MarkScreen_union_clamp_and_empty_cases()
    {
        var gpu = new Draw9WebGpuTarget(20, 10);
        Assert.Equal((0, 0, 0, 0), ScreenDirty(gpu));
        Assert.False(ScreenDirtyAny(gpu));

        MarkScreen(gpu, 5, 3, 8, 7);
        Assert.True(ScreenDirtyAny(gpu));
        Assert.Equal((5, 3, 8, 7), ScreenDirty(gpu));

        MarkScreen(gpu, 2, 4, 6, 9);
        Assert.Equal((2, 3, 8, 9), ScreenDirty(gpu));

        MarkScreen(gpu, 10, 0, 5, 5);
        Assert.Equal((2, 3, 8, 9), ScreenDirty(gpu));

        var fresh = new Draw9WebGpuTarget(20, 10);
        MarkScreen(fresh, 5, 5, 5, 8);
        Assert.False(ScreenDirtyAny(fresh));
        Assert.Equal((0, 0, 0, 0), ScreenDirty(fresh));
        MarkScreen(fresh, 5, 5, 8, 5);
        Assert.False(ScreenDirtyAny(fresh));

        MarkScreen(fresh, -5, -5, 100, 100);
        Assert.True(ScreenDirtyAny(fresh));
        Assert.Equal((0, 0, 20, 10), ScreenDirty(fresh));
    }

    [Fact]
    public void Draw_validation_queues_fallback_and_clip_fields()
    {
        var gpu = new Draw9WebGpuTarget(16, 16);
        DrainFull(gpu);
        Alloc(gpu, 1, 4, 4, 0, clip: R(1, 1, 3, 3));
        Alloc(gpu, 2, 1, 1, 0xFFFFFFFFu);
        DrainImages(gpu);
        Assert.Equal(-1, gpu.Draw(99, 2, 0, R(0, 0, 1, 1), P(0, 0), P(0, 0), Draw9Op.SoverD));
        Assert.Equal(-1, gpu.Draw(1, 99, 0, R(0, 0, 1, 1), P(0, 0), P(0, 0), Draw9Op.SoverD));
        Assert.Equal(-1, gpu.Draw(1, 2, 99, R(0, 0, 1, 1), P(0, 0), P(0, 0), Draw9Op.SoverD));
        Assert.Empty(gpu.Drain().Uploads);

        Assert.Equal(0, gpu.Draw(1, 2, 0, R(0, 0, 1, 1), P(0, 0), P(0, 0), Draw9Op.SoverD));
        var frame = gpu.Drain();
        var draw = Assert.Single(frame.Draws);
        Assert.Equal(1u, draw.Dst);
        Assert.Equal(2u, draw.Src);
        Assert.Equal(0, draw.DstX);
        Assert.Equal(0, draw.DstY);
        Assert.Equal(1, draw.DstW);
        Assert.Equal(1, draw.DstH);
        Assert.Equal(0, draw.SrcX);
        Assert.Equal(0, draw.SrcY);
        Assert.Equal(Draw9Op.SoverD, draw.Op);
        Assert.Equal(1, draw.ClipX0);
        Assert.Equal(1, draw.ClipY0);
        Assert.Equal(3, draw.ClipX1);
        Assert.Equal(3, draw.ClipY1);
        Assert.False(frame.ScreenFallback);
        Assert.False(gpu.Drain().Draws.Any());

        // Draw to image with a mask falls back and uploads that image.
        Assert.Equal(0, gpu.Draw(1, 2, 2, R(0, 0, 1, 1), P(0, 0), P(0, 0), Draw9Op.SoverD));
        frame = gpu.Drain();
        Assert.False(frame.ScreenFallback);
        Assert.Contains(frame.Uploads, u => u.Id == 1);

        // A mask on the screen falls back to uploading the screen.
        Assert.Equal(0, gpu.Draw(0, 2, 2, R(0, 0, 4, 4), P(0, 0), P(0, 0), Draw9Op.SoverD));
        frame = gpu.Drain();
        Assert.True(frame.ScreenFallback);
        Assert.Contains(frame.Uploads, u => u.Id == 0);

        // Empty rects (either axis zero) add no draw.
        Alloc(gpu, 3, 4, 4, 0);
        DrainImages(gpu);
        Assert.Equal(0, gpu.Draw(1, 3, 0, R(2, 2, 2, 2), P(0, 0), P(0, 0), Draw9Op.SoverD));
        Assert.Equal(0, gpu.Draw(1, 3, 0, R(2, 2, 2, 3), P(0, 0), P(0, 0), Draw9Op.SoverD));
        Assert.Equal(0, gpu.Draw(1, 3, 0, R(2, 2, 3, 2), P(0, 0), P(0, 0), Draw9Op.SoverD));
        Assert.Empty(gpu.Drain().Draws);

        // Queue geometry keeps non-zero origins and doesn't touch the screen dirty box.
        var g2 = new Draw9WebGpuTarget(16, 16);
        DrainFull(g2);
        Alloc(g2, 1, 4, 4, 0);
        Alloc(g2, 2, 1, 1, 0xFFFFFFFFu);
        DrainImages(g2);
        Assert.False(ScreenDirtyAny(g2));
        Assert.Equal(0, g2.Draw(1, 2, 0, R(1, 2, 4, 5), P(0, 0), P(0, 0), Draw9Op.SoverD));
        var d2 = Assert.Single(g2.Drain().Draws);
        Assert.Equal(1, d2.DstX);
        Assert.Equal(2, d2.DstY);
        Assert.Equal(3, d2.DstW);
        Assert.Equal(3, d2.DstH);
        Assert.False(ScreenDirtyAny(g2));
    }

    [Fact]
    public void Fallback_methods_and_line_poly_fill_ellipse_screen_uploads()
    {
        var gpu = new Draw9WebGpuTarget(20, 10);
        DrainFull(gpu);
        Alloc(gpu, 1, 4, 4, 0);
        Alloc(gpu, 2, 1, 1, 0xFFFFFFFFu);
        DrainImages(gpu);

        // Line on the screen marks a padded changed region.
        Assert.Equal(0, gpu.Line(0, P(2, 2), P(8, 2), 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        var frame = gpu.Drain();
        Assert.True(frame.ScreenFallback);
        var up = Assert.Single(frame.Uploads);
        Assert.Equal(0, up.X);
        Assert.Equal(0, up.Y);
        Assert.Equal(10, up.W);
        Assert.Equal(4, up.H);

        // A sloped line uses the maximum X/Y corners for its dirty box.
        var sloped = new Draw9WebGpuTarget(20, 12);
        DrainFull(sloped);
        Alloc(sloped, 2, 1, 1, 0xFFFFFFFFu);
        DrainImages(sloped);
        Assert.Equal(0, sloped.Line(0, P(2, 2), P(8, 6), 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        var sframe = sloped.Drain();
        var sup = Assert.Single(sframe.Uploads, u => u.Id == 0);
        Assert.Equal((0, 0, 10, 8), (sup.X, sup.Y, sup.W, sup.H));

        // Line on an image falls back by marking that image dirty.
        Assert.Equal(0, gpu.Line(1, P(0, 0), P(1, 1), 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        frame = gpu.Drain();
        Assert.False(frame.ScreenFallback);
        Assert.Contains(frame.Uploads, u => u.Id == 1);
        Assert.Equal(-1, gpu.Line(99, P(0, 0), P(1, 1), 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        Assert.Equal(-1, gpu.Line(1, P(0, 0), P(1, 1), 0, 0, 0, 99, P(0, 0), Draw9Op.S));

        // Poly on screen uses the point bounds padded by radius+2.
        Assert.Equal(0, gpu.Poly(0, new[] { P(2, 4), P(8, 4) }, 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        frame = gpu.Drain();
        Assert.True(frame.ScreenFallback);
        up = Assert.Single(frame.Uploads);
        Assert.Equal(0, up.X);
        Assert.Equal(2, up.Y);
        Assert.Equal(10, up.W);
        Assert.Equal(4, up.H);

        Assert.Equal(0, gpu.Poly(0, ReadOnlySpan<Draw9Point>.Empty, 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        gpu.Drain();
        Assert.Equal(0, gpu.Poly(1, new[] { P(0, 0), P(1, 1) }, 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        frame = gpu.Drain();
        Assert.Contains(frame.Uploads, u => u.Id == 1);
        Assert.Equal(-1, gpu.Poly(99, new[] { P(0, 0), P(1, 0) }, 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        Assert.Equal(-1, gpu.Poly(1, new[] { P(0, 0), P(1, 0) }, 0, 0, 0, 99, P(0, 0), Draw9Op.S));

        // FillPoly on screen pads by 1.
        Assert.Equal(0, gpu.FillPoly(0, new[] { P(4, 1), P(8, 1), P(4, 8) }, 1, 2, P(0, 0), Draw9Op.S));
        frame = gpu.Drain();
        Assert.True(frame.ScreenFallback);
        up = Assert.Single(frame.Uploads);
        Assert.Equal(3, up.X);
        Assert.Equal(0, up.Y);
        Assert.Equal(6, up.W);
        Assert.Equal(9, up.H);

        Assert.Equal(0, gpu.FillPoly(1, new[] { P(0, 0), P(1, 0), P(0, 1) }, 1, 2, P(0, 0), Draw9Op.S));
        frame = gpu.Drain();
        Assert.Contains(frame.Uploads, u => u.Id == 1);
        Assert.Equal(-1, gpu.FillPoly(99, new[] { P(0, 0), P(1, 0), P(0, 1) }, 1, 2, P(0, 0), Draw9Op.S));
        Assert.Equal(-1, gpu.FillPoly(1, new[] { P(0, 0), P(1, 0), P(0, 1) }, 1, 99, P(0, 0), Draw9Op.S));

        // Ellipse padding is max(a,b)+thick+2.
        Assert.Equal(0, gpu.Ellipse(0, 2, P(10, 5), 4, 2, 1, P(0, 0), 0, 0, Draw9Op.S));
        frame = gpu.Drain();
        Assert.True(frame.ScreenFallback);
        up = Assert.Single(frame.Uploads);
        Assert.Equal(3, up.X);
        Assert.Equal(0, up.Y);
        Assert.Equal(13, up.W);
        Assert.Equal(10, up.H);

        Assert.Equal(0, gpu.Ellipse(1, 2, P(2, 2), 1, 1, 0, P(0, 0), 0, 0, Draw9Op.S));
        frame = gpu.Drain();
        Assert.Contains(frame.Uploads, u => u.Id == 1);
        Assert.Equal(-1, gpu.Ellipse(99, 2, P(2, 2), 1, 1, 0, P(0, 0), 0, 0, Draw9Op.S));
        Assert.Equal(-1, gpu.Ellipse(1, 99, P(2, 2), 1, 1, 0, P(0, 0), 0, 0, Draw9Op.S));
    }

    [Fact]
    public void Font_and_string_dirty_marks_and_fallbacks()
    {
        var gpu = new Draw9WebGpuTarget(32, 32);
        DrainFull(gpu);
        Alloc(gpu, 1, 8, 8, 0);
        Alloc(gpu, 2, 1, 1, 0xFFFFFFFFu);
        Alloc(gpu, 3, 4, 4, 0);
        Assert.Equal(0, gpu.ImageWrite(3, R(0, 0, 4, 4), Enumerable.Repeat((byte)0xFF, 64).ToArray()));
        DrainImages(gpu);
        // Put an image at the font id so FontInit's dirty mark is observable.
        Alloc(gpu, 4, 2, 2, 0);
        DrainImages(gpu);

        Assert.Equal(-1, gpu.FontInit(4, 0, 5));
        Assert.Empty(gpu.Drain().Uploads);
        Assert.Equal(0, gpu.FontInit(4, 95, 5));
        var frame = gpu.Drain();
        Assert.Contains(frame.Uploads, u => u.Id == 4);
        Assert.Equal(-1, gpu.FontChar(99, 3, 65, R(0, 0, 2, 2), P(0, 0), 0, 2));
        Assert.Equal(-1, gpu.FontChar(4, 99, 65, R(0, 0, 2, 2), P(0, 0), 0, 2));
        Assert.Empty(gpu.Drain().Uploads);
        Assert.Equal(0, gpu.FontChar(4, 3, 65, R(0, 0, 2, 2), P(0, 0), 0, 2));
        frame = gpu.Drain();
        Assert.Contains(frame.Uploads, u => u.Id == 3);
        Assert.Contains(frame.Uploads, u => u.Id == 4);

        // String on the screen clips the bounds to the clip rectangle and falls back.
        Assert.Equal(-1, gpu.String(99, 2, 4, P(2, 2), R(0, 0, 8, 8), P(0, 0), new ushort[] { 65 }, 0, P(0, 0)));
        Assert.Equal(-1, gpu.String(1, 99, 4, P(2, 2), R(0, 0, 8, 8), P(0, 0), new ushort[] { 65 }, 0, P(0, 0)));
        Assert.Equal(-1, gpu.String(1, 2, 99, P(2, 2), R(0, 0, 8, 8), P(0, 0), new ushort[] { 65 }, 0, P(0, 0)));
        Assert.Equal(-1, gpu.String(1, 2, 4, P(2, 2), R(0, 0, 8, 8), P(0, 0), new ushort[] { 65 }, 99, P(0, 0)));
        Assert.Equal(0, gpu.String(0, 2, 4, P(5, 5), R(0, 0, 32, 32), P(0, 0), new ushort[] { 65 }, 0, P(0, 0)));
        frame = gpu.Drain();
        Assert.True(frame.ScreenFallback);
        Assert.Contains(frame.Uploads, u => u.Id == 0);
        Assert.Equal(0, gpu.String(1, 2, 4, P(5, 5), R(0, 0, 32, 32), P(0, 0), new ushort[] { 65 }, 0, P(0, 0)));
        frame = gpu.Drain();
        Assert.False(frame.ScreenFallback);
        Assert.Contains(frame.Uploads, u => u.Id == 1);

        // Top falls back on the screen; Visible sets the flag.
        Assert.Equal(0, gpu.Top(0, new uint[] { 0 }));
        frame = gpu.Drain();
        Assert.True(frame.ScreenFallback);
        Assert.Equal(0, gpu.Visible());
        Assert.True(gpu.Drain().Visible);
    }

    [Fact]
    public void Drain_tiles_rows_runs_clipping_and_clears_state()
    {
        var gpu = new Draw9WebGpuTarget(64, 16);
        var full = DrainFull(gpu);
        Assert.Equal(64 * 16 * 4, full.Uploads[0].Rgba.Length);
        Assert.Equal(0u, gpu.Cpu.Pixel(0, 0, 0));
        Assert.False(gpu.Drain().Uploads.Any());

        Alloc(gpu, 2, 1, 1, 0xFFFFFFFFu);
        DrainImages(gpu);
        // Two separated changed areas produce two tile runs in one row.
        Assert.Equal(0, gpu.Line(0, P(4, 4), P(4, 4), 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        Assert.Equal(0, gpu.Line(0, P(40, 4), P(40, 4), 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        var frame = gpu.Drain();
        Assert.True(frame.ScreenFallback);
        var uploads = frame.Uploads.Where(u => u.Id == 0).ToArray();
        Assert.Equal(2, uploads.Length);
        Assert.Equal((2, 2, 14, 4), (uploads[0].X, uploads[0].Y, uploads[0].W, uploads[0].H));
        Assert.Equal((32, 2, 10, 4), (uploads[1].X, uploads[1].Y, uploads[1].W, uploads[1].H));
        Assert.Equal(14 * 4 * 4, uploads[0].Rgba.Length);
        Assert.Equal(0xFF, uploads[0].Rgba[(4 - 2) * 14 * 4 + (4 - 2) * 4 + 3]);

        // No pixel changed: a forced screen dirty produces no upload.
        Assert.Equal(0, gpu.Draw(0, 2, 0, R(1, 1, 2, 2), P(0, 0), P(0, 0), Draw9Op.D));
        frame = gpu.Drain();
        Assert.True(frame.ScreenFallback);
        Assert.DoesNotContain(frame.Uploads, u => u.Id == 0);

        // After a dirty drain, a fallback with no marked screen rectangle uploads nothing.
        Assert.Equal(0, gpu.Line(0, P(20, 10), P(20, 10), 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        Assert.Contains(gpu.Drain().Uploads, u => u.Id == 0);
        Assert.Equal(0, gpu.Top(0, new uint[] { 0 }));
        Assert.DoesNotContain(gpu.Drain().Uploads, u => u.Id == 0);

        // Right/bottom edge tiles clamp to the screen size.
        var small = new Draw9WebGpuTarget(20, 20);
        DrainFull(small);
        Alloc(small, 2, 1, 1, 0xFFFFFFFFu);
        DrainImages(small);
        Assert.Equal(0, small.Line(0, P(19, 19), P(19, 19), 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        var edge = Assert.Single(small.Drain().Uploads, u => u.Id == 0);
        Assert.Equal((17, 17, 3, 3), (edge.X, edge.Y, edge.W, edge.H));

        // Multi-row change emits per-row runs.
        var rows = new Draw9WebGpuTarget(32, 32);
        DrainFull(rows);
        Alloc(rows, 2, 1, 1, 0xFFFFFFFFu);
        DrainImages(rows);
        Assert.Equal(0, rows.Line(0, P(20, 20), P(20, 36), 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        var rowFrame = rows.Drain();
        Assert.NotEmpty(rowFrame.Uploads);
        Assert.All(rowFrame.Uploads, u => Assert.True(u.H <= 16));
        Assert.Contains(rowFrame.Uploads, u => u.Y >= 16 && u.Y < 32);

        // Changes to an image that has no pixels still clear dirty cleanly.
        var missing = new Draw9WebGpuTarget(8, 8);
        DrainFull(missing);
        Alloc(missing, 5, 2, 2, 0);
        Assert.Equal(0, missing.ImageFree(5));
        Assert.Empty(missing.Drain().Uploads);
    }
    [Fact]
    public void String_clip_bounds_and_missing_pixels_and_snapshots()
    {
        var gpu = new Draw9WebGpuTarget(32, 32);
        DrainFull(gpu);
        Alloc(gpu, 2, 1, 1, 0xFFFFFFFFu);
        Alloc(gpu, 3, 4, 4, 0);
        Assert.Equal(0, gpu.ImageWrite(3, R(0, 0, 4, 4),
            Enumerable.Repeat((byte)0xFF, 64).ToArray()));
        DrainImages(gpu);
        Assert.Equal(0, gpu.FontInit(4, 95, 5));
        Assert.Equal(0, gpu.FontChar(4, 3, 65, R(0, 0, 2, 2), P(0, 0), 0, 2));
        DrainImages(gpu);
        Assert.Equal(0, gpu.String(0, 2, 4, P(5, 5), R(1, 1, 6, 6), P(0, 0),
            new ushort[] { 65 }, 0, P(0, 0)));
        var frame = gpu.Drain();
        var up = Assert.Single(frame.Uploads, u => u.Id == 0);
        Assert.Equal((5, 1, 1, 1), (up.X, up.Y, up.W, up.H));

        // A dirty font id without an image is skipped.
        var missing = new Draw9WebGpuTarget(8, 8);
        DrainFull(missing);
        Assert.Equal(0, missing.FontInit(9, 4, 5));
        Assert.Empty(missing.Drain().Uploads);

        // First upload copies the snapshot; a non-changing fallback doesn't upload.
        var snap = new Draw9WebGpuTarget(16, 16);
        Assert.Equal(0, snap.ImageWrite(0, R(0, 0, 1, 1), new byte[] { 255, 255, 255, 255 }));
        Assert.Single(snap.Drain().Uploads);
        Alloc(snap, 2, 1, 1, 0x00000000u);
        DrainImages(snap);
        Assert.Equal(0, snap.Line(0, P(0, 0), P(0, 0), 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        Assert.DoesNotContain(snap.Drain().Uploads, u => u.Id == 0);

        // Later uploads also update the snapshot; a transparent repaint stays clean.
        var snap2 = new Draw9WebGpuTarget(16, 16);
        DrainFull(snap2);
        Alloc(snap2, 2, 1, 1, 0xFFFFFFFFu);
        Alloc(snap2, 3, 1, 1, 0x00000000u);
        DrainImages(snap2);
        Assert.Equal(0, snap2.Line(0, P(4, 4), P(4, 4), 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        Assert.Contains(snap2.Drain().Uploads, u => u.Id == 0);
        Assert.Equal(0, snap2.Line(0, P(4, 4), P(4, 4), 0, 0, 0, 3, P(0, 0), Draw9Op.S));
        Assert.DoesNotContain(snap2.Drain().Uploads, u => u.Id == 0);
    }

    [Fact]
    public void Empty_poly_does_not_mark_the_screen()
    {
        var gpu = new Draw9WebGpuTarget(16, 16);
        DrainFull(gpu);
        Assert.False(ScreenDirtyAny(gpu));
        Assert.Equal(0, gpu.Poly(0, ReadOnlySpan<Draw9Point>.Empty, 0, 0, 0, 1, P(0, 0), Draw9Op.S));
        Assert.False(ScreenDirtyAny(gpu));
    }

    [Fact]
    public void Tile_edge_cases_and_consecutive_runs()
    {
        // No changed pixels on the last row and right-edge tile must not index out of bounds.
        var edge = new Draw9WebGpuTarget(20, 20);
        DrainFull(edge);
        Alloc(edge, 2, 1, 1, 0xFFFFFFFFu);
        DrainImages(edge);
        Assert.Equal(0, edge.Draw(0, 2, 0, R(17, 19, 20, 20), P(0, 0), P(0, 0), Draw9Op.D));
        Assert.True(edge.Drain().ScreenFallback);
        Assert.Empty(edge.Drain().Uploads);

        // Consecutive changed tiles starting at tile 0 stay one run (runStart stays 0).
        var runs = new Draw9WebGpuTarget(64, 16);
        DrainFull(runs);
        Alloc(runs, 2, 1, 1, 0xFFFFFFFFu);
        DrainImages(runs);
        Assert.Equal(0, runs.Line(0, P(4, 4), P(20, 4), 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        var frame = runs.Drain();
        var up = Assert.Single(frame.Uploads, u => u.Id == 0);
        Assert.Equal((2, 2, 20, 4), (up.X, up.Y, up.W, up.H));

        // A dirty region spanning two tile rows emits a run in each row.
        var rows = new Draw9WebGpuTarget(32, 32);
        DrainFull(rows);
        Alloc(rows, 2, 1, 1, 0xFFFFFFFFu);
        DrainImages(rows);
        Assert.Equal(0, rows.Line(0, P(10, 14), P(10, 18), 0, 0, 0, 2, P(0, 0), Draw9Op.S));
        var rframe = rows.Drain();
        var rups = rframe.Uploads.Where(u => u.Id == 0).ToArray();
        Assert.Equal(2, rups.Length);
        Assert.Equal((8, 12, 4, 4), (rups[0].X, rups[0].Y, rups[0].W, rups[0].H));
        Assert.Equal((8, 16, 4, 4), (rups[1].X, rups[1].Y, rups[1].W, rups[1].H));
    }

}
