using System.Text;
using DisVM;
using DisVM.Draw;

namespace DisVM.Tests;

public sealed class FontLoaderExtraTests
{
    private static byte[] Field(int value, int width = 12)
    {
        var b = new byte[width];
        Array.Fill(b, (byte)' ');
        var s = Encoding.ASCII.GetBytes(value.ToString());
        Array.Copy(s, 0, b, 0, Math.Min(s.Length, width));
        return b;
    }

    private static byte[] ImageHeader(string chan, DRect r)
    {
        var h = new byte[60];
        Array.Fill(h, (byte)' ');
        var c = Encoding.ASCII.GetBytes(chan);
        Array.Copy(c, 0, h, 0, Math.Min(11, c.Length));
        Field(r.Min.X).CopyTo(h, 12);
        Field(r.Min.Y).CopyTo(h, 24);
        Field(r.Max.X).CopyTo(h, 36);
        Field(r.Max.Y).CopyTo(h, 48);
        return h;
    }

    private static byte[] UncompressedImage(string chan, DRect r, byte[] raw)
    {
        var h = ImageHeader(chan, r);
        return h.Concat(raw).ToArray();
    }

    private static byte[] Block(int blockMax, byte[] payload)
    {
        var b = new byte[24 + payload.Length];
        Array.Fill(b, (byte)' ', 0, 24);
        Field(blockMax).CopyTo(b, 0);
        Field(payload.Length).CopyTo(b, 12);
        payload.CopyTo(b, 24);
        return b;
    }

    private static byte[] CompressedImage(string chan, DRect r, params byte[][] blocks)
    {
        var prefix = Encoding.ASCII.GetBytes("compressed\n").Concat(ImageHeader(chan, r)).ToArray();
        return prefix.Concat(blocks.SelectMany(b => b)).ToArray();
    }

    private static byte[] Literal(byte[] data)
    {
        var list = new List<byte>();
        int i = 0;
        while (i < data.Length)
        {
            int n = Math.Min(128, data.Length - i);
            list.Add((byte)(128 + n - 1));
            for (int j = 0; j < n; j++) list.Add(data[i + j]);
            i += n;
        }
        return list.ToArray();
    }

    private static byte[] Subfont(byte[] image, int n, int height, int ascent,
        params (int X, byte Top, byte Bottom, sbyte Left, byte Width)[] chars)
    {
        var b = new List<byte>(image);
        b.AddRange(Field(n));
        b.AddRange(Field(height));
        b.AddRange(Field(ascent));
        for (int i = 0; i < n + 1; i++)
        {
            (int X, byte Top, byte Bottom, sbyte Left, byte Width) c = i < chars.Length ? chars[i] : (0, (byte)0, (byte)1, (sbyte)0, (byte)0);
            b.Add((byte)c.X);
            b.Add((byte)(c.X >> 8));
            b.Add(c.Top);
            b.Add(c.Bottom);
            b.Add(unchecked((byte)c.Left));
            b.Add(c.Width);
        }
        return b.ToArray();
    }

    private static DisFont Load(DisFont? _, string fontText, Func<string, byte[]?> read)
    {
        var heap = new DisHeap(WordSize.Bits64);
        var d = heap.NewDisplay(8, 8);
        return FontLoader.Open(d, "/virtual/path.font", fontText, read);
    }

    private static DisFont Load(DisDisplay d, string fontText, Func<string, byte[]?> read)
        => FontLoader.Open(d, "/virtual/path.font", fontText, read);

    private static DisFont Load(string fontText, Func<string, byte[]?> read)
    {
        var heap = new DisHeap(WordSize.Bits64);
        return Load(heap.NewDisplay(8, 8), fontText, read);
    }

