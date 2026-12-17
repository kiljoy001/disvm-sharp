using DisVM;
using DisVM.Draw;

namespace DisVM.Tests;

public sealed class DrawNativeExtraTests
{
    private sealed class TestHost : IDisplayHost
    {
        public int Opens, Presents, Closes;
        public DisDisplay? OpenedDisplay;
        public string? Title;
        public DisDisplay? PresentedDisplay;
        public void Open(DisDisplay display, string title) { Opens++; OpenedDisplay = display; Title = title; }
        public void Present(DisDisplay display) { Presents++; PresentedDisplay = display; }
        public void Close() => Closes++;
    }

    private static (DrawNative Draw, NativeInvoker N, TestHost Host, DisVm Vm) MakeHost()
    {
        var output = new StringWriter();
        var vm = new DisVm(WordSize.Bits64, output);
        var host = new TestHost();
        var draw = DrawNative.Create(vm, host);
        return (draw, new NativeInvoker(vm, draw.Module), host, vm);
    }

    private static (DrawNative Draw, NativeInvoker N, DisVm Vm) Make()
    {
        var output = new StringWriter();
        var vm = new DisVm(WordSize.Bits64, output);
        var draw = DrawNative.Create(vm);
        return (draw, new NativeInvoker(vm, draw.Module), vm);
    }

    private static void SetPoint(NativeInvoker n, int slot, int x, int y) { n.Word(slot, x); n.Word(slot + 1, y); }
    private static void SetRect(NativeInvoker n, int slot, int x0, int y0, int x1, int y1)
    {
        n.Word(slot, x0); n.Word(slot + 1, y0); n.Word(slot + 2, x1); n.Word(slot + 3, y1);
    }
    private static (int X, int Y) PointResult(NativeInvoker n) => (n.ResultWord(0), n.ResultWord(n.Vm.Layout.WordBytes));
    private static DRect RectResult(NativeInvoker n)
    {
        int w = n.Vm.Layout.WordBytes;
        return DRect.Rect(n.ResultWord(0), n.ResultWord(w), n.ResultWord(2 * w), n.ResultWord(3 * w));
    }
    private static DisDisplay DisplayResult(NativeInvoker n)
        => (DisDisplay)((DisOpaque)n.Vm.Heap.Resolve(n.ResultHandle())!).Value;
    private static DisImage ImageResult(NativeInvoker n)
        => (DisImage)((DisOpaque)n.Vm.Heap.Resolve(n.ResultHandle())!).Value;
    private static DisFont FontResult(NativeInvoker n)
        => (DisFont)((DisOpaque)n.Vm.Heap.Resolve(n.ResultHandle())!).Value;
    private static DisScreen ScreenResult(NativeInvoker n)
        => (DisScreen)((DisOpaque)n.Vm.Heap.Resolve(n.ResultHandle())!).Value;
    private static DisImage? ImgArg(NativeInvoker n, int slot, DisImage img)
    {
        var op = n.Vm.Heap.NewOpaque(img);
        n.Ref(slot, op);
        return img;
    }

    private static int AllocDisplay(NativeInvoker n, DrawNative draw)
    {
        draw.Width = 8;
        draw.Height = 6;
        n.Invoke("Display.allocate");
        return n.ResultHandle();
    }

    [Fact]
    public void Points_math_scale_eq_in_and_errors()
    {
        var (_, n, _) = Make();
        SetPoint(n, 0, 5, 7); SetPoint(n, 2, 2, 3);
        n.Invoke("Point.add");
        Assert.Equal((7, 10), PointResult(n));
        SetPoint(n, 0, 5, 7); SetPoint(n, 2, 2, 3);
        n.Invoke("Point.sub");
        Assert.Equal((3, 4), PointResult(n));

        SetPoint(n, 0, 5, 7); n.Word(2, 3);
        n.Invoke("Point.mul");
        Assert.Equal((15, 21), PointResult(n));
        SetPoint(n, 0, 7, 9); n.Word(2, 3);
        n.Invoke("Point.div");
        Assert.Equal((2, 3), PointResult(n));
        SetPoint(n, 0, 7, 9); n.Word(2, 0);
        var ex = Assert.Throws<DisRuntimeException>(() => n.Invoke("Point.div"));
        Assert.Equal("zero divide", ex.Message);
        // Mul by zero is allowed and yields zero.
        SetPoint(n, 0, 7, 9); n.Word(2, 0); n.Invoke("Point.mul");
        Assert.Equal((0, 0), PointResult(n));

        n.Invoke("Screen.top"); Assert.Equal(0, n.ResultWord());
        n.Invoke("Screen.bottom"); Assert.Equal(0, n.ResultWord());

        SetPoint(n, 0, 1, 2); SetPoint(n, 2, 1, 2); n.Invoke("Point.eq"); Assert.Equal(1, n.ResultWord());
        SetPoint(n, 0, 1, 2); SetPoint(n, 2, 1, 3); n.Invoke("Point.eq"); Assert.Equal(0, n.ResultWord());
        SetPoint(n, 0, 2, 3); SetPoint(n, 2, 1, 3); n.Invoke("Point.eq"); Assert.Equal(0, n.ResultWord());

        SetRect(n, 2, 1, 2, 5, 6);
        foreach (var (x, y, expected) in new[]
        {
            (1, 2, 1), (4, 5, 1), (0, 2, 0), (5, 2, 0), (1, 1, 0), (1, 6, 0),
        })
        {
            SetPoint(n, 0, x, y); SetRect(n, 2, 1, 2, 5, 6); n.Invoke("Point.in");
            Assert.Equal(expected, n.ResultWord());
        }
    }

