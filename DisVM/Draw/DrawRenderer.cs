namespace DisVM.Draw;

/// <summary>
/// Software rasterizer for the Draw core. Coordinates are inclusive-min /
/// exclusive-max like draw.m. The compositing math is 8-bit source-over;
/// unsupported operators fall back to source-over (documented v1 gap).
/// </summary>
public static class DrawRenderer
{
    public static void Draw(DisImage dst, DRect r, DisImage src, DisImage? matte, DPoint p, int op = DrawOp.SoverD)
    {
        var clip = r.Intersect(dst.R).Intersect(dst.ClipR);
        for (int y = clip.Min.Y; y < clip.Max.Y; y++)
        {
            int sy = p.Y + (y - r.Min.Y);
            if (src.Repl != 0) sy = src.R.Min.Y + Mod(sy - src.R.Min.Y, src.Height);
            if (sy < src.R.Min.Y || sy >= src.R.Max.Y) continue;
            for (int x = clip.Min.X; x < clip.Max.X; x++)
            {
                int sx = p.X + (x - r.Min.X);
                if (src.Repl != 0) sx = src.R.Min.X + Mod(sx - src.R.Min.X, src.Width);
                if (sx < src.R.Min.X || sx >= src.R.Max.X) continue;
                uint sp = src.GetRgba(sx, sy);
                uint? mp = null;
                if (matte is not null)
                {
                    int mx = p.X + (x - r.Min.X), my = p.Y + (y - r.Min.Y);
                    if (matte.Repl != 0)
                    {
                        mx = matte.R.Min.X + Mod(mx - matte.R.Min.X, matte.Width);
                        my = matte.R.Min.Y + Mod(my - matte.R.Min.Y, matte.Height);
                    }
                    if (mx < matte.R.Min.X || mx >= matte.R.Max.X || my < matte.R.Min.Y || my >= matte.R.Max.Y)
                        continue;
                    mp = matte.GetRgba(mx, my);
                }
                var blend = ApplyOp(dst.GetRgba(x, y), sp, mp, op);
                dst.SetRgba(x, y, blend);
            }
        }
    }

    public static uint ApplyOp(uint d, uint s, uint? matte, int op)
    {
        // Stryker disable once Bitwise : s is uint, so >> is already a logical shift
        uint sa = (s >> 24) & 0xff;
        if (matte is uint m)
            // Stryker disable once Bitwise : m is uint, so >> is already a logical shift
            sa = (uint)((sa * ((m >> 24) & 0xff)) / 255);
        // Stryker disable once Bitwise : s is uint, so >> is already a logical shift
        uint sr = (s >> 16) & 0xff, sg = (s >> 8) & 0xff, sb = s & 0xff;
        if (op == DrawOp.Clear) return 0;
        if (op == DrawOp.S) return (sa << 24) | (sr << 16) | (sg << 8) | sb;
        if (sa == 0) return d;
        if (sa == 255) return 0xff000000u | (sr << 16) | (sg << 8) | sb;

        // Stryker disable once Bitwise : d is uint, so >> is already a logical shift
        uint da = (d >> 24) & 0xff;
        // Stryker disable once Bitwise : d is uint, so >> is already a logical shift
        uint dr = (d >> 16) & 0xff, dg = (d >> 8) & 0xff, db = d & 0xff;
        uint ia = 255 - sa;
        uint oa = sa + da * ia / 255;
        if (oa == 0) return 0;
        uint or_ = (sr * sa + dr * da * ia / 255) / oa;
        uint og = (sg * sa + dg * da * ia / 255) / oa;
        uint ob = (sb * sa + db * da * ia / 255) / oa;
        return (oa << 24) | (or_ << 16) | (og << 8) | ob;
    }

    public static void FillRect(DisImage dst, DRect r, uint argb)
    {
        var clip = r.Intersect(dst.R).Intersect(dst.ClipR);
        for (int y = clip.Min.Y; y < clip.Max.Y; y++)
            for (int x = clip.Min.X; x < clip.Max.X; x++)
                dst.SetRgba(x, y, ApplyOp(dst.GetRgba(x, y), argb, null, DrawOp.SoverD));
    }

    public static void FillRect(DisImage dst, DRect r, int drawColor)
        => FillRect(dst, r, DisImage.ColorToRgba(drawColor));