    [Fact]
    public void Font_text_errors_missing_subfonts_and_relative_absolute_paths()
    {
        Assert.Equal("bad font file", Assert.Throws<InvalidDataException>(() => Load("10", _ => null)).Message);
        Assert.Equal("bad font file", Assert.Throws<InvalidDataException>(() => Load("  ", _ => null)).Message);
        Assert.Equal("bad font height/ascent", Assert.Throws<InvalidDataException>(() => Load("0 8", _ => null)).Message);
        Assert.Equal("bad font height/ascent", Assert.Throws<InvalidDataException>(() => Load("-1 8", _ => null)).Message);
        Assert.Equal("bad font height/ascent", Assert.Throws<InvalidDataException>(() => Load("10 0", _ => null)).Message);
        Assert.Equal("bad font height/ascent", Assert.Throws<InvalidDataException>(() => Load("10 -2", _ => null)).Message);
        var none = Assert.Throws<InvalidDataException>(() => Load("10 8", _ => null));
        Assert.Equal("no readable subfont in /virtual/path.font", none.Message);

        var data = UncompressedImage("8", DRect.Rect(0, 0, 1, 1), new byte[] { 7 });
        var sub = Subfont(data, 1, 4, 3, (0, 0, 1, 0, 2), (2, 0, 1, 0, 0));
        var requested = new List<string>();
        var font = Load("10 8 65 66 rel.sub 67 68 /abs/sub", path =>
        {
            requested.Add(path);
            return path == "/abs/sub" ? sub : path.EndsWith("/rel.sub") ? sub : null;
        });
        Assert.Equal(new[] { "/virtual/rel.sub", "/abs/sub" }, requested);
        Assert.Equal("/virtual/path.font", font.Name);
        Assert.Equal(10, font.Height);
        Assert.Equal(8, font.Ascent);
        Assert.Equal(2, font.Subfonts.Count);
        Assert.Equal(65, font.Subfonts[0].Min);
        Assert.Equal(66, font.Subfonts[0].Max);
        Assert.Equal("rel.sub", font.Subfonts[0].Name);
        Assert.Equal("sub", font.Subfonts[1].Name);
        Assert.Equal("sub", font.Subfonts[1].Name);

        // A missing first subfont is skipped and a valid later one is used.
        var requested2 = new List<string>();
        var f2 = Load("0x10 0x8 65 66 missing 67 68 present", path =>
        {
            requested2.Add(path);
            return path.EndsWith("present") ? sub : null;
        });
        Assert.Equal(16, f2.Height);
        Assert.Equal(8, f2.Ascent);
        Assert.Single(f2.Subfonts);
        Assert.Equal(67, f2.Subfonts[0].Min);

        // Trailing incomplete record is ignored rather than indexed.
        var f3 = Load("10 8 65 66 rel", path => sub);
        Assert.Single(f3.Subfonts);
    }

    [Fact]
    public void Subfont_header_char_parsing_and_errors()
    {
        var img = UncompressedImage("8", DRect.Rect(0, 0, 1, 1), new byte[] { 1 });
        var valid = Subfont(img, 1, 5, 4, (0x1234, 1, 3, -2, 9), (0x1234 + 9, 0, 1, 0, 0));
        var font = Load("10 8 65 66 sub", _ => valid);
        var sf = font.Subfonts[0];
        Assert.Equal(65, sf.Min);
        Assert.Equal(66, sf.Max);
        Assert.Equal(5, sf.Height);
        Assert.Equal(4, sf.Ascent);
        Assert.Equal("sub", sf.Name);
        Assert.Equal(2, sf.Chars.Length);
        Assert.Equal(new FontChar(0x1234, 1, 3, -2, 9), sf.Chars[0]);
        Assert.Equal(new FontChar(0x1234 + 9, 0, 1, 0, 0), sf.Chars[1]);

        // Error paths.
        Assert.Equal("short image header", Assert.Throws<InvalidDataException>(() =>
            Load("10 8 0 1 sub", _ => new byte[0])).Message);
        Assert.Equal("short image header", Assert.Throws<InvalidDataException>(() =>
            Load("10 8 0 1 sub", _ => new byte[59])).Message);

        // Image exactly 60 bytes with one byte raw is valid; fewer raw leaves image parsing fine then subfont header error.
        var imgWithRaw = new byte[60 + 1];
        ImageHeader("8", DRect.Rect(0, 0, 1, 1)).CopyTo(imgWithRaw, 0);
        Assert.Equal("short subfont header", Assert.Throws<InvalidDataException>(() =>
            Load("10 8 0 1 sub", _ => imgWithRaw.Concat(new byte[35]).ToArray())).Message);
        Assert.Equal("bad subfont count", Assert.Throws<InvalidDataException>(() =>
            Load("10 8 0 1 sub", _ => imgWithRaw.Concat(Field(1)).Concat(Field(1)).Concat(Field(1)).Concat(new byte[1]).ToArray())).Message);
        Assert.Equal("bad subfont count", Assert.Throws<InvalidDataException>(() =>
            Load("10 8 0 1 sub", _ => imgWithRaw.Concat(Field(-1)).Concat(Field(1)).Concat(Field(1)).ToArray())).Message);
        // Negative n also could be encoded as hex parsed value; n=0 requires 6 bytes for one char.
        Assert.Equal("bad subfont count", Assert.Throws<InvalidDataException>(() =>
            Load("10 8 0 1 sub", _ => imgWithRaw.Concat(Field(0)).Concat(Field(1)).Concat(Field(1)).Concat(new byte[5]).ToArray())).Message);
        // Exact 36 header with n=0 and zero chars is valid.
        var exact = imgWithRaw.Concat(Field(0)).Concat(Field(1)).Concat(Field(1)).Concat(new byte[6]).ToArray();
        var ok = Load("10 8 0 1 sub", _ => exact);
        Assert.Single(ok.Subfonts[0].Chars);
    }