    [Fact]
    public void Rect_operations_and_rendering_from_limbo_arguments()
    {
        var (_, n, _) = Make();
        SetRect(n, 0, 10, 20, 2, 6);
        n.Invoke("Rect.canon");
        Assert.Equal(DRect.Rect(2, 6, 10, 20), RectResult(n));

        SetRect(n, 0, 2, 3, 8, 11);
        n.Invoke("Rect.dx"); Assert.Equal(6, n.ResultWord());
        SetRect(n, 0, 2, 3, 8, 11);
        n.Invoke("Rect.dy"); Assert.Equal(8, n.ResultWord());
        SetRect(n, 0, 2, 3, 8, 11);
        n.Invoke("Rect.size");
        Assert.Equal((6, 8), PointResult(n));

        SetRect(n, 0, 1, 2, 3, 4); SetRect(n, 4, 1, 2, 3, 4);
        n.Invoke("Rect.eq"); Assert.Equal(1, n.ResultWord());
        SetRect(n, 0, 1, 2, 3, 4); SetRect(n, 4, 1, 2, 3, 5);
        n.Invoke("Rect.eq"); Assert.Equal(0, n.ResultWord());

        foreach (var (r, s, expect) in new[]
        {
            (DRect.Rect(0, 0, 5, 5), DRect.Rect(4, 4, 10, 10), 1),
            (DRect.Rect(0, 0, 5, 5), DRect.Rect(5, 0, 10, 10), 0),
            (DRect.Rect(0, 0, 5, 5), DRect.Rect(0, 5, 5, 10), 0),
            (DRect.Rect(0, 0, 5, 5), DRect.Rect(10, 10, 20, 20), 0),
        })
        {
            SetRect(n, 0, r.Min.X, r.Min.Y, r.Max.X, r.Max.Y);
            SetRect(n, 4, s.Min.X, s.Min.Y, s.Max.X, s.Max.Y);
            n.Invoke("Rect.Xrect"); Assert.Equal(expect, n.ResultWord());
        }
        foreach (var (r, s, expect) in new[]
        {
            (DRect.Rect(2, 2, 8, 8), DRect.Rect(0, 0, 10, 10), 1),
            (DRect.Rect(0, 0, 10, 10), DRect.Rect(0, 0, 10, 10), 1),
            (DRect.Rect(-1, 2, 8, 8), DRect.Rect(0, 0, 10, 10), 0),
            (DRect.Rect(2, 2, 8, 11), DRect.Rect(0, 0, 10, 10), 0),
        })
        {
            SetRect(n, 0, r.Min.X, r.Min.Y, r.Max.X, r.Max.Y);
            SetRect(n, 4, s.Min.X, s.Min.Y, s.Max.X, s.Max.Y);
            n.Invoke("Rect.inrect"); Assert.Equal(expect, n.ResultWord());
        }

        SetRect(n, 0, 0, 0, 10, 10); SetRect(n, 4, 5, 5, 20, 20);
        n.Invoke("Rect.clip");
        Assert.Equal(DRect.Rect(5, 5, 10, 10), RectResult(n));
        Assert.Equal(1, n.ResultWord(4 * n.Vm.Layout.WordBytes));
        SetRect(n, 0, 0, 0, 10, 10); SetRect(n, 4, 20, 20, 30, 30);
        n.Invoke("Rect.clip");
        Assert.Equal(DRect.Rect(0, 0, 10, 10), RectResult(n));
        Assert.Equal(0, n.ResultWord(4 * n.Vm.Layout.WordBytes));

        SetRect(n, 0, 2, 3, 8, 9);
        foreach (var (x, y, expected) in new[] { (2, 3, 1), (7, 8, 1), (1, 3, 0), (8, 3, 0), (2, 2, 0), (2, 9, 0) })
        {
            SetRect(n, 0, 2, 3, 8, 9); SetPoint(n, 4, x, y); n.Invoke("Rect.contains");
            Assert.Equal(expected, n.ResultWord());
        }

        SetRect(n, 0, 2, 3, 5, 7); SetRect(n, 4, 1, 8, 6, 10);
        n.Invoke("Rect.combine");
        Assert.Equal(DRect.Rect(1, 3, 6, 10), RectResult(n));

        SetRect(n, 0, 2, 3, 5, 7); SetPoint(n, 4, 1, 2);
        n.Invoke("Rect.addpt"); Assert.Equal(DRect.Rect(3, 5, 6, 9), RectResult(n));
        SetRect(n, 0, 2, 3, 5, 7); SetPoint(n, 4, 1, 2);
        n.Invoke("Rect.subpt"); Assert.Equal(DRect.Rect(1, 1, 4, 5), RectResult(n));
        SetRect(n, 0, 2, 3, 9, 11); n.Word(4, 2);
        n.Invoke("Rect.inset"); Assert.Equal(DRect.Rect(4, 5, 7, 9), RectResult(n));
    }

