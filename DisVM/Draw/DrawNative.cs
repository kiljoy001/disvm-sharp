namespace DisVM.Draw;

/// <summary>
/// Native Draw module for the slice-(g)/(h) subset. Limbo-visible objects are
/// opaque handles; the chosen Draw program never reads Display/Image fields,
/// so return values only need to be passed back to native methods. The
/// signature table comes from libinterp/drawmod.h (module/draw.m).
/// </summary>
public sealed class DrawNative
{
    public const string DefaultFontPath = "*default*";

    private readonly DisVm _vm;
    private readonly IDisplayHost? _host;

    private DrawNative(DisVm vm, IDisplayHost? host)
    {
        _vm = vm;
        _host = host;
        Module = BuildModule();
    }

    public DisNativeModule Module { get; }

    public int Width { get; set; } = 640;
    public int Height { get; set; } = 480;
    public string FontPath { get; set; } = DefaultFontPath;
    public string? FontText { get; set; }
    public Func<string, byte[]?>? FontBytes { get; set; }
    public DisDisplay? Display { get; private set; }
    public int PresentCount { get; private set; }
    public DisImage? LastPresented { get; private set; }
    public Queue<DrawInputEvent> InputEvents { get; } = new();
    public List<string> Trace { get; } = new();

    public static DrawNative Create(DisVm vm, IDisplayHost? host = null)
        => new DrawNative(vm, host);

    private DisNativeModule BuildModule()
    {
        var d = this;
        return new DisNativeModule("Draw")
            .Export("Point.add", 0x095a87a7, (v, f) => d.PointBinary(f, 0))
            .Export("Point.sub", 0x095a87a7, (v, f) => d.PointBinary(f, 1))
            .Export("Point.mul", 0x7f0ac44e, (v, f) => d.PointScale(f, 0))
            .Export("Point.div", 0x7f0ac44e, (v, f) => d.PointScale(f, 1))
            .Export("Point.eq", unchecked((int)0xd0634e59), (v, f) => d.PointEq(f))
            .Export("Point.in", unchecked((int)0xcf69adf9), (v, f) => d.PointIn(f))
            .Export("Rect.canon", unchecked((int)0xe969971c), (v, f) => d.RectCanon(f))
            .Export("Rect.dx", unchecked((int)0x8db540cc), (v, f) => d.RectSizeWord(f, 0))
            .Export("Rect.dy", unchecked((int)0x8db540cc), (v, f) => d.RectSizeWord(f, 1))
            .Export("Rect.size", 0x3ecfd83e, (v, f) => d.RectSize(f))
            .Export("Rect.eq", unchecked((int)0xd1fbcdc0), (v, f) => d.RectEq(f))
            .Export("Rect.Xrect", unchecked((int)0xd1fbcdc0), (v, f) => d.RectXrect(f))
            .Export("Rect.inrect", unchecked((int)0xd1fbcdc0), (v, f) => d.RectInrect(f))
            .Export("Rect.clip", 0x1ad68a89, (v, f) => d.RectClip(f))
            .Export("Rect.contains", 0x5f13af31, (v, f) => d.RectContains(f))
            .Export("Rect.combine", 0x35d786ac, (v, f) => d.RectCombine(f))
            .Export("Rect.addpt", unchecked((int)0xbcba91ad), (v, f) => d.RectPoint(f, 0))
            .Export("Rect.subpt", unchecked((int)0xbcba91ad), (v, f) => d.RectPoint(f, 1))
            .Export("Rect.inset", 0x01fabb24, (v, f) => d.RectInset(f))
            .Export("Screen.allocate", 0x1e813b8a, (v, f) => d.ScreenAllocate(f))
            .Export("Screen.newwindow", unchecked((int)0xcf19f7a8), (v, f) => d.ScreenNewWindow(f))
            .Export("Screen.top", unchecked((int)0xe2817b5f), (v, f) => { v.SetReturnWord(f, 0); })
            .Export("Screen.bottom", unchecked((int)0xe2817b5f), (v, f) => { v.SetReturnWord(f, 0); })
            .Export("Display.allocate", unchecked((int)0x74694470), (v, f) => d.DisplayAllocate(f))
            .Export("Display.color", unchecked((int)0xac54c4aa), (v, f) => d.DisplayColor(f))
            .Export("Display.newimage", unchecked((int)0xb8479988), (v, f) => d.DisplayNewImage(f))
            .Export("Display.rgb", unchecked((int)0x8e71a513), (v, f) => d.DisplayRgb(f))
            .Export("Display.namedimage", 0x47522dfe, (v, f) => d.DisplayNamedImage(f))
            .Export("Image.draw", unchecked((int)0xe2951762), (v, f) => d.ImageDraw(f))
            .Export("Image.line", 0x7288c7b9, (v, f) => d.ImageLine(f, false))
            .Export("Image.lineop", unchecked((int)0xe34363b9), (v, f) => d.ImageLine(f, true))
            .Export("Image.origin", unchecked((int)0x9171b0bd), (v, f) => d.ImageOrigin(f))
            .Export("Font.width", 0x1c70cba4, (v, f) => d.FontWidth(f))
            .Export("Image.readpixels", unchecked((int)0x93d30c7c), (v, f) => d.ImagePixels(f, false))
            .Export("Image.writepixels", unchecked((int)0x93d30c7c), (v, f) => d.ImagePixels(f, true))
            .Export("Image.fillellipse", unchecked((int)0xc2961c2b), (v, f) => d.ImageFillEllipse(f))
            .Export("Image.text", unchecked((int)0xa5927686), (v, f) => d.ImageText(f))
            .Export("Image.flush", unchecked((int)0xb09fc26e), (v, f) => d.ImageFlush(f))
            .Export("Font.open", unchecked((int)0xddcb2ff0), (v, f) => d.FontOpen(f));
    }