    [Fact]
    public void Uncompressed_image_all_depths_and_channels()
    {
        // depth 1 (chan "0")
        var r1 = DRect.Rect(1, 2, 5, 3);
        var raw1 = new byte[] { 0b10110000 };
        var f1 = Load("8 6 0 1 s", _ => Subfont(UncompressedImage("0", r1, raw1), 0, 3, 2, (0,0,1,0,0)));
        var i1 = f1.Subfonts[0].Bits;
        Assert.Equal(DRect.Rect(1, 2, 5, 3), i1.R);
        Assert.Equal(0xffffffffu, i1.GetRgba(1, 2));
        Assert.Equal(0u, i1.GetRgba(2, 2));
        Assert.Equal(0xffffffffu, i1.GetRgba(3, 2));
        Assert.Equal(0xffffffffu, i1.GetRgba(4, 2));

        // depth 2 (chan "1")
        var r2 = DRect.Rect(0, 0, 4, 1);
        var raw2 = new byte[] { 0b00011011 };
        var f2 = Load("8 6 0 1 s", _ => Subfont(UncompressedImage("1", r2, raw2), 0, 3, 2, (0,0,1,0,0)));
        var i2 = f2.Subfonts[0].Bits;
        Assert.Equal(0xff000000u, i2.GetRgba(0, 0));
        Assert.Equal(0xff555555u, i2.GetRgba(1, 0));
        Assert.Equal(0xffaaaaaau, i2.GetRgba(2, 0));
        Assert.Equal(0xffffffffu, i2.GetRgba(3, 0));

        // depth 4 (chan "2")
        var r4 = DRect.Rect(0, 0, 4, 1);
        var raw4 = new byte[] { 0x01, 0x2f };
        var f4 = Load("8 6 0 1 s", _ => Subfont(UncompressedImage("2", r4, raw4), 0, 3, 2, (0,0,1,0,0)));
        var i4 = f4.Subfonts[0].Bits;
        Assert.Equal(0xff000000u, i4.GetRgba(0, 0));
        Assert.Equal(0xff111111u, i4.GetRgba(1, 0));
        Assert.Equal(0xff222222u, i4.GetRgba(2, 0));
        Assert.Equal(0xffffffffu, i4.GetRgba(3, 0));

        // depth 8 (chan "3" CMap8)
        var f8 = Load("8 6 0 1 s", _ => Subfont(UncompressedImage("3", DRect.Rect(0, 0, 2, 1), new byte[] { 0x75, 0x80 }), 0, 3, 2, (0,0,1,0,0)));
        var i8 = f8.Subfonts[0].Bits;
        Assert.Equal(0xff757575u, i8.GetRgba(0, 0));
        Assert.Equal(0xff808080u, i8.GetRgba(1, 0));

        // RGB24 (3 bytes per pixel, alpha forced opaque)
        var frgb = Load("8 6 0 1 s", _ => Subfont(UncompressedImage("rgb", DRect.Rect(0, 0, 2, 1), new byte[] { 0x12, 0x34, 0x56, 0x78, 0x9a, 0xbc }), 0, 3, 2, (0,0,1,0,0)));
        Assert.Equal(0xff123456u, frgb.Subfonts[0].Bits.GetRgba(0, 0));
        Assert.Equal(0xff789abcu, frgb.Subfonts[0].Bits.GetRgba(1, 0));

        // RGBA32 (4 bytes per pixel including alpha)
        var frgba = Load("8 6 0 1 s", _ => Subfont(UncompressedImage("rgba", DRect.Rect(0, 0, 2, 2), new byte[]
        {
            0x12, 0x34, 0x56, 0x78, 0x9a, 0xbc, 0xde, 0xf0,
            0x01, 0x02, 0x03, 0x04, 0x11, 0x22, 0x33, 0x44,
        }), 0, 3, 2, (0,0,1,0,0)));
        var ir = frgba.Subfonts[0].Bits;
        Assert.Equal(0x78123456u, ir.GetRgba(0, 0));
        Assert.Equal(0xf09abcdeu, ir.GetRgba(1, 0));
        Assert.Equal(0x04010203u, ir.GetRgba(0, 1));
        Assert.Equal(0x44112233u, ir.GetRgba(1, 1));
    }