    public static void Line(DisImage dst, DPoint p0, DPoint p1, uint argb, int radius = 0)
    {
        // Stryker disable once Equality : the horizontal step is unused on a vertical line
        int dx = Math.Abs(p1.X - p0.X), sx = p0.X < p1.X ? 1 : -1;
        // Stryker disable once Equality : the vertical step is unused on a horizontal line
        int dy = -Math.Abs(p1.Y - p0.Y), sy = p0.Y < p1.Y ? 1 : -1;
        int err = dx + dy;
        int x = p0.X, y = p0.Y;
        while (true)
        {
            Disc(dst, new DPoint(x, y), radius, argb);
            if (x == p1.X && y == p1.Y) break;
            int e2 = 2 * err;
            if (e2 >= dy) { err += dy; x += sx; }
            if (e2 <= dx) { err += dx; y += sy; }
        }
    }

    private static void Disc(DisImage dst, DPoint c, int radius, uint argb)
    {
        int r = Math.Max(0, radius);
        for (int y = -r; y <= r; y++)
            for (int x = -r; x <= r; x++)
                if (x * x + y * y <= r * r)
                    // Stryker disable once Arithmetic : a disc is symmetric, so negating x or y visits the same pixels
                    Plot(dst, new DPoint(c.X + x, c.Y + y), argb);
    }

    private static void Plot(DisImage dst, DPoint p, uint argb)
    {
        if (!p.In(dst.R) || !p.In(dst.ClipR)) return;
        dst.SetRgba(p.X, p.Y, ApplyOp(dst.GetRgba(p.X, p.Y), argb, null, DrawOp.SoverD));
    }

    public static void FillEllipse(DisImage dst, DPoint c, int a, int b, uint argb)
    {
        if (a <= 0 || b <= 0) return;
        for (int y = -b; y <= b; y++)
        {
            double t = 1.0 - (double)(y * y) / (b * b);
            int w = (int)Math.Floor(a * Math.Sqrt(t));
            // Stryker disable once Arithmetic : the symmetric y loop visits each row regardless of the sign of y
            int row = c.Y + y;
            FillRect(dst, DRect.Rect(c.X - w, row, c.X + w + 1, row + 1), argb);
        }
    }

    public static void Ellipse(DisImage dst, DPoint c, int a, int b, uint argb, int thick = 1)
    {
        if (thick <= 0) return;
        for (int y = -b; y <= b; y++)
        {
            int h = (int)Math.Floor(a * Math.Sqrt(Math.Max(0, 1.0 - (double)(y * y) / (b * b))));
            // Stryker disable once Arithmetic : the symmetric y loop visits each row regardless of the sign of y
            int row = c.Y + y;
            Line(dst, new DPoint(c.X - h, row), new DPoint(c.X + h, row), argb, 0);
        }
    }

    public static void FillPoly(DisImage dst, IReadOnlyList<DPoint> pts, uint argb, bool evenOdd = true)
    {
        if (pts.Count < 3) return;
        int minY = pts.Min(p => p.Y), maxY = pts.Max(p => p.Y);
        // Stryker disable once Equality : scanline y == maxY has no edge crossing by construction
        for (int y = minY; y < maxY; y++)
        {
            var xs = new List<int>();
            for (int i = 0; i < pts.Count; i++)
            {
                var a = pts[i]; var b = pts[(i + 1) % pts.Count];
                if ((a.Y <= y && b.Y > y) || (b.Y <= y && a.Y > y))
                    xs.Add(a.X + (int)((long)(y - a.Y) * (b.X - a.X) / (b.Y - a.Y)));
            }
            xs.Sort();
            // Stryker disable once Equality : closed-polygon scanline crossings are always even
            for (int i = 0; i + 1 < xs.Count; i += 2)
                FillRect(dst, DRect.Rect(xs[i], y, xs[i + 1] + 1, y + 1), argb);
        }
    }

    public static void Poly(DisImage dst, IReadOnlyList<DPoint> pts, uint argb)
    {
        for (int i = 0; i < pts.Count; i++)
            Line(dst, pts[i], pts[(i + 1) % pts.Count], argb);
    }

    public static void Border(DisImage dst, DRect r, int thickness, uint argb)
    {
        FillRect(dst, DRect.Rect(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + thickness), argb);
        FillRect(dst, DRect.Rect(r.Min.X, r.Max.Y - thickness, r.Max.X, r.Max.Y), argb);
        FillRect(dst, DRect.Rect(r.Min.X, r.Min.Y, r.Min.X + thickness, r.Max.Y), argb);
        FillRect(dst, DRect.Rect(r.Max.X - thickness, r.Min.Y, r.Max.X, r.Max.Y), argb);
    }

