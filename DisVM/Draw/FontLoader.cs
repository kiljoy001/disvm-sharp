using System.Text;
using DisVM;

namespace DisVM.Draw;

/// <summary>
/// Reads Inferno font files. A .font file is text: height, ascent, then
/// (min rune, max rune, subfont file) records (libdraw/buildfont.c). A
/// subfont file is an image followed by a 3*12-byte n/height/ascent header and
/// 6*(n+1) Fontchar records (libmemdraw/openmemsubfont.c). Compressed image
/// streams are decoded with the same run-length scheme as
/// libmemdraw/cload.c.
/// </summary>
public static class FontLoader
{
    private const int NMatch = 3;
    private const int NMem = 1024;

    public static DisFont Open(DisDisplay display, string fontPath)
        => Open(display, fontPath, File.ReadAllText(fontPath), File.ReadAllBytes);

    public static DisFont Open(
        DisDisplay display,
        string fontPath,
        string fontText,
        Func<string, byte[]?> readBytes)
    {
        var text = fontText;
        var tokens = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length < 2) throw new InvalidDataException("bad font file");
        int height = ParseInt(tokens[0]);
        int ascent = ParseInt(tokens[1]);
        if (height <= 0 || ascent <= 0) throw new InvalidDataException("bad font height/ascent");
        var font = display.Heap.NewFont(fontPath, height, ascent, display);
        string dir = Path.GetDirectoryName(Path.GetFullPath(fontPath)) ?? ".";