    [Fact]
    public void Compressed_images_literal_match_ring_and_multiple_blocks()
    {
        // Literal run and a self-match.
        byte[] raw = { 10, 20, 30, 40, 10, 20, 30, 40 };
        var payload = new List<byte>();
        payload.Add(131); // literal count 4
        payload.AddRange(new byte[] { 10, 20, 30, 40 });
        payload.Add(4); // cnt=(4>>2)+3=4, low bits 0
        payload.Add(3); // offs=3+1=4
        var img = CompressedImage("3", DRect.Rect(0, 0, 4, 2), Block(2, payload.ToArray()));
        var font = Load("8 6 0 1 s", _ => Subfont(img, 0, 3, 2, (0,0,1,0,0)));
        var bits = font.Subfonts[0].Bits;
        Assert.Equal(10, (int)(bits.GetRgba(0, 0) & 0xff));
        Assert.Equal(40, (int)(bits.GetRgba(3, 0) & 0xff));
        Assert.Equal(10, (int)(bits.GetRgba(0, 1) & 0xff));
        Assert.Equal(40, (int)(bits.GetRgba(3, 1) & 0xff));

        // Literal >128 bytes split across tokens and multiple blocks with non-zero miny.
        var bigRaw = Enumerable.Range(0, 260).Select(i => (byte)i).ToArray();
        var rect = DRect.Rect(2, 5, 2 + 260, 7); // bpl 260, Dy 2
        // Block 1: rows y5..6? Use both rows; split raw into literal tokens (2 tokens because 260>128).
        var lits = Literal(bigRaw.Take(260).ToArray());
        // This block covers both rows (blockMax=7) with one raw span of 520 bytes needed; instead use width130x2.
        var raw2 = Enumerable.Range(5, 260).Select(i => (byte)i).ToArray();
        var rect2 = DRect.Rect(3, 4, 3 + 130, 6); // bpl130, Dy2 total260
        var img2 = CompressedImage("3", rect2, Block(6, Literal(raw2)));
        var f2 = Load("8 6 0 1 s", _ => Subfont(img2, 0, 3, 2, (0,0,1,0,0)));
        var bits2 = f2.Subfonts[0].Bits;
        Assert.Equal(5, (int)(bits2.GetRgba(3, 4) & 0xff));
        Assert.Equal(134, (int)(bits2.GetRgba(3 + 129, 4) & 0xff));
        Assert.Equal(205, (int)(bits2.GetRgba(3 + 70, 5) & 0xff));

        // Match using c&3 high offset bits: 260 literals then c=1, low=0 => offs=257, cnt=3,
        // copies bytes at mem positions 3,4,5.
        var matchRaw = new byte[263];
        for (int i = 0; i < 260; i++) matchRaw[i] = (byte)(i % 251);
        // build custom literal + match payload
        var litData = matchRaw.Take(260).ToArray();
        byte[] matchedPayload;
        using (var ms = new MemoryStream())
        {
            var l = Literal(litData);
            ms.Write(l, 0, l.Length);
            ms.WriteByte(1); // cnt=3, c&3=1 -> offs=low + 256 +1
            ms.WriteByte(0);
            matchedPayload = ms.ToArray();
        }
        var img3 = CompressedImage("3", DRect.Rect(0, 0, 263, 1), Block(1, matchedPayload));
        var f3 = Load("8 6 0 1 s", _ => Subfont(img3, 0, 3, 2, (0,0,1,0,0)));
        var bits3 = f3.Subfonts[0].Bits;
        // Expected match copies bytes at raw[3], raw[4], raw[5] which are (3%251=3,4,5).
        Assert.Equal(3, (int)(bits3.GetRgba(260, 0) & 0xff));
        Assert.Equal(4, (int)(bits3.GetRgba(261, 0) & 0xff));
        Assert.Equal(5, (int)(bits3.GetRgba(262, 0) & 0xff));

        // Match with offset > written memory wraps omemp to positive: 4 literal bytes then offs 11 zeros.
        var wrapPayload = new byte[] { 131, 10, 20, 30, 40, 0, 10 }; // c=0 cnt3 offs=10+1=11
        var img4 = CompressedImage("3", DRect.Rect(0, 0, 7, 1), Block(1, wrapPayload));
        var f4 = Load("8 6 0 1 s", _ => Subfont(img4, 0, 3, 2, (0,0,1,0,0)));
        var b4 = f4.Subfonts[0].Bits;
        Assert.Equal(10, (int)(b4.GetRgba(0, 0) & 0xff));
        Assert.Equal(0, (int)(b4.GetRgba(4, 0) & 0xff));
        Assert.Equal(0, (int)(b4.GetRgba(6, 0) & 0xff));

        // Two blocks covering separate row ranges with non-zero miny.
        var blockRaw = new byte[] { 1, 2, 3, 4 };
        var img5 = CompressedImage("3", DRect.Rect(0, 5, 2, 7),
            Block(6, Literal(new byte[] { 1, 2 })), Block(7, Literal(new byte[] { 3, 4 })));
        var f5 = Load("8 6 0 1 s", _ => Subfont(img5, 0, 3, 2, (0,0,1,0,0)));
        var b5 = f5.Subfonts[0].Bits;
        Assert.Equal(1, (int)(b5.GetRgba(0, 5) & 0xff));
        Assert.Equal(2, (int)(b5.GetRgba(1, 5) & 0xff));
        Assert.Equal(3, (int)(b5.GetRgba(0, 6) & 0xff));
        Assert.Equal(4, (int)(b5.GetRgba(1, 6) & 0xff));
    }