    [Fact]
    public void Display_allocate_fields_colors_newimage_namedimage_and_close()
    {
        var (draw, n, host, vm) = MakeHost();
        Assert.Equal(640, draw.Width);
        Assert.Equal(480, draw.Height);
        // Close before display: host closes, no close event because Display is null.
        draw.Close();
        Assert.Equal(1, host.Closes);
        Assert.Empty(draw.InputEvents);

        int dh = AllocDisplay(n, draw);
        Assert.Equal(1, host.Opens);
        Assert.Equal("DisVM Draw", host.Title);
        Assert.Same(draw.Display, host.OpenedDisplay);
        Assert.Equal(DRect.Rect(0, 0, 8, 6), draw.Display!.Rect);
        var dHandle = (DisOpaque)n.Vm.Heap.Resolve(dh)!;
        Assert.Equal(5, dHandle.Data.Length / n.Vm.Layout.WordBytes);
        var images = new[] { draw.Display.Image, draw.Display.White, draw.Display.Black, draw.Display.Opaque, draw.Display.Transparent };
        for (int i = 0; i < images.Length; i++)
        {
            int h = n.Vm.Layout.ReadHandle(dHandle.Data, i * n.Vm.Layout.WordBytes);
            var opaque = (DisOpaque)n.Vm.Heap.Resolve(h)!;
            Assert.Same(images[i], opaque.Value);
        }

        n.Ref(0, dHandle); n.Word(1, unchecked((int)0x11223344u)); n.Invoke("Display.color");
        var colorImg = ImageResult(n);
        Assert.Equal(DisImage.ColorToRgba(unchecked((int)0x11223344u)), colorImg.GetRgba(0, 0));
        n.Ref(0, dHandle); n.Word(1, 0x11); n.Word(2, 0x22); n.Word(3, 0x33); n.Invoke("Display.rgb");
        var rgbImg = ImageResult(n);
        Assert.Equal(0xff112233u, rgbImg.GetRgba(0, 0));

        n.Ref(0, dHandle);
        SetRect(n, 1, 1, 1, 3, 3);
        n.Word(5, DrawChans.RGBA32.Descriptor);
        n.Word(6, 2);
        n.Word(7, unchecked((int)0x10203040u));
        n.Invoke("Display.newimage");
        var ni = ImageResult(n);
        Assert.Equal(DRect.Rect(1, 1, 3, 3), ni.R);
        Assert.Equal(2, ni.Repl);
        Assert.Equal(DisImage.ColorToRgba(unchecked((int)0x10203040u)), ni.GetRgba(1, 1));
        Assert.Contains(draw.Trace, t => t.StartsWith("newimage") && t.Contains("chans=") && t.Contains("->"));

        n.Ref(0, dHandle); n.String(1, "screen"); n.Invoke("Display.namedimage");
        Assert.Same(draw.Display.Image, ImageResult(n));
        n.Ref(0, dHandle); n.String(1, "nope"); n.Invoke("Display.namedimage");
        Assert.Equal(-1, n.ResultHandle());
        n.Ref(0, dHandle); n.NilRef(1); n.Invoke("Display.namedimage");
        Assert.Equal(-1, n.ResultHandle());

        n.NilRef(0); n.Word(1, 0);
        Assert.Equal("Draw: expected Display", Assert.Throws<DisRuntimeException>(() => n.Invoke("Display.color")).Message);
        n.NilRef(0); n.Word(1, 0);
        Assert.Equal("Draw: expected Display", Assert.Throws<DisRuntimeException>(() => n.Invoke("Display.rgb")).Message);
        n.NilRef(0); n.String(1, "x");
        Assert.Equal("Draw: expected Display", Assert.Throws<DisRuntimeException>(() => n.Invoke("Display.namedimage")).Message);
        // Display.newimage and Font.open use Disp too.
        n.NilRef(0);
        Assert.Equal("Draw: expected Display", Assert.Throws<DisRuntimeException>(() => n.Invoke("Display.newimage")).Message);
        n.NilRef(0); n.NilRef(1);
        Assert.Equal("Draw: expected Display", Assert.Throws<DisRuntimeException>(() => n.Invoke("Font.open")).Message);

        draw.Close();
        Assert.Equal(2, host.Closes);
        var ev = Assert.Single(draw.InputEvents);
        Assert.IsType<DrawCloseEvent>(ev);
    }