        for (int i = 2; i + 2 < tokens.Length; i += 3)
        {
            int min = ParseInt(tokens[i]);
            int max = ParseInt(tokens[i + 1]);
            string subName = tokens[i + 2];
            string subPath = Path.Combine(dir, subName);
            var subData = readBytes(subPath);
            if (subData is null) continue;
            font.Subfonts.Add(ReadSubfont(display, subData, Path.GetFileName(subPath), min, max));
        }
        if (font.Subfonts.Count == 0) throw new InvalidDataException($"no readable subfont in {fontPath}");
        return font;
    }

    private static DisSubfont ReadSubfont(DisDisplay display, byte[] data, string name, int min, int max)
    {
        int pos = 0;
        var image = ReadImage(display, data, ref pos);
        if (pos + 36 > data.Length) throw new InvalidDataException("short subfont header");
        int n = ParseField(data, pos, 12);
        int height = ParseField(data, pos + 12, 12);
        int ascent = ParseField(data, pos + 24, 12);
        pos += 36;
        if (n < 0 || pos + 6 * (n + 1) > data.Length) throw new InvalidDataException("bad subfont count");
        var chars = new FontChar[n + 1];
        for (int i = 0; i <= n; i++)
        {
            int x = data[pos] | (data[pos + 1] << 8);
            chars[i] = new FontChar(x, data[pos + 2], data[pos + 3], (sbyte)data[pos + 4], data[pos + 5]);
            pos += 6;
        }
        return new DisSubfont(min, max, height, ascent, image, chars, name);
    }

    private static DisImage ReadImage(DisDisplay display, byte[] data, ref int pos)
    {
        if (data.AsSpan(pos).StartsWith("compressed\n"u8))
        {
            pos += 11;
            if (pos + 60 > data.Length) throw new InvalidDataException("short compressed image header");
            string chanField = Encoding.ASCII.GetString(data, pos, 11).Trim();
            int minx = ParseField(data, pos + 12, 12);
            int miny = ParseField(data, pos + 24, 12);
            int maxx = ParseField(data, pos + 36, 12);
            int maxy = ParseField(data, pos + 48, 12);
            pos += 60;
            var rect = DRect.Rect(minx, miny, maxx, maxy);
            int depth;
            DrawChans chans;
            if (chanField.Length == 1 && char.IsDigit(chanField[0]))
            {
                int ldepth = chanField[0] - '0';
                depth = ldepth switch { 0 => 1, 1 => 2, 2 => 4, 3 => 8, _ => throw new InvalidDataException("bad ldepth") };
                chans = ldepth switch { 0 => DrawChans.Grey1, 1 => DrawChans.Grey2, 2 => DrawChans.Grey4, _ => DrawChans.CMap8 };
            }
            else
            {
                chans = DrawChans.FromString(chanField);
                depth = chans.Depth;
            }

            int bpl = DrawChans.BytesPerLine(rect, depth);
            var raw = new byte[checked(bpl * rect.Dy)];
            int y0 = miny;
            while (y0 < maxy)
            {
                if (pos + 24 > data.Length) throw new InvalidDataException("short compressed block");
                int blockMax = ParseField(data, pos, 12);
                int nb = ParseField(data, pos + 12, 12);
                pos += 24;
                if (nb < 0 || pos + nb > data.Length) throw new InvalidDataException("bad compressed block");
                int rows = blockMax - y0;
                if (rows <= 0) throw new InvalidDataException("bad compressed block row");
                DecodeBlock(data.AsSpan(pos, nb), raw.AsSpan(((y0 - miny) * bpl), rows * bpl), rows, bpl);
                pos += nb;
                y0 = blockMax;
            }
            return MakeImage(display, rect, chans, raw, depth);
        }
        else
        {
            if (pos + 60 > data.Length) throw new InvalidDataException("short image header");
            string chanField = Encoding.ASCII.GetString(data, pos, 11).Trim();
            int minx = ParseField(data, pos + 12, 12);
            int miny = ParseField(data, pos + 24, 12);
            int maxx = ParseField(data, pos + 36, 12);
            int maxy = ParseField(data, pos + 48, 12);
            pos += 60;
            var rect = DRect.Rect(minx, miny, maxx, maxy);
            DrawChans chans = chanField.Length == 1 && char.IsDigit(chanField[0])
                ? (chanField[0] - '0') switch
                {
                    0 => DrawChans.Grey1, 1 => DrawChans.Grey2, 2 => DrawChans.Grey4, _ => DrawChans.CMap8,
                }
                : DrawChans.FromString(chanField);
            int depth = chans.Depth;
            int bpl = DrawChans.BytesPerLine(rect, depth);
            int n = checked(bpl * rect.Dy);
            if (pos + n > data.Length) throw new InvalidDataException("short image data");
            var raw = data.AsSpan(pos, n).ToArray();
            pos += n;
            return MakeImage(display, rect, chans, raw, depth);
        }
    }

    /// <summary>Port of libmemdraw/cload.c cloadmemimage().</summary>
    private static void DecodeBlock(ReadOnlySpan<byte> data, Span<byte> raw, int rows, int bpl)
    {
        var mem = new byte[NMem];
        int memp = 0;
        int u = 0, line = 0, total = rows * bpl;
        while (line < total)
        {
            if (u >= data.Length) throw new InvalidDataException("short compressed data");
            int c = data[u++];
            if (c >= 128)
            {
                int cnt = c - 128 + 1;
                for (int i = 0; i < cnt; i++)
                {
                    if (u >= data.Length || line >= total) throw new InvalidDataException("bad compressed run");
                    byte b = data[u++];
                    raw[line++] = b;
                    mem[memp] = b;
                    memp = (memp + 1) % NMem;
                }
            }
            else
            {
                if (u >= data.Length) throw new InvalidDataException("short compressed match");
                int offs = data[u++] + ((c & 3) << 8) + 1;
                // Stryker disable once Bitwise : c is a non-negative byte, so >> is already a logical shift
                int cnt = (c >> 2) + NMatch;
                int omemp = memp - offs;
                if (omemp < 0) omemp += NMem;
                for (int i = 0; i < cnt; i++)
                {
                    if (line >= total) throw new InvalidDataException("bad compressed match run");
                    byte b = mem[omemp];
                    raw[line++] = b;
                    mem[memp] = b;
                    memp = (memp + 1) % NMem;
                    omemp = (omemp + 1) % NMem;
                }
            }
        }
    }

    private static DisImage MakeImage(DisDisplay display, DRect rect, DrawChans chans, byte[] raw, int depth)
    {
        var image = display.NewImage(rect, chans, 0, 0);
        int bpl = DrawChans.BytesPerLine(rect, depth);
        for (int y = 0; y < rect.Dy; y++)
        {
            for (int x = 0; x < rect.Dx; x++)
            {
                uint argb;
                if (depth == 1)
                {
                    // Stryker disable once Bitwise : byte and non-negative indices make >> logical
                    int bit = (raw[y * bpl + (x >> 3)] >> (7 - (x & 7))) & 1;
                    argb = bit != 0 ? 0xffffffffu : 0u;
                }
                else if (depth == 2)
                {
                    int shift = 6 - 2 * (x & 3);
                    // Stryker disable once Bitwise : byte and non-negative indices make >> logical
                    int v = (raw[y * bpl + (x >> 2)] >> shift) & 3;
                    argb = 0xff000000u | (uint)(v * 85) << 16 | (uint)(v * 85) << 8 | (uint)(v * 85);
                }
                else if (depth == 4)
                {
                    // Stryker disable once Bitwise : byte and non-negative indices make >> logical
                    int v = (x & 1) == 0 ? raw[y * bpl + (x >> 1)] >> 4 : raw[y * bpl + (x >> 1)] & 0xf;
                    argb = 0xff000000u | (uint)(v * 17) << 16 | (uint)(v * 17) << 8 | (uint)(v * 17);
                }
                else if (depth == 8)
                {
                    uint v = raw[y * bpl + x];
                    argb = 0xff000000u | v << 16 | v << 8 | v;
                }
                else
                {
                    int bpp = (depth + 7) / 8;
                    int off = y * bpl + x * bpp;
                    byte r = raw[off], g = raw[off + 1], b = raw[off + 2];
                    byte a = bpp >= 4 ? raw[off + 3] : (byte)0xff;
                    argb = (uint)a << 24 | (uint)r << 16 | (uint)g << 8 | b;
                }
                image.SetRgba(rect.Min.X + x, rect.Min.Y + y, argb);
            }
        }
        return image;
    }

    private static int ParseField(byte[] data, int offset, int len)
        => ParseInt(Encoding.ASCII.GetString(data, offset, len).Trim());

    private static int ParseInt(string s)
        => s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? Convert.ToInt32(s[2..], 16)
            : int.Parse(s);
}