    private static InvalidDataException CompressedError(byte[] subfont)
        => Assert.Throws<InvalidDataException>(() =>
            Load("8 6 0 1 s", _ => Subfont(subfont, 0, 3, 2, (0,0,1,0,0))));

    private static byte[] CompressedPayloadOnly(string chan, DRect rect, byte[] body, Func<byte[], byte[]>? mutateHeader = null)
    {
        var h = ImageHeader(chan, rect);
        var list = Encoding.ASCII.GetBytes("compressed\n").Concat(h).Concat(body).ToArray();
        if (mutateHeader is not null) list = mutateHeader(list);
        return list;
    }

    [Fact]
    public void Compressed_image_and_block_errors_report_messages()
    {
        var r = DRect.Rect(0, 0, 4, 1);
        // Short compressed header.
        Assert.Equal("short compressed image header", CompressedError(Encoding.ASCII.GetBytes("compressed\n")).Message);
        // Bad ldepth digit.
        var hBad = ImageHeader("4", r);
        Assert.Equal("bad ldepth", CompressedError(Encoding.ASCII.GetBytes("compressed\n").Concat(hBad).ToArray()).Message);
        // Bad channel name through FromString.
        Assert.Throws<NotSupportedException>(() => Load("8 6 0 1 s", _ =>
            Subfont(Encoding.ASCII.GetBytes("compressed\n").Concat(ImageHeader("bad", r)).ToArray(), 0, 3, 2, (0,0,1,0,0))));
        // Short block header: first block consumes all but 10 bytes (including the
        // appended subfont header), so the next block header check fails.
        var shortBlockBody = new byte[30];
        Array.Fill(shortBlockBody, (byte)' ', 0, 24);
        Field(1).CopyTo(shortBlockBody, 0);
        Field(38).CopyTo(shortBlockBody, 12);
        shortBlockBody[24] = 128; // one literal byte
        shortBlockBody[25] = 0x41;
        Assert.Equal("short compressed block", CompressedError(
            Encoding.ASCII.GetBytes("compressed\n").Concat(ImageHeader("3", DRect.Rect(0, 0, 1, 2))).Concat(shortBlockBody).ToArray()).Message);
        // Bad block payload length: asks for more bytes than remain.
        var badNbBlock = new byte[24 + 1];
        Array.Fill(badNbBlock, (byte)' ', 0, 24);
        Field(1).CopyTo(badNbBlock, 0);
        Field(1000).CopyTo(badNbBlock, 12);
        Assert.Equal("bad compressed block", CompressedError(CompressedPayloadOnly("3", r, badNbBlock)).Message);
        // Negative nb.
        var negNb = new byte[24];
        Array.Fill(negNb, (byte)' ', 0, 24);
        Field(1).CopyTo(negNb, 0);
        Field(-1).CopyTo(negNb, 12);
        Assert.Equal("bad compressed block", CompressedError(CompressedPayloadOnly("3", r, negNb)).Message);
        // Non-positive rows: blockMax=0 for y0=0.
        Assert.Equal("bad compressed block row", CompressedError(CompressedPayloadOnly("3", r, Block(0, new byte[1]))).Message);
        // Compressed decoding errors.
        Assert.Equal("short compressed data", CompressedError(CompressedPayloadOnly("3", r, Block(1, Array.Empty<byte>()))).Message);
        Assert.Equal("bad compressed run", CompressedError(CompressedPayloadOnly("3", DRect.Rect(0, 0, 1, 1), Block(1, new byte[] { 130, 1, 2, 3 }))).Message);
        Assert.Equal("bad compressed run", CompressedError(CompressedPayloadOnly("3", r, Block(1, new byte[] { 131 }))).Message);
        Assert.Equal("short compressed match", CompressedError(CompressedPayloadOnly("3", r, Block(1, new byte[] { 0 }))).Message);
        Assert.Equal("bad compressed match run", CompressedError(CompressedPayloadOnly("3", DRect.Rect(0, 0, 1, 1), Block(1, new byte[] { 0, 0 }))).Message);
        // Non-compressed image data shorter than the rectangle needs.
        var shortRgb = ImageHeader("rgb", DRect.Rect(0, 0, 100, 1)).Concat(new byte[2]).ToArray();
        Assert.Equal("short image data", CompressedError0(shortRgb).Message);
    }

