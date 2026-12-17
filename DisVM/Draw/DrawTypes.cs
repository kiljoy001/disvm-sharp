namespace DisVM.Draw;

/// <summary>Draw.Point from module/draw.m.</summary>
public readonly record struct DPoint(int X, int Y)
{
    public static readonly DPoint Zero = new(0, 0);
    public DPoint Add(DPoint q) => new(X + q.X, Y + q.Y);
    public DPoint Sub(DPoint q) => new(X - q.X, Y - q.Y);
    public DPoint Mul(int i) => new(X * i, Y * i);
    public DPoint Div(int i) => new(X / i, Y / i);
    public bool Eq(DPoint q) => X == q.X && Y == q.Y;
    public bool In(DRect r) => X >= r.Min.X && X < r.Max.X && Y >= r.Min.Y && Y < r.Max.Y;
}

/// <summary>Draw.Rect from module/draw.m; min is inclusive, max exclusive.</summary>
public readonly record struct DRect(DPoint Min, DPoint Max)
{
    public static DRect Rect(int x0, int y0, int x1, int y1) => new(new DPoint(x0, y0), new DPoint(x1, y1));
    public int Dx => Max.X - Min.X;
    public int Dy => Max.Y - Min.Y;
    public DPoint Size => new(Dx, Dy);
    public DRect Canon() => new(new DPoint(Math.Min(Min.X, Max.X), Math.Min(Min.Y, Max.Y)),
                                 new DPoint(Math.Max(Min.X, Max.X), Math.Max(Min.Y, Max.Y)));
    public bool Eq(DRect s) => Min == s.Min && Max == s.Max;
    public bool Contains(DPoint p) => p.In(this);
    public bool Inside(DRect s) => Min.X >= s.Min.X && Min.Y >= s.Min.Y && Max.X <= s.Max.X && Max.Y <= s.Max.Y;
    public DRect Intersect(DRect s)
    {
        var r = new DRect(new DPoint(Math.Max(Min.X, s.Min.X), Math.Max(Min.Y, s.Min.Y)),
                          new DPoint(Math.Min(Max.X, s.Max.X), Math.Min(Max.Y, s.Max.Y)));
        if (r.Min.X > r.Max.X || r.Min.Y > r.Max.Y) return DRect.Rect(0, 0, 0, 0);
        return r;
    }
    public bool Overlaps(DRect s) => Intersect(s).Dx > 0 && Intersect(s).Dy > 0;
    public DRect Combine(DRect s) => new(new DPoint(Math.Min(Min.X, s.Min.X), Math.Min(Min.Y, s.Min.Y)),
                                          new DPoint(Math.Max(Max.X, s.Max.X), Math.Max(Max.Y, s.Max.Y)));
    public DRect AddPt(DPoint p) => new(Min.Add(p), Max.Add(p));
    public DRect SubPt(DPoint p) => new(Min.Sub(p), Max.Sub(p));
    public DRect Inset(int n) => new(new DPoint(Min.X + n, Min.Y + n), new DPoint(Max.X - n, Max.Y - n));
    public (DRect Rect, bool Clipped) Clip(DRect s)
    {
        var r = Intersect(s);
        return (r, !r.Eq(this));
    }
}

/// <summary>Compositing operators from module/draw.m.</summary>
public static class DrawOp
{
    public const int SinD = 1 << 3;
    public const int DinS = 1 << 2;
    public const int SoutD = 1 << 1;
    public const int DoutS = 1 << 0;

    public const int S = SinD | SoutD;
    public const int SoverD = SinD | SoutD | DoutS;
    public const int SatopD = SinD | DoutS;
    public const int SxorD = SoutD | DoutS;
    public const int D = DinS | DoutS;
    public const int DoverS = DinS | DoutS | SoutD;
    public const int DatopS = DinS | SoutD;
    public const int DxorS = DoutS | SoutD;
    public const int Clear = 0;
}