    [Fact]
    public void Screen_allocate_newwindow_and_fields()
    {
        var (draw, n, _) = Make();
        Assert.Equal("Screen.allocate: no display", Assert.Throws<DisRuntimeException>(() => n.Invoke("Screen.allocate")).Message);
        int dh = AllocDisplay(n, draw);
        var dHandle = (DisOpaque)n.Vm.Heap.Resolve(dh)!;

        n.NilRef(0); n.NilRef(1); n.Invoke("Screen.allocate");
        var screen = ScreenResult(n);
        Assert.Same(draw.Display, screen.Display);
        Assert.Same(draw.Display.Image, screen.Image);
        Assert.Same(draw.Display.White, screen.Fill);
        int w = n.Vm.Layout.WordBytes;
        var sh = (DisOpaque)n.Vm.Heap.Resolve(n.ResultHandle())!;
        Assert.Equal(0, n.Vm.Layout.ReadWord(sh.Data, 0));
        Assert.Same(screen.Image, ((DisOpaque)n.Vm.Heap.Resolve(n.Vm.Layout.ReadHandle(sh.Data, w))!).Value);
        Assert.Same(screen.Fill, ((DisOpaque)n.Vm.Heap.Resolve(n.Vm.Layout.ReadHandle(sh.Data, 2 * w))!).Value);

        // Image/fill arguments override display defaults and mark image.Screen.
        ImgArg(n, 0, draw.Display.Black); // slot0 image
        var custom = draw.Display.NewImage(DRect.Rect(0, 0, 2, 2), DrawChans.RGBA32, 0, 0);
        n.Ref(0, n.Vm.Heap.NewOpaque(custom)); n.Ref(1, n.Vm.Heap.NewOpaque(draw.Display.Black));
        n.Invoke("Screen.allocate");
        var screen2 = ScreenResult(n);
        Assert.Same(custom, screen2.Image);
        Assert.Same(draw.Display.Black, screen2.Fill);
        Assert.Same(screen2, custom.Screen);

        n.String(0, "not screen");
        Assert.Equal("Screen.newwindow: expected Screen", Assert.Throws<DisRuntimeException>(() => n.Invoke("Screen.newwindow")).Message);
        n.Ref(0, n.Vm.Heap.NewOpaque(screen));
        SetRect(n, 1, 1, 2, 4, 6); n.Word(5, 0); n.Word(6, unchecked((int)0xff00ff00u));
        n.Invoke("Screen.newwindow");
        var nw = ImageResult(n);
        Assert.Equal(DRect.Rect(1, 2, 4, 6), nw.R);
        Assert.Equal(DisImage.ColorToRgba(unchecked((int)0xff00ff00u)), nw.GetRgba(1, 2));
    }

    private static (DrawNative Draw, NativeInvoker N, DisDisplay D, DisImage Dst) WithDisplayImage()
    {
        var (draw, n, _) = Make();
        int dh = AllocDisplay(n, draw);
        var dHandle = (DisOpaque)n.Vm.Heap.Resolve(dh)!;
        n.Ref(0, dHandle);
        SetRect(n, 1, 0, 0, 8, 6);
        n.Word(5, DrawChans.RGBA32.Descriptor);
        n.Word(6, 0);
        n.Word(7, unchecked((int)0x0000ffffu)); // blue color RRGGBBAA? ColorToRgba -> ffff0000? check only use image
        n.Invoke("Display.newimage");
        var dst = ImageResult(n);
        return (draw, n, draw.Display!, dst);
    }