    private static InvalidDataException CompressedError0(byte[] img)
        => Assert.Throws<InvalidDataException>(() =>
            Load("8 6 0 1 s", _ => Subfont(img, 0, 3, 2, (0,0,1,0,0))));

    [Fact]
    public void Real_font_overload_and_parse_edge_fields()
    {
        var heap = new DisHeap(WordSize.Bits64);
        var d = heap.NewDisplay(8, 8);
        var text = "10 8 65 66 sub";
        var sub = Subfont(UncompressedImage("8", DRect.Rect(0, 0, 1, 1), new byte[] { 1 }), 0, 2, 1, (0,0,1,0,0));
        var font = FontLoader.Open(d, "/virtual/font", text, _ => sub);
        Assert.Equal(10, font.Height);
        Assert.Single(font.Subfonts);
    }
}

public sealed class FontLoaderMoreTests
{
    private static byte[] Field(int value, int width = 12)
    {
        var b = new byte[width];
        Array.Fill(b, (byte)' ');
        var s = Encoding.ASCII.GetBytes(value.ToString());
        Array.Copy(s, 0, b, 0, Math.Min(s.Length, width));
        return b;
    }

    private static byte[] ImageHeader(string chan, DRect r)
    {
        var h = new byte[60];
        Array.Fill(h, (byte)' ');
        var c = Encoding.ASCII.GetBytes(chan);
        Array.Copy(c, 0, h, 0, Math.Min(11, c.Length));
        Field(r.Min.X).CopyTo(h, 12); Field(r.Min.Y).CopyTo(h, 24);
        Field(r.Max.X).CopyTo(h, 36); Field(r.Max.Y).CopyTo(h, 48);
        return h;
    }

    private static byte[] Subfont(byte[] image, int n, int height, int ascent, params (int X, byte Top, byte Bottom, sbyte Left, byte Width)[] chars)
    {
        var b = new List<byte>(image);
        b.AddRange(Field(n)); b.AddRange(Field(height)); b.AddRange(Field(ascent));
        for (int i = 0; i < n + 1; i++)
        {
            (int X, byte Top, byte Bottom, sbyte Left, byte Width) c = i < chars.Length ? chars[i] : (0, (byte)0, (byte)1, (sbyte)0, (byte)0);
            b.Add((byte)c.X); b.Add((byte)(c.X >> 8)); b.Add(c.Top); b.Add(c.Bottom);
            b.Add(unchecked((byte)c.Left)); b.Add(c.Width);
        }
        return b.ToArray();
    }

    private static DisFont Load(string text, Func<string, byte[]?> read, string path = "/virtual/font")
    {
        var heap = new DisHeap(WordSize.Bits64);
        return FontLoader.Open(heap.NewDisplay(8, 8), path, text, read);
    }

    private static DisFont LoadImg(byte[] img, string path = "/virtual/font")
        => Load("8 6 0 1 s", _ => img, path);