    /// <summary>Queue a host input event (Avalonia forwards here on the UI thread).</summary>
    public void PostEvent(DrawInputEvent ev) => InputEvents.Enqueue(ev);

    public void Close()
    {
        _host?.Close();
        if (Display is not null) PostEvent(new DrawCloseEvent(0));
    }

    private DisDisplay Disp(DisFrame f, int arg)
        => _vm.ReadArgRef(f, arg) is DisOpaque { Value: DisDisplay d }
            ? d : throw new DisRuntimeException("Draw: expected Display");

    private DisImage? Img(DisFrame f, int arg)
        => _vm.ReadArgRef(f, arg) is DisOpaque { Value: DisImage i } ? i : null;

    private DisFont? Font(DisFrame f, int arg)
        => _vm.ReadArgRef(f, arg) is DisOpaque { Value: DisFont ft } ? ft : null;

    private static DRect Rect(DisVm vm, DisFrame f, int arg)
        => DRect.Rect(vm.ReadArgWord(f, arg), vm.ReadArgWord(f, arg + 1),
                      vm.ReadArgWord(f, arg + 2), vm.ReadArgWord(f, arg + 3));

    private static DPoint Pt(DisVm vm, DisFrame f, int arg)
        => new(vm.ReadArgWord(f, arg), vm.ReadArgWord(f, arg + 1));

    private void SetReturnRect(DisFrame f, DRect r)
    {
        var (buffer, offset) = _vm.ReturnStorage(f);
        _vm.Layout.WriteWord(buffer, offset, r.Min.X);
        _vm.Layout.WriteWord(buffer, offset + _vm.Layout.WordBytes, r.Min.Y);
        _vm.Layout.WriteWord(buffer, offset + 2 * _vm.Layout.WordBytes, r.Max.X);
        _vm.Layout.WriteWord(buffer, offset + 3 * _vm.Layout.WordBytes, r.Max.Y);
    }