/// <summary>
/// Draw.Chans descriptor from module/draw.m. The packed int follows the
/// module's iota constants: 4 bits per channel kind, 4 bits per channel depth.
/// </summary>
public readonly record struct DrawChans(int Descriptor)
{
    public const int CRed = 0, CGreen = 1, CBlue = 2, CGrey = 3, CAlpha = 4, CMap = 5, CIgnore = 6;

    public static readonly DrawChans Grey1 = new((CGrey << 4) | 1);
    public static readonly DrawChans Grey2 = new((CGrey << 4) | 2);
    public static readonly DrawChans Grey4 = new((CGrey << 4) | 4);
    public static readonly DrawChans Grey8 = new((CGrey << 4) | 8);
    public static readonly DrawChans CMap8 = new((CMap << 4) | 8);
    public static readonly DrawChans RGB15 = new(((CIgnore << 4 | 1) << 24) | ((CRed << 4 | 5) << 16) | ((CGreen << 4 | 5) << 8) | (CBlue << 4 | 5));
    public static readonly DrawChans RGB16 = new(((CRed << 4 | 5) << 16) | ((CGreen << 4 | 6) << 8) | (CBlue << 4 | 5));
    public static readonly DrawChans RGB24 = new(((CRed << 4 | 8) << 16) | ((CGreen << 4 | 8) << 8) | (CBlue << 4 | 8));
    public static readonly DrawChans RGBA32 = new(((CRed << 4 | 8) << 24) | ((CGreen << 4 | 8) << 16) | ((CBlue << 4 | 8) << 8) | (CAlpha << 4 | 8));
    public static readonly DrawChans ARGB32 = new(((CAlpha << 4 | 8) << 24) | ((CRed << 4 | 8) << 16) | ((CGreen << 4 | 8) << 8) | (CBlue << 4 | 8));
    public static readonly DrawChans XRGB32 = new(((CIgnore << 4 | 8) << 24) | ((CRed << 4 | 8) << 16) | ((CGreen << 4 | 8) << 8) | (CBlue << 4 | 8));

    /// <summary>Total bits per pixel (sum of channel depths), not max.</summary>
    // Stryker disable once Bitwise : masking with 0xff makes arithmetic and logical shifts identical
    public int Depth => ChannelDepth(Descriptor & 0xff)
        + ChannelDepth((Descriptor >> 8) & 0xff)
        + ChannelDepth((Descriptor >> 16) & 0xff)
        + ChannelDepth((Descriptor >> 24) & 0xff);

    // Stryker disable once Bitwise : masking with 0xff makes arithmetic and logical shifts identical
    public bool HasAlpha => ChannelKind(Descriptor & 0xff) == CAlpha
        || ChannelKind((Descriptor >> 8) & 0xff) == CAlpha
        || ChannelKind((Descriptor >> 16) & 0xff) == CAlpha
        || ChannelKind((Descriptor >> 24) & 0xff) == CAlpha;

    /// <summary>Bytes per scan line, libdraw/bytesperline.c unitsperline().</summary>
    public static int BytesPerLine(DRect r, int depth)
    {
        long l;
        // Stryker disable once Equality : at Min.X == 0 both branches compute the same byte count
        if (r.Min.X >= 0)
            l = (r.Max.X * (long)depth + 7) / 8 - (r.Min.X * (long)depth) / 8;
        else
            l = (-r.Min.X * (long)depth + 7) / 8 + (r.Max.X * (long)depth + 7) / 8;
        return (int)l;
    }

    public static DrawChans FromString(string s) => s switch
    {
        "k1" or "g1" => Grey1,
        "k2" or "g2" => Grey2,
        "k4" or "g4" => Grey4,
        "k8" or "g8" => Grey8,
        "m8" => CMap8,
        "rgb" => RGB24,
        "rgba" => RGBA32,
        "argb" => ARGB32,
        "xrgb" => XRGB32,
        _ => throw new NotSupportedException($"unsupported Draw chans '{s}'"),
    };

    public override string ToString() => Descriptor switch
    {
        _ when this == Grey1 => "k1",
        _ when this == Grey2 => "k2",
        _ when this == Grey4 => "k4",
        _ when this == Grey8 => "k8",
        _ when this == CMap8 => "m8",
        _ when this == RGB24 => "rgb",
        _ when this == RGBA32 => "rgba",
        _ when this == ARGB32 => "argb",
        _ when this == XRGB32 => "xrgb",
        _ => $"0x{Descriptor:x8}",
    };

    // Stryker disable once Bitwise : masking with 0xf makes arithmetic and logical shifts identical
    private static int ChannelKind(int b) => (b >> 4) & 0xf;
    private static int ChannelDepth(int b) => b & 0xf;
}
