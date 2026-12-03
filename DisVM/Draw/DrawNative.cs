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
            .Export("Display.allocate", unchecked((int)0x74694470), (v, f) => d.DisplayAllocate(f))
            .Export("Display.color", unchecked((int)0xac54c4aa), (v, f) => d.DisplayColor(f))
            .Export("Display.newimage", unchecked((int)0xb8479988), (v, f) => d.DisplayNewImage(f))
            .Export("Image.draw", unchecked((int)0xe2951762), (v, f) => d.ImageDraw(f))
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