    private void PointBinary(DisFrame f, int op)
    {
        DPoint p = Pt(_vm, f, 0);
        DPoint q = Pt(_vm, f, 2);
        _vm.SetReturnPoint(f, op == 0 ? p.X + q.X : p.X - q.X,
                              op == 0 ? p.Y + q.Y : p.Y - q.Y);
    }

    private void PointScale(DisFrame f, int op)
    {
        DPoint p = Pt(_vm, f, 0);
        int n = _vm.ReadArgWord(f, 2);
        if (op == 1 && n == 0)
            throw new DisRuntimeException("zero divide");
        _vm.SetReturnPoint(f, op == 0 ? p.X * n : p.X / n,
                              op == 0 ? p.Y * n : p.Y / n);
    }

    private void PointEq(DisFrame f)
    {
        DPoint p = Pt(_vm, f, 0);
        DPoint q = Pt(_vm, f, 2);
        _vm.SetReturnWord(f, p.X == q.X && p.Y == q.Y ? 1 : 0);
    }

    private void PointIn(DisFrame f)
    {
        DPoint p = Pt(_vm, f, 0);
        DRect r = Rect(_vm, f, 2);
        _vm.SetReturnWord(f, p.X >= r.Min.X && p.X < r.Max.X &&
                             p.Y >= r.Min.Y && p.Y < r.Max.Y ? 1 : 0);
    }

    private void RectCanon(DisFrame f)
    {
        DRect r = Rect(_vm, f, 0);
        SetReturnRect(f, DRect.Rect(Math.Min(r.Min.X, r.Max.X), Math.Min(r.Min.Y, r.Max.Y),
                                    Math.Max(r.Min.X, r.Max.X), Math.Max(r.Min.Y, r.Max.Y)));
    }

    private void RectSizeWord(DisFrame f, int which)
    {
        DRect r = Rect(_vm, f, 0);
        _vm.SetReturnWord(f, which == 0 ? r.Max.X - r.Min.X : r.Max.Y - r.Min.Y);
    }

    private void RectSize(DisFrame f)
    {
        DRect r = Rect(_vm, f, 0);
        _vm.SetReturnPoint(f, r.Max.X - r.Min.X, r.Max.Y - r.Min.Y);
    }

    private void RectEq(DisFrame f)
        => _vm.SetReturnWord(f, Rect(_vm, f, 0) == Rect(_vm, f, 4) ? 1 : 0);

    private void RectXrect(DisFrame f)
    {
        DRect r = Rect(_vm, f, 0), s = Rect(_vm, f, 4);
        _vm.SetReturnWord(f, r.Min.X < s.Max.X && s.Min.X < r.Max.X &&
                             r.Min.Y < s.Max.Y && s.Min.Y < r.Max.Y ? 1 : 0);
    }

    private void RectInrect(DisFrame f)
    {
        DRect r = Rect(_vm, f, 0), s = Rect(_vm, f, 4);
        _vm.SetReturnWord(f, s.Min.X <= r.Min.X && r.Max.X <= s.Max.X &&
                             s.Min.Y <= r.Min.Y && r.Max.Y <= s.Max.Y ? 1 : 0);
    }

    private void RectClip(DisFrame f)
    {
        DRect r = Rect(_vm, f, 0), s = Rect(_vm, f, 4);
        var (buffer, offset) = _vm.ReturnStorage(f);
        int w = _vm.Layout.WordBytes;
        if (!(r.Min.X < s.Max.X && s.Min.X < r.Max.X &&
              r.Min.Y < s.Max.Y && s.Min.Y < r.Max.Y))
        {
            WriteRect(buffer, offset, r);
            _vm.Layout.WriteWord(buffer, offset + 4 * w, 0);
            return;
        }

        DRect hit = DRect.Rect(
            Math.Max(r.Min.X, s.Min.X), Math.Max(r.Min.Y, s.Min.Y),
            Math.Min(r.Max.X, s.Max.X), Math.Min(r.Max.Y, s.Max.Y));
        WriteRect(buffer, offset, hit);
        _vm.Layout.WriteWord(buffer, offset + 4 * w, 1);
    }