    private static byte[] Block(int max, byte[] payload)
    {
        var b = new byte[24 + payload.Length];
        Array.Fill(b, (byte)' ', 0, 24);
        Field(max).CopyTo(b, 0); Field(payload.Length).CopyTo(b, 12); payload.CopyTo(b, 24);
        return b;
    }

    [Fact]
    public void Font_loader_more_edges_paths_tokens_and_headers()
    {
        var sub = Subfont(ImageHeader("3", DRect.Rect(0, 0, 1, 1)).Concat(new byte[] { 7 }).ToArray(), 0, 2, 1, (0,0,1,0,0));
        var paths = new List<string>();
        var font = Load("8 6 0 1 sub", p => { paths.Add(p); return sub; }, "/");
        Assert.Single(paths);
        Assert.StartsWith("./", paths[0]);
        Assert.Single(font.Subfonts);

        // Seven tokens with trailing incomplete record: the loop must not index tokens[7].
        var f3 = Load("8 6 0 1 s 7 8", _ => sub);
        Assert.Single(f3.Subfonts);

        // n=1 header with only 9 of the 12 char bytes: bad subfont count.
        var img = ImageHeader("3", DRect.Rect(0, 0, 1, 1)).Concat(new byte[] { 1 }).ToArray();
        var bad = img.Concat(Field(1)).Concat(Field(2)).Concat(Field(1)).Concat(new byte[9]).ToArray();
        Assert.Equal("bad subfont count", Assert.Throws<InvalidDataException>(() => LoadImg(bad)).Message);

        // Depth 2 and 4 with two rows exercises row stride and bit fields.
        var raw2 = new byte[] { 0b00011011, 0b11100100 };
        var f2 = LoadImg(Subfont(ImageHeader("1", DRect.Rect(0, 0, 4, 2)).Concat(raw2).ToArray(), 0, 2, 1, (0,0,1,0,0)));
        var bits2 = f2.Subfonts[0].Bits;
        Assert.Equal(0xffffffffu, bits2.GetRgba(0, 1));
        Assert.Equal(0xffaaaaaau, bits2.GetRgba(1, 1));
        Assert.Equal(0xff555555u, bits2.GetRgba(2, 1));
        Assert.Equal(0xff000000u, bits2.GetRgba(3, 1));

        var raw4 = new byte[] { 0x01, 0x2f, 0x80, 0xf1 };
        var f4 = LoadImg(Subfont(ImageHeader("2", DRect.Rect(0, 0, 4, 2)).Concat(raw4).ToArray(), 0, 2, 1, (0,0,1,0,0)));
        var bits4 = f4.Subfonts[0].Bits;
        Assert.Equal(0xff888888u, bits4.GetRgba(0, 1));
        Assert.Equal(0xff000000u, bits4.GetRgba(1, 1));
        Assert.Equal(0xffffffffu, bits4.GetRgba(2, 1));
        Assert.Equal(0xff111111u, bits4.GetRgba(3, 1));

        // Bad channel field that starts with a digit but has length 2.
        var hBad = ImageHeader("4x", DRect.Rect(0, 0, 1, 1));
        Assert.Throws<NotSupportedException>(() => LoadImg(Subfont(Encoding.ASCII.GetBytes("compressed\n").Concat(hBad).ToArray(), 0, 2, 1, (0,0,1,0,0))));
        Assert.Throws<NotSupportedException>(() => LoadImg(Subfont(ImageHeader("4x", DRect.Rect(0, 0, 1, 1)).Concat(new byte[1]).ToArray(), 0, 2, 1, (0,0,1,0,0))));

        // Checked compressed/uncompressed raw size overflow.
        var big = ImageHeader("3", DRect.Rect(0, 0, 65536, 65536));
        var compressed = Encoding.ASCII.GetBytes("compressed\n").Concat(big).ToArray();
        Assert.Throws<OverflowException>(() => LoadImg(Subfont(compressed, 0, 2, 1, (0,0,1,0,0))));
        var uncomp = ImageHeader("0", DRect.Rect(0, 0, 65536, 524289)).ToArray();
        Assert.Throws<OverflowException>(() => LoadImg(Subfont(uncomp, 0, 2, 1, (0,0,1,0,0))));
    }

