using DisVM;

namespace DisVM.Draw;

/// <summary>
/// Draw.Image. Pixels are kept as canonical 0xAARRGGBB words; the declared
/// Draw channel descriptor controls depth and read/write conversion. Draw
/// colors are 0xRRGGBBAA as in module/draw.m.
/// </summary>
public sealed class DisImage : DisHeapObject
{
    internal DisImage(DisDisplay? display, DRect r, DrawChans chans, int repl, uint[] pixels)
    {
        Display = display;
        R = r;
        ClipR = r;
        Chans = chans;
        Depth = chans.Depth;
        Repl = repl;
        Pixels = pixels;
    }

    public DRect R { get; internal set; }
    public DRect ClipR { get; set; }
    public DrawChans Chans { get; }
    public int Depth { get; }
    public int Repl { get; }
    public DisDisplay? Display { get; }
    public DisScreen? Screen { get; internal set; }
    public string Name { get; set; } = "";
    internal uint[] Pixels { get; }

    public int Width => R.Dx;
    public int Height => R.Dy;

    public uint GetRgba(int x, int y)
    {
        int ix = x - R.Min.X, iy = y - R.Min.Y;
        if (ix < 0 || iy < 0 || ix >= Width || iy >= Height) return 0;
        return Pixels[iy * Width + ix];
    }

    public void SetRgba(int x, int y, uint argb)
    {
        int ix = x - R.Min.X, iy = y - R.Min.Y;
        if (ix < 0 || iy < 0 || ix >= Width || iy >= Height) return;
        Pixels[iy * Width + ix] = argb;
    }

    public uint[] ToRgbaArray() => (uint[])Pixels.Clone();

    public uint GetPixel(DPoint p) => GetRgba(p.X, p.Y);
    public void SetPixel(DPoint p, uint argb) => SetRgba(p.X, p.Y, argb);

    public static uint ColorToRgba(int rrggbbaa)
    {
        uint c = (uint)rrggbbaa;
        // Stryker disable once Bitwise : c is uint, so >> is already a logical shift
        uint r = (c >> 24) & 0xff, g = (c >> 16) & 0xff, b = (c >> 8) & 0xff, a = c & 0xff;
        return (a << 24) | (r << 16) | (g << 8) | b;
    }

    public static int RgbaToColor(uint argb)
    {
        // Stryker disable once Bitwise : argb is uint, so >> is already a logical shift
        uint a = (argb >> 24) & 0xff, r = (argb >> 16) & 0xff, g = (argb >> 8) & 0xff, b = argb & 0xff;
        return (int)((r << 24) | (g << 16) | (b << 8) | a);
    }

    /// <summary>Convert a canonical pixel to this image's declared channel format.</summary>
    public uint Pack(uint argb) => Chans.Descriptor switch
    {
        _ when Chans == DrawChans.RGB24 => 0xff000000u | (argb & 0x00ffffffu),
        _ when Chans == DrawChans.RGBA32 => argb,
        _ when Chans == DrawChans.ARGB32 => argb,
        _ when Chans == DrawChans.XRGB32 => 0xff000000u | (argb & 0x00ffffffu),
        _ => argb,
    };
}

/// <summary>Draw.Display, headless memory implementation. Owns the screen image.</summary>
public sealed class DisDisplay : DisHeapObject
{
    internal DisDisplay(DisHeap heap, DRect r)
    {
        Heap = heap;
        Rect = r;
        Image = heap.NewImage(this, r, DrawChans.RGBA32, 0, unchecked((int)0x000000ff));
        White = heap.NewImage(this, DRect.Rect(0, 0, 1, 1), DrawChans.RGBA32, 1, unchecked((int)0xffffffff));
        Black = heap.NewImage(this, DRect.Rect(0, 0, 1, 1), DrawChans.RGBA32, 1, unchecked((int)0x000000ff));
        Opaque = heap.NewImage(this, DRect.Rect(0, 0, 1, 1), DrawChans.RGBA32, 1, unchecked((int)0xffffffff));
        Transparent = heap.NewImage(this, DRect.Rect(0, 0, 1, 1), DrawChans.RGBA32, 1, 0);
    }

    public DisHeap Heap { get; }
    public DRect Rect { get; }
    public DisImage Image { get; }
    public DisImage White { get; }
    public DisImage Black { get; }
    public DisImage Opaque { get; }
    public DisImage Transparent { get; }

    public DisImage NewImage(DRect r, DrawChans chans, int repl, int color)
        => Heap.NewImage(this, r, chans, repl, color);

    public DisImage Color(int color)
        => Heap.NewImage(this, DRect.Rect(0, 0, 1, 1), DrawChans.RGBA32, 1, color);

    public DisImage Rgb(int r, int g, int b)
        => Color(unchecked((int)((uint)(r & 0xff) << 24 | (uint)(g & 0xff) << 16 | (uint)(b & 0xff) << 8 | 0xff)));

    public DisImage? NamedImage(string name) => name == "screen" ? Image : null;
}

/// <summary>Draw.Screen; headless Screen wraps the display image.</summary>
public sealed class DisScreen : DisHeapObject
{
    internal DisScreen(DisDisplay display, DisImage image)
    {
        Display = display;
        Image = image;
        Fill = display.White;
    }

    public int Id { get; internal set; }
    public DisImage Image { get; }
    public DisImage Fill { get; internal set; }
    public DisDisplay Display { get; }

    public DisImage NewWindow(DRect r, int backing, int color) => Display.NewImage(r, DrawChans.RGBA32, 0, color);
}

/// <summary>Draw.Font and its subfonts/glyph metrics.</summary>
public sealed class DisFont : DisHeapObject
{
    internal DisFont(string name, int height, int ascent, DisDisplay? display)
    {
        Name = name;
        Height = height;
        Ascent = ascent;
        Display = display;
    }

    public string Name { get; }
    public int Height { get; }
    public int Ascent { get; }
    public DisDisplay? Display { get; }
    internal List<DisSubfont> Subfonts { get; } = new();

    public DisSubfont? FindSubfont(int rune)
        => Subfonts.FirstOrDefault(s => rune >= s.Min && rune <= s.Max);

    public int Width(string s)
    {
        int w = 0;
        foreach (var rune in s.EnumerateRunes())
            w += FindSubfont(rune.Value)?.Advance(rune.Value) ?? 0;
        return w;
    }

    public DRect BBox(string s)
    {
        int w = Width(s);
        return DRect.Rect(0, 0, w, Height);
    }
}

public sealed class DisSubfont
{
    internal DisSubfont(int min, int max, int height, int ascent, DisImage bits,
        FontChar[] chars, string name)
    {
        Min = min;
        Max = max;
        Height = height;
        Ascent = ascent;
        Bits = bits;
        Chars = chars;
        Name = name;
    }

    public int Min { get; }
    public int Max { get; }
    public int Height { get; }
    public int Ascent { get; }
    public DisImage Bits { get; }
    public FontChar[] Chars { get; }
    public string Name { get; }

    public int Advance(int rune)
    {
        int i = rune - Min;
        return i >= 0 && i < Chars.Length ? Chars[i].Width : 0;
    }
}

/// <summary>Fontchar from include/draw.h: x/top/bottom/left/width.</summary>
public readonly record struct FontChar(int X, byte Top, byte Bottom, sbyte Left, byte Width);