    [Fact]
    public void Image_draw_line_origin_pixels_ellipse_and_flush()
    {
        var (draw, n, d, dst) = WithDisplayImage();
        var dstHandle = n.Vm.Heap.NewOpaque(dst);
        var p0 = new DisImage[1];
        n.NilRef(0); n.Word(1, 0);
        Assert.Equal("Draw: nil destination", Assert.Throws<DisRuntimeException>(() => n.Invoke("Image.draw")).Message);
        n.NilRef(0); n.Word(1, 0);
        Assert.Equal("Draw: nil destination", Assert.Throws<DisRuntimeException>(() => n.Invoke("Image.line")).Message);
        n.NilRef(0); n.Word(1, 0);
        Assert.Equal("Draw: nil destination", Assert.Throws<DisRuntimeException>(() => n.Invoke("Image.lineop")).Message);
        n.NilRef(0); n.Word(1, 0);
        Assert.Equal("Draw: nil destination", Assert.Throws<DisRuntimeException>(() => n.Invoke("Image.fillellipse")).Message);
        n.NilRef(0); n.Word(1, 0);
        Assert.Equal("Draw: nil destination", Assert.Throws<DisRuntimeException>(() => n.Invoke("Image.text")).Message);
        n.NilRef(0);
        Assert.Equal("Draw: nil image", Assert.Throws<DisRuntimeException>(() => n.Invoke("Image.flush")).Message);
        n.NilRef(0); n.Word(1, 0); n.NilRef(5);
        Assert.Equal("Draw: nil image", Assert.Throws<DisRuntimeException>(() => n.Invoke("Image.readpixels")).Message);

        // Image.draw with default black source and default white matte.
        n.Ref(0, dstHandle); SetRect(n, 1, 1, 1, 3, 3); n.NilRef(5); n.NilRef(6); SetPoint(n, 7, 0, 0);
        n.Invoke("Image.draw");
        Assert.Contains(draw.Trace, t => t.StartsWith("draw dst="));
        Assert.Contains(draw.Trace, t => t.StartsWith("after draw "));

        // Explicit source/matte and clipping.
        var src = ImageHelper(d, 1, 1, 2, 2, 0xffffffffu, DrawChans.RGBA32);
        var matte = ImageHelper(d, 0, 0, 8, 6, 0xffffffffu, DrawChans.RGBA32);
        n.Ref(0, dstHandle); SetRect(n, 1, 0, 0, 8, 6); n.Ref(5, n.Vm.Heap.NewOpaque(src));
        n.Ref(6, n.Vm.Heap.NewOpaque(matte)); SetPoint(n, 7, 0, 0);
        n.Invoke("Image.draw");
        Assert.Equal(0xffffffffu, dst.GetRgba(1, 1));

        // Image.line and Image.lineop sample color at sp from source.
        var colored = ImageHelper(d, 0, 0, 2, 1, 0, DrawChans.RGBA32);
        colored.SetRgba(0, 0, 0xffff0000u);
        colored.SetRgba(1, 0, 0xff00ff00u);
        n.Ref(0, dstHandle); SetPoint(n, 1, 0, 4); SetPoint(n, 3, 4, 4); n.Word(7, 0);
        n.Ref(8, n.Vm.Heap.NewOpaque(colored)); SetPoint(n, 9, 0, 0);
        n.Invoke("Image.line");
        Assert.Equal(0xffff0000u, dst.GetRgba(2, 4));
        n.Ref(0, dstHandle); SetPoint(n, 1, 0, 5); SetPoint(n, 3, 4, 5); n.Word(7, 0);
        n.Ref(8, n.Vm.Heap.NewOpaque(colored)); SetPoint(n, 9, 1, 0);
        n.Invoke("Image.lineop");
        Assert.Equal(0xff00ff00u, dst.GetRgba(2, 5));
        // Default source is display black.
        n.Ref(0, dstHandle); SetPoint(n, 1, 0, 2); SetPoint(n, 3, 2, 2); n.Word(7, 0); n.NilRef(8); SetPoint(n, 9, 0, 0);
        n.Invoke("Image.line");
        Assert.Equal(0xff000000u, dst.GetRgba(2, 2));

        // Image.origin moves R and ClipR and returns 1.
        n.Ref(0, n.Vm.Heap.NewOpaque(src)); SetPoint(n, 1, 2, 3); SetPoint(n, 3, 5, 7);
        n.Invoke("Image.origin");
        Assert.Equal(1, n.ResultWord());
        Assert.Equal(DRect.Rect(4, 5, 5, 6), src.R);
        Assert.Equal(DRect.Rect(4, 5, 5, 6), src.ClipR);
        n.NilRef(0); SetPoint(n, 1, 2, 3); SetPoint(n, 3, 5, 7);
        n.Invoke("Image.origin");
        Assert.Equal(-1, n.ResultWord());

        // Image.fillellipse default and explicit source.
        n.Ref(0, dstHandle); SetPoint(n, 1, 4, 3); n.Word(3, 2); n.Word(4, 2); n.NilRef(5); SetPoint(n, 6, 0, 0);
        n.Invoke("Image.fillellipse");
        Assert.Contains(draw.Trace, t => t.StartsWith("fillellipse "));
        Assert.Contains(draw.Trace, t => t.StartsWith("after ellipse "));
        var ellipseColor = ImageHelper(d, 0, 0, 1, 1, 0xffff00ffu, DrawChans.RGBA32);
        n.Ref(0, dstHandle); SetPoint(n, 1, 1, 1); n.Word(3, 1); n.Word(4, 1);
        n.Ref(5, n.Vm.Heap.NewOpaque(ellipseColor)); SetPoint(n, 6, 0, 0);
        n.Invoke("Image.fillellipse");
        Assert.Equal(0xffff00ffu, dst.GetRgba(1, 1));

        // Image.flush records trace, sets last presented, and calls host only if image has display.
        int beforePresent = draw.PresentCount;
        n.Ref(0, dstHandle); n.Invoke("Image.flush");
        Assert.Equal(beforePresent + 1, draw.PresentCount);
        Assert.Same(dst, draw.LastPresented);
        Assert.Contains(draw.Trace, t => t.StartsWith("flush "));
        var heap = new DisHeap(WordSize.Bits64);
        var noDisplay = heap.NewDisplay(4, 4).NewImage(DRect.Rect(0, 0, 4, 4), DrawChans.RGBA32, 0, 0);
        // Detach display not possible; null Display is only via direct construction? DisImage display readonly. Use heap create via reflection? skip.
    }