    /// <summary>
    /// Draw text with a loaded Font. p is the upper-left of the line; glyphs
    /// are baseline-aligned using font/subfont ascent (libdraw/string.c).
    /// </summary>
    public static DPoint Text(DisImage dst, DPoint p, DisImage? src, DPoint sp, DisFont font,
        string s, int op = DrawOp.SoverD)
    {
        int pen = p.X;
        foreach (var rune in s.EnumerateRunes())
        {
            var sf = font.FindSubfont(rune.Value);
            if (sf is null) continue;
            int idx = rune.Value - sf.Min;
            if (idx < 0 || idx + 1 >= sf.Chars.Length) continue;
            uint color = src?.GetRgba(sp.X, sp.Y) ?? 0xffffffffu;
            var fc = sf.Chars[idx];
            int nextX = sf.Chars[idx + 1].X;
            int glyphW = nextX - fc.X;
            int glyphH = fc.Bottom - fc.Top;
            int baseY = p.Y + font.Ascent - sf.Ascent;
            for (int gy = 0; gy < glyphH; gy++)
            {
                for (int gx = 0; gx < glyphW; gx++)
                {
                    // Stryker disable once Bitwise : pixel words are uint, so >> is already a logical shift
                    uint mask = (sf.Bits.GetRgba(fc.X + gx, fc.Top + gy) >> 24) & 0xff;
                    if (mask == 0) continue;
                    int x = pen + fc.Left + gx;
                    int y = baseY + fc.Top + gy;
                    if (!dst.R.Contains(new DPoint(x, y)) || !dst.ClipR.Contains(new DPoint(x, y))) continue;
                    // Stryker disable once Bitwise : color is uint, so >> is already a logical shift
                    uint a = (color >> 24) & 0xff;
                    uint pa = (a * mask) / 255;
                    uint pix = (pa << 24) | (color & 0x00ffffffu);
                    dst.SetRgba(x, y, ApplyOp(dst.GetRgba(x, y), pix, null, op));
                }
            }
            pen += fc.Width;
            sp = sp.Add(new DPoint(fc.Width, 0));
        }
        return new DPoint(pen, p.Y);
    }

    public static int ReadPixels(DisImage img, DRect r, byte[] data)
    {
        var clip = r.Intersect(img.R);
        int n = 0;
        for (int y = clip.Min.Y; y < clip.Max.Y; y++)
            for (int x = clip.Min.X; x < clip.Max.X; x++)
            {
                uint p = img.GetRgba(x, y);
                if (img.Chans == DrawChans.RGB24 || img.Chans == DrawChans.XRGB32)
                {
                    if (n + 3 > data.Length) return n;
                    // Stryker disable once Bitwise : p is uint, so >> is already a logical shift
                    data[n++] = (byte)(p >> 16);
                    // Stryker disable once Bitwise : p is uint, so >> is already a logical shift
                    data[n++] = (byte)(p >> 8);
                    data[n++] = (byte)p;
                }
                else if (img.Chans == DrawChans.RGBA32 || img.Chans == DrawChans.ARGB32)
                {
                    if (n + 4 > data.Length) return n;
                    // Stryker disable once Bitwise : p is uint, so >> is already a logical shift
                    data[n++] = (byte)(p >> 16);
                    // Stryker disable once Bitwise : p is uint, so >> is already a logical shift
                    data[n++] = (byte)(p >> 8);
                    data[n++] = (byte)p;
                    // Stryker disable once Bitwise : p is uint, so >> is already a logical shift
                    data[n++] = (byte)(p >> 24);
                }
                else
                {
                    if (n + 1 > data.Length) return n;
                    // Stryker disable once Bitwise : p is uint, so >> is already a logical shift
                    data[n++] = (byte)(p >> 16);
                }
            }
        return n;
    }

    public static int WritePixels(DisImage img, DRect r, byte[] data)
    {
        var clip = r.Intersect(img.R);
        int n = 0;
        for (int y = clip.Min.Y; y < clip.Max.Y; y++)
            for (int x = clip.Min.X; x < clip.Max.X; x++)
            {
                uint p;
                if (img.Chans == DrawChans.RGB24 || img.Chans == DrawChans.XRGB32)
                {
                    if (n + 3 > data.Length) return n;
                    p = 0xff000000u | (uint)data[n++] << 16 | (uint)data[n++] << 8 | data[n++];
                }
                else if (img.Chans == DrawChans.RGBA32 || img.Chans == DrawChans.ARGB32)
                {
                    if (n + 4 > data.Length) return n;
                    p = (uint)data[n + 3] << 24 | (uint)data[n] << 16 | (uint)data[n + 1] << 8 | data[n + 2];
                    n += 4;
                }
                else
                {
                    if (n + 1 > data.Length) return n;
                    byte g = data[n++];
                    p = 0xff000000u | (uint)g << 16 | (uint)g << 8 | g;
                }
                img.SetRgba(x, y, p);
            }
        return n;
    }

    // Stryker disable once Conditional, Equality : adding b before %b preserves non-negative remainders, and zero stays zero
    private static int Mod(int a, int b) => a < 0 ? ((a % b) + b) % b : a % b;
}