    [Fact]
    public void Exact_boundary_checks_in_image_and_compressed_data()
    {
        // Compressed header ends exactly at EOF: original proceeds to block check and reports short block.
        var raw = new byte[71];
        Array.Fill(raw, (byte)' ');
        Encoding.ASCII.GetBytes("compressed\n").CopyTo(raw, 0);
        raw[11] = (byte)'3';
        Field(0).CopyTo(raw, 23); Field(0).CopyTo(raw, 35);
        Field(4).CopyTo(raw, 47); Field(1).CopyTo(raw, 59);
        Assert.Equal("short compressed block", Assert.Throws<InvalidDataException>(() => LoadImg(raw)).Message);

        // Uncompressed image header ends exactly at EOF.
        var h = ImageHeader("3", DRect.Rect(0, 0, 0, 0));
        Assert.Equal("short subfont header", Assert.Throws<InvalidDataException>(() => LoadImg(h)).Message);

        // Uncompressed data ends exactly at EOF: image succeeds then subfont header is short.
        var h1 = ImageHeader("3", DRect.Rect(0, 0, 1, 1)).Concat(new byte[] { 9 }).ToArray();
        Assert.Equal("short subfont header", Assert.Throws<InvalidDataException>(() => LoadImg(h1)).Message);

        // Block header ends exactly at EOF with nb=0: block parse succeeds then decode reports short data.
        var img = Encoding.ASCII.GetBytes("compressed\n").Concat(ImageHeader("3", DRect.Rect(0, 0, 1, 1))).ToArray();
        var block = new byte[24];
        Array.Fill(block, (byte)' ');
        Field(1).CopyTo(block, 0); Field(0).CopyTo(block, 12);
        Assert.Equal("short compressed data", Assert.Throws<InvalidDataException>(() => LoadImg(img.Concat(block).ToArray())).Message);

        // Block payload ends exactly at EOF: decode succeeds, then subfont header is short.
        var payload = new byte[] { 128, 7 };
        var block2 = new byte[24 + payload.Length];
        Array.Fill(block2, (byte)' ', 0, 24);
        Field(1).CopyTo(block2, 0); Field(payload.Length).CopyTo(block2, 12); payload.CopyTo(block2, 24);
        Assert.Equal("short subfont header", Assert.Throws<InvalidDataException>(() => LoadImg(img.Concat(block2).ToArray())).Message);
    }
}

public sealed class FontLoaderDepth2WideTests
{
    private static byte[] Field(int value, int width = 12)
    {
        var b = new byte[width]; Array.Fill(b, (byte)' ');
        var s = Encoding.ASCII.GetBytes(value.ToString());
        Array.Copy(s, 0, b, 0, Math.Min(s.Length, width));
        return b;
    }
    private static byte[] Subfont(byte[] image)
    {
        var b = new List<byte>(image);
        b.AddRange(Field(0)); b.AddRange(Field(2)); b.AddRange(Field(1));
        for (int i = 0; i < 1; i++) { b.Add(0); b.Add(0); b.Add(0); b.Add(1); b.Add(0); b.Add(0); }
        return b.ToArray();
    }
    [Fact]
    public void Depth2_wide_rows_use_row_stride_and_byte_x_offset()
    {
        var h = new byte[60]; Array.Fill(h, (byte)' ');
        var c = Encoding.ASCII.GetBytes("1"); Array.Copy(c, 0, h, 0, 1);
        Field(0).CopyTo(h, 12); Field(0).CopyTo(h, 24); Field(8).CopyTo(h, 36); Field(2).CopyTo(h, 48);
        // bpl = (8*2+7)/8 = 2; row0 bytes A,B; row1 bytes C,D (0x00,0x55,0xaa,0xff)
        var raw = new byte[] { 0x00, 0x55, 0xaa, 0xff };
        var data = Subfont(h.Concat(raw).ToArray());
        var heap = new DisHeap(WordSize.Bits64);
        var font = FontLoader.Open(heap.NewDisplay(8, 8), "/virtual/f", "2 2 0 1 s", _ => data);
        var bits = font.Subfonts[0].Bits;
        // row1: x=0..3 read first byte 0xaa => 0xaa each channel; x=4..7 read 0xff => white
        Assert.Equal(0xffaaaaaau, bits.GetRgba(0, 1));
        Assert.Equal(0xffaaaaaau, bits.GetRgba(3, 1));
        Assert.Equal(0xffffffffu, bits.GetRgba(4, 1));
        Assert.Equal(0xffffffffu, bits.GetRgba(7, 1));
        // row0 byte0 0x00 -> black, x=4 row0 byte1 0x55 -> v=1 => 0x555555
        Assert.Equal(0xff000000u, bits.GetRgba(0, 0));
        Assert.Equal(0xff555555u, bits.GetRgba(4, 0));
    }
}