    private static DisImage ImageHelper(DisDisplay d, int x0, int y0, int x1, int y1, uint fill, DrawChans chans)
    {
        var img = d.NewImage(DRect.Rect(x0, y0, x1, y1), chans, 0, 0);
        for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++) img.SetRgba(x, y, fill);
        return img;
    }

    [Fact]
    public void Image_pixels_slices_write_read_and_truncation()
    {
        var (_, n, _, dst) = WithDisplayImage();
        var op = n.Vm.Heap.NewOpaque(dst);
        // nil data returns -1.
        n.Ref(0, op); SetRect(n, 1, 0, 0, 1, 1); n.NilRef(5); n.Invoke("Image.readpixels");
        Assert.Equal(-1, n.ResultWord());

        // Read pixels into a slice at non-zero offset.
        var baseArr = n.ByteArray(5, new byte[] { 0xAA, 0xAA, 0xAA, 0xAA, 0xAA });
        var slice = n.Vm.Heap.AllocateSlice(baseArr, 1, 4);
        dst.SetRgba(0, 0, 0x11223344u);
        n.Ref(0, op); SetRect(n, 1, 0, 0, 1, 1); n.Ref(5, slice);
        n.Invoke("Image.readpixels");
        Assert.Equal(4, n.ResultWord());
        Assert.Equal(new byte[] { 0xAA, 0x22, 0x33, 0x44, 0x11 }, baseArr.Data);

        // Write pixels from a slice.
        var wbase = n.ByteArray(7, new byte[] { 0x99, 0xA1, 0xB2, 0xC3, 0xD4, 0x99, 0x99 });
        var wslice = n.Vm.Heap.AllocateSlice(wbase, 1, 4);
        n.Ref(0, op); SetRect(n, 1, 1, 1, 2, 2); n.Ref(5, wslice);
        n.Invoke("Image.writepixels");
        Assert.Equal(4, n.ResultWord());
        Assert.Equal(0xD4A1B2C3u, dst.GetRgba(1, 1));

        var bad = n.ByteArray(5, new byte[2]);
        n.Ref(0, op); SetRect(n, 1, 0, 0, 1, 1); n.Ref(5, bad); n.Invoke("Image.readpixels");
        Assert.Equal(0, n.ResultWord());
    }

    [Fact]
    public void Image_text_font_open_width_and_args()
    {
        var (draw, n, d, dst) = WithDisplayImage();
        string fontPath = Path.Combine(AppContext.BaseDirectory, "fixtures", "fonts", "ascii.6x10.font");
        draw.FontPath = fontPath;
        n.Invoke("Display.allocate");
        int dh2 = n.ResultHandle();

        // FontOpen default "*default*" using file overload.
        n.Handle(0, dh2); n.NilRef(1); n.Invoke("Font.open");
        var font = FontResult(n);
        Assert.Equal(10, font.Height);
        Assert.Equal(8, font.Ascent);

        // Explicit font path argument and FontText/FontBytes provided branch.
        draw.FontText = File.ReadAllText(fontPath);
        draw.FontBytes = p => File.ReadAllBytes(p);
        n.Handle(0, dh2); n.String(1, fontPath); n.Invoke("Font.open");
        var font2 = FontResult(n);
        Assert.Equal(10, font2.Height);
        // FontText provided but FontBytes null must use file overload.
        draw.FontBytes = null;
        n.Handle(0, dh2); n.String(1, fontPath); n.Invoke("Font.open");
        Assert.Equal(10, FontResult(n).Height);
        // FontText null but FontBytes provided must use file overload too.
        draw.FontText = null;
        draw.FontBytes = p => File.ReadAllBytes(p);
        n.Handle(0, dh2); n.String(1, fontPath); n.Invoke("Font.open");
        Assert.Equal(10, FontResult(n).Height);

        // Font.width nil handling and real width.
        var fop = n.Vm.Heap.NewOpaque(font);
        n.NilRef(0); n.String(1, "abc"); n.Invoke("Font.width"); Assert.Equal(0, n.ResultWord());
        n.Ref(0, fop); n.String(1, "abc"); n.Invoke("Font.width"); Assert.Equal(18, n.ResultWord());
        n.Ref(0, fop); n.String(1, ""); n.Invoke("Font.width"); Assert.Equal(0, n.ResultWord());
        n.Ref(0, fop); n.NilRef(1); n.Invoke("Font.width"); Assert.Equal(0, n.ResultWord());

        // Image.text nil font error.
        var dstOp = n.Vm.Heap.NewOpaque(dst);
        n.Ref(0, dstOp); SetPoint(n, 1, 0, 0); n.NilRef(3); SetPoint(n, 4, 0, 0); n.NilRef(6); n.String(7, "A");
        Assert.Equal("Draw: nil font", Assert.Throws<DisRuntimeException>(() => n.Invoke("Image.text")).Message);

        // Draw text with default white source, nil string -> returns start point.
        n.Ref(0, dstOp); SetPoint(n, 1, 1, 1); n.NilRef(3); SetPoint(n, 4, 0, 0); n.Ref(6, fop); n.NilRef(7);
        n.Invoke("Image.text");
        Assert.Equal((1, 1), PointResult(n));
        Assert.Contains(draw.Trace, t => t.StartsWith("text "));
        Assert.Contains(draw.Trace, t => t.StartsWith("after text "));

        // Draw text with explicit source color and string.
        for (int y = dst.R.Min.Y; y < dst.R.Max.Y; y++)
            for (int x = dst.R.Min.X; x < dst.R.Max.X; x++) dst.SetRgba(x, y, 0);
        var colorSrc = ImageHelper(d, 0, 0, 1, 1, 0xffff0000u, DrawChans.RGBA32);
        n.Ref(0, dstOp); SetPoint(n, 1, 0, 0); n.Ref(3, n.Vm.Heap.NewOpaque(colorSrc)); SetPoint(n, 4, 0, 0);
        n.Ref(6, fop); n.String(7, "A");
        n.Invoke("Image.text");
        Assert.Equal((6, 0), PointResult(n));
        bool sawRed = false;
        for (int y = dst.R.Min.Y; y < dst.R.Max.Y; y++)
            for (int x = dst.R.Min.X; x < dst.R.Max.X; x++)
                if ((dst.GetRgba(x, y) & 0x00ffffffu) == 0x00ff0000u) sawRed = true;
        Assert.True(sawRed);
    }

    [Fact]
    public void Rect_touch_symmetric_and_clip_disjoint_axes()
    {
        var (_, n, _) = Make();
        foreach (var (r, s) in new[]
        {
            (DRect.Rect(5, 0, 10, 10), DRect.Rect(0, 0, 5, 5)),
            (DRect.Rect(0, 5, 10, 10), DRect.Rect(0, 0, 5, 5)),
            (DRect.Rect(0, 0, 5, 5), DRect.Rect(5, 0, 10, 10)),
            (DRect.Rect(0, 0, 5, 5), DRect.Rect(0, 5, 5, 10)),
        })
        {
            SetRect(n, 0, r.Min.X, r.Min.Y, r.Max.X, r.Max.Y);
            SetRect(n, 4, s.Min.X, s.Min.Y, s.Max.X, s.Max.Y);
            n.Invoke("Rect.Xrect"); Assert.Equal(0, n.ResultWord());
            n.Invoke("Rect.clip");
            Assert.Equal(r, RectResult(n));
            Assert.Equal(0, n.ResultWord(4 * n.Vm.Layout.WordBytes));
        }
        // Overlap in x but disjoint in y, and vice versa.
        foreach (var (r, s) in new[]
        {
            (DRect.Rect(0, 0, 5, 5), DRect.Rect(0, 5, 5, 10)),
            (DRect.Rect(0, 0, 5, 5), DRect.Rect(5, 0, 10, 5)),
        })
        {
            SetRect(n, 0, r.Min.X, r.Min.Y, r.Max.X, r.Max.Y);
            SetRect(n, 4, s.Min.X, s.Min.Y, s.Max.X, s.Max.Y);
            n.Invoke("Rect.clip");
            Assert.Equal(r, RectResult(n));
            Assert.Equal(0, n.ResultWord(4 * n.Vm.Layout.WordBytes));
        }
    }

    [Fact]
    public void Screen_allocate_uses_image_display_without_native_display()
    {
        var (draw, n, _) = Make();
        var otherHeap = new DisHeap(WordSize.Bits64);
        var otherDisplay = otherHeap.NewDisplay(4, 4);
        var image = otherDisplay.NewImage(DRect.Rect(0, 0, 2, 2), DrawChans.RGBA32, 0, 0);
        n.Ref(0, n.Vm.Heap.NewOpaque(image)); n.NilRef(1);
        n.Invoke("Screen.allocate");
        var screen = ScreenResult(n);
        Assert.Same(otherDisplay, screen.Display);
        Assert.Same(image, screen.Image);
        Assert.Same(otherDisplay.White, screen.Fill);
        Assert.Null(draw.Display);
    }

    [Fact]
    public void Flush_presents_to_host_and_trace_uses_real_centre()
    {
        var output = new StringWriter();
        var vm = new DisVm(WordSize.Bits64, output);
        var host = new TestHost();
        var draw = DrawNative.Create(vm, host);
        var n = new NativeInvoker(vm, draw.Module);
        int dh = AllocDisplay(n, draw);
        n.Handle(0, dh); SetRect(n, 1, 1, 1, 5, 5); n.Word(5, DrawChans.RGBA32.Descriptor); n.Word(6, 0);
        n.Word(7, unchecked((int)0x11223344u));
        n.Invoke("Display.newimage");
        var img = ImageResult(n);
        n.Ref(0, n.Vm.Heap.NewOpaque(img));
        n.Invoke("Image.flush");
        Assert.Equal(1, draw.PresentCount);
        Assert.Equal(1, host.Presents);
        Assert.Same(draw.Display, host.PresentedDisplay);
        Assert.Same(img, draw.LastPresented);
        Assert.Contains(draw.Trace, t => t.StartsWith("flush ") &&
            t.Contains($"centre={img.GetRgba(3, 3):x8}") && t.Contains($"p00={img.GetRgba(0, 0):x8}"));
    }

    [Fact]
    public void Font_open_explicit_bogus_path_and_custom_font_bytes_branch()
    {
        var (draw, n, _, _) = WithDisplayImage();
        n.Invoke("Display.allocate");
        int dh = n.ResultHandle();
        string fontPath = Path.Combine(AppContext.BaseDirectory, "fixtures", "fonts", "ascii.6x10.font");
        draw.FontPath = fontPath;
        // Explicit bogus path uses the name (not the default) and fails.
        n.Handle(0, dh); n.String(1, "/no/such/font.font");
        Assert.ThrowsAny<IOException>(() => n.Invoke("Font.open"));
        // Provided FontText/FontBytes branch works even when the path does not exist on disk.
        draw.FontText = File.ReadAllText(fontPath);
        draw.FontBytes = p => File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(fontPath)!, Path.GetFileName(p)));
        n.Handle(0, dh); n.String(1, "/virtual/custom.font"); n.Invoke("Font.open");
        Assert.Equal(10, FontResult(n).Height);
        // FontText present but FontBytes null must use the file overload and fail on bogus path.
        draw.FontBytes = null;
        n.Handle(0, dh); n.String(1, "/virtual/custom.font");
        Assert.ThrowsAny<IOException>(() => n.Invoke("Font.open"));
    }

    [Fact]
    public void Image_draw_and_text_and_ellipse_ignore_explicit_null_fallbacks_distinctly()
    {
        var (_, n, d, dst) = WithDisplayImage();
        var dstOp = n.Vm.Heap.NewOpaque(dst);
        // Image.text nil font still error; Image.fillellipse explicit source color.
        var color = ImageHelper(d, 0, 0, 1, 1, 0xffff00ffu, DrawChans.RGBA32);
        n.Ref(0, dstOp); SetPoint(n, 1, 1, 1); n.Word(3, 1); n.Word(4, 1);
        n.Ref(5, n.Vm.Heap.NewOpaque(color)); SetPoint(n, 6, 0, 0);
        n.Invoke("Image.fillellipse");
        Assert.Equal(0xffff00ffu, dst.GetRgba(1, 1));
        // Image.draw explicit matte alpha0 over a different source color.
        var matte = ImageHelper(d, 0, 0, 8, 6, 0x00000000u, DrawChans.RGBA32);
        var src = ImageHelper(d, 0, 0, 8, 6, 0xffffffffu, DrawChans.RGBA32);
        n.Ref(0, dstOp); SetRect(n, 1, 0, 0, 8, 6); n.Ref(5, n.Vm.Heap.NewOpaque(src));
        n.Ref(6, n.Vm.Heap.NewOpaque(matte)); SetPoint(n, 7, 0, 0);
        n.Invoke("Image.draw");
        // Existing pixel at (1,1) remains magenta because transparent matte suppresses source.
        Assert.Equal(0xffff00ffu, dst.GetRgba(1, 1));
    }
}