    private void WriteRect(byte[] buffer, int offset, DRect r)
    {
        int w = _vm.Layout.WordBytes;
        _vm.Layout.WriteWord(buffer, offset, r.Min.X);
        _vm.Layout.WriteWord(buffer, offset + w, r.Min.Y);
        _vm.Layout.WriteWord(buffer, offset + 2 * w, r.Max.X);
        _vm.Layout.WriteWord(buffer, offset + 3 * w, r.Max.Y);
    }

    private void RectContains(DisFrame f)
    {
        DRect r = Rect(_vm, f, 0);
        DPoint p = Pt(_vm, f, 4);
        _vm.SetReturnWord(f, p.X >= r.Min.X && p.X < r.Max.X &&
                             p.Y >= r.Min.Y && p.Y < r.Max.Y ? 1 : 0);
    }

    private void RectCombine(DisFrame f)
    {
        DRect r = Rect(_vm, f, 0), s = Rect(_vm, f, 4);
        SetReturnRect(f, DRect.Rect(Math.Min(r.Min.X, s.Min.X), Math.Min(r.Min.Y, s.Min.Y),
                                    Math.Max(r.Max.X, s.Max.X), Math.Max(r.Max.Y, s.Max.Y)));
    }

    private void RectPoint(DisFrame f, int op)
    {
        DRect r = Rect(_vm, f, 0);
        DPoint p = Pt(_vm, f, 4);
        int dx = op == 0 ? p.X : -p.X;
        int dy = op == 0 ? p.Y : -p.Y;
        SetReturnRect(f, DRect.Rect(r.Min.X + dx, r.Min.Y + dy, r.Max.X + dx, r.Max.Y + dy));
    }

    private void RectInset(DisFrame f)
    {
        DRect r = Rect(_vm, f, 0);
        int n = _vm.ReadArgWord(f, 4);
        SetReturnRect(f, DRect.Rect(r.Min.X + n, r.Min.Y + n, r.Max.X - n, r.Max.Y - n));
    }

    private void ScreenAllocate(DisFrame f)
    {
        DisImage? image = Img(f, 0);
        DisImage? fill = Img(f, 1);
        DisDisplay display = image?.Display ?? Display
            ?? throw new DisRuntimeException("Screen.allocate: no display");
        var screen = new DisScreen(display, image ?? display.Image) { Fill = fill ?? display.White };
        image?.Screen = screen;
        int w = _vm.Layout.WordBytes;
        var h = _vm.Heap.NewOpaque(screen, 4 * w);
        _vm.Layout.WriteWord(h.Data, 0, 0);
        _vm.Layout.WriteHandle(h.Data, w, _vm.Heap.NewOpaque(screen.Image).Handle);
        _vm.Layout.WriteHandle(h.Data, 2 * w, _vm.Heap.NewOpaque(screen.Fill).Handle);
        _vm.SetReturnHandle(f, h.Handle);
    }

    private void ScreenNewWindow(DisFrame f)
    {
        if (_vm.ReadArgRef(f, 0) is not DisOpaque { Value: DisScreen screen })
            throw new DisRuntimeException("Screen.newwindow: expected Screen");
        DRect r = Rect(_vm, f, 1);
        int backing = _vm.ReadArgWord(f, 5);
        int color = _vm.ReadArgWord(f, 6);
        DisImage image = screen.NewWindow(r, backing, color);
        _vm.SetReturnHandle(f, _vm.Heap.NewOpaque(image).Handle);
    }

    private void DisplayAllocate(DisFrame f)
    {
        Display = _vm.Heap.NewDisplay(Width, Height);
        _host?.Open(Display, "DisVM Draw");
        // Display fields image/white/black/opaque/transparent, in draw.m order.
        int w = _vm.Layout.WordBytes;
        var h = _vm.Heap.NewOpaque(Display, 5 * w);
        var handles = new[]
        {
            _vm.Heap.NewOpaque(Display.Image).Handle,
            _vm.Heap.NewOpaque(Display.White).Handle,
            _vm.Heap.NewOpaque(Display.Black).Handle,
            _vm.Heap.NewOpaque(Display.Opaque).Handle,
            _vm.Heap.NewOpaque(Display.Transparent).Handle,
        };
        for (int i = 0; i < handles.Length; i++)
            _vm.Layout.WriteHandle(h.Data, i * w, handles[i]);
        _vm.SetReturnHandle(f, h.Handle);
    }

    private void DisplayColor(DisFrame f)
    {
        var d = Disp(f, 0);
        int color = _vm.ReadArgWord(f, 1);
        var img = d.Color(color);
        _vm.SetReturnHandle(f, _vm.Heap.NewOpaque(img).Handle);
    }

    private void DisplayNewImage(DisFrame f)
    {
        var d = Disp(f, 0);
        var r = Rect(_vm, f, 1);
        int chans = _vm.ReadArgWord(f, 5);
        int repl = _vm.ReadArgWord(f, 6);
        int color = _vm.ReadArgWord(f, 7);
        var img = d.NewImage(r, new DrawChans(chans), repl, color);
        Trace.Add($"newimage {r} chans={chans:x} repl={repl} color={color:x} -> {img.GetRgba(0,0):x8}");
        _vm.SetReturnHandle(f, _vm.Heap.NewOpaque(img).Handle);
    }

    private void ImageDraw(DisFrame f)
    {
        var dst = Img(f, 0) ?? throw new DisRuntimeException("Draw: nil destination");
        var r = Rect(_vm, f, 1);
        var src = Img(f, 5) ?? dst.Display!.Black;
        var matte = Img(f, 6) ?? dst.Display!.White;
        var p = Pt(_vm, f, 7);
        Trace.Add($"draw dst={dst.R} clip={dst.ClipR} r={r} src={src.R} repl={src.Repl} matte={matte.R} p={p}");
        DrawRenderer.Draw(dst, r, src, matte, p);
        Trace.Add($"after draw 0,0={dst.GetRgba(0,0):x8} 63,47={dst.GetRgba(63,47):x8}");
    }

    private void ImageLine(DisFrame f, bool withOp)
    {
        var dst = Img(f, 0) ?? throw new DisRuntimeException("Draw: nil destination");
        var p0 = Pt(_vm, f, 1);
        var p1 = Pt(_vm, f, 3);
        int radius = _vm.ReadArgWord(f, 7);
        var src = Img(f, 8) ?? dst.Display!.Black;
        var sp = Pt(_vm, f, 9);
        uint color = src.GetRgba(sp.X, sp.Y);
        DrawRenderer.Line(dst, p0, p1, color, radius);
        _ = withOp;
    }

    private void ImageOrigin(DisFrame f)
    {
        var image = Img(f, 0);
        if (image is null)
        {
            _vm.SetReturnWord(f, -1);
            return;
        }

        var log = Pt(_vm, f, 1);
        var scr = Pt(_vm, f, 3);
        int dx = scr.X - log.X, dy = scr.Y - log.Y;
        image.R = DRect.Rect(image.R.Min.X + dx, image.R.Min.Y + dy,
                             image.R.Max.X + dx, image.R.Max.Y + dy);
        image.ClipR = DRect.Rect(image.ClipR.Min.X + dx, image.ClipR.Min.Y + dy,
                                 image.ClipR.Max.X + dx, image.ClipR.Max.Y + dy);
        _vm.SetReturnWord(f, 1);
    }

    private void FontWidth(DisFrame f)
    {
        var font = Font(f, 0);
        string s = _vm.ReadArgString(f, 1) ?? "";
        _vm.SetReturnWord(f, font is null || s.Length == 0 ? 0 : font.Width(s));
    }

    private void ImagePixels(DisFrame f, bool write)
    {
        var image = Img(f, 0) ?? throw new DisRuntimeException("Draw: nil image");
        var r = Rect(_vm, f, 1);
        if (_vm.ReadArgRef(f, 5) is not DisArray data)
        {
            _vm.SetReturnWord(f, -1);
            return;
        }

        byte[] bytes = data.Data.AsSpan(data.Offset, data.Length).ToArray();
        int n = write ? DrawRenderer.WritePixels(image, r, bytes)
                      : DrawRenderer.ReadPixels(image, r, bytes);
        Array.Copy(bytes, 0, data.Data, data.Offset, Math.Min(bytes.Length, data.Length));
        _vm.SetReturnWord(f, n);
    }

    private void DisplayRgb(DisFrame f)
    {
        var d = Disp(f, 0);
        var img = d.Rgb(_vm.ReadArgWord(f, 1), _vm.ReadArgWord(f, 2), _vm.ReadArgWord(f, 3));
        _vm.SetReturnHandle(f, _vm.Heap.NewOpaque(img).Handle);
    }

    private void DisplayNamedImage(DisFrame f)
    {
        var d = Disp(f, 0);
        string name = _vm.ReadArgString(f, 1) ?? "";
        DisImage? img = d.NamedImage(name);
        _vm.SetReturnHandle(f, img is null ? -1 : _vm.Heap.NewOpaque(img).Handle);
    }

    private void ImageFillEllipse(DisFrame f)
    {
        var dst = Img(f, 0) ?? throw new DisRuntimeException("Draw: nil destination");
        var c = Pt(_vm, f, 1);
        int a = _vm.ReadArgWord(f, 3), b = _vm.ReadArgWord(f, 4);
        var src = Img(f, 5) ?? dst.Display!.Black;
        var sp = Pt(_vm, f, 6);
        uint color = src.GetRgba(sp.X, sp.Y);
        Trace.Add($"fillellipse c={c} a={a} b={b} src={src.R} sp={sp} color={color:x8}");
        DrawRenderer.FillEllipse(dst, c, a, b, color);
        Trace.Add($"after ellipse centre={dst.GetRgba(c.X, c.Y):x8} br={dst.GetRgba(63,47):x8}");
    }

    private void ImageText(DisFrame f)
    {
        var dst = Img(f, 0) ?? throw new DisRuntimeException("Draw: nil destination");
        var p = Pt(_vm, f, 1);
        var src = Img(f, 3) ?? dst.Display!.White;
        var sp = Pt(_vm, f, 4);
        var font = Font(f, 6) ?? throw new DisRuntimeException("Draw: nil font");
        string s = _vm.ReadArgString(f, 7) ?? "";
        Trace.Add($"text dst={dst.R} p={p} src={src.R} sp={sp} font={font.Name} s={s}");
        var end = DrawRenderer.Text(dst, p, src, sp, font, s);
        Trace.Add($"after text 0,0={dst.GetRgba(0,0):x8} br={dst.GetRgba(63,47):x8} end={end}");
        _vm.SetReturnPoint(f, end.X, end.Y);
    }

    private void ImageFlush(DisFrame f)
    {
        var img = Img(f, 0) ?? throw new DisRuntimeException("Draw: nil image");
        Trace.Add($"flush {img.R} centre={img.GetRgba(img.R.Min.X + img.Width / 2, img.R.Min.Y + img.Height / 2):x8} p00={img.GetRgba(0,0):x8}");
        LastPresented = img;
        if (img.Display is not null) _host?.Present(img.Display);
        PresentCount++;
    }

    private void FontOpen(DisFrame f)
    {
        var d = Disp(f, 0);
        string name = _vm.ReadArgString(f, 1) ?? DefaultFontPath;
        string path = name == "*default*" ? FontPath : name;
        var font = FontText is not null && FontBytes is not null
            ? FontLoader.Open(d, path, FontText, FontBytes)
            : FontLoader.Open(d, path);
        _vm.SetReturnHandle(f, _vm.Heap.NewOpaque(font).Handle);
    }
}
