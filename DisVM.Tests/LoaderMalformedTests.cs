using DisVM;

namespace DisVM.Tests;

public sealed class LoaderMalformedTests
{
    private static void Op(List<byte> b, int value)
    {
        if (value >= 0 && value <= 0x3f) b.Add((byte)value);
        else if (value >= -64 && value < 0) b.Add((byte)(value & 0x7f));
        else if (value >= -8192 && value <= 8191)
        {
            int hi = (value >> 8) & 0x3f;
            if (value < 0) hi |= 0x20;
            b.Add((byte)(0x80 | hi));
            b.Add((byte)(value & 0xff));
        }
        else
        {
            int hi = (value >> 24) & 0x1f;
            if (value < 0) hi |= 0x20;
            b.Add((byte)(0xc0 | hi));
            b.Add((byte)((value >> 16) & 0xff));
            b.Add((byte)((value >> 8) & 0xff));
            b.Add((byte)(value & 0xff));
        }
    }

    private static byte[] Minimal(
        int magic = 819248, int rt = 0, int ss = 0, int isize = 0,
        int dsize = 0, int hsize = 0, int lsize = 0, int entry = 0, int entryt = 0,
        byte[]? beforeName = null, bool withName = true, byte[]? tail = null,
        bool includeDataTerminator = true)
    {
        var b = new List<byte>();
        Op(b, magic);
        Op(b, rt);
        Op(b, ss);
        Op(b, isize);
        Op(b, dsize);
        Op(b, hsize);
        Op(b, lsize);
        Op(b, entry);
        Op(b, entryt);
        if (beforeName is not null) b.AddRange(beforeName);
        if (includeDataTerminator) b.Add(0);
        if (withName) { b.Add((byte)'T'); b.Add(0); }
        if (tail is not null) b.AddRange(tail);
        return b.ToArray();
    }

    [Fact]
    public void Load_rejects_null_stream_image_and_invalid_wordsize()
    {
        Assert.Equal("stream", Assert.Throws<ArgumentNullException>(() => DisModule.Load((Stream)null!, WordSize.Bits32, "s")).ParamName);
        Assert.Equal("image", Assert.Throws<ArgumentNullException>(() => DisModule.Load((byte[])null!, WordSize.Bits32, "s")).ParamName);
        Assert.Equal("wordSize", Assert.Throws<ArgumentOutOfRangeException>(() => DisModule.Load(Minimal(), (WordSize)0, "s")).ParamName);
    }

    [Fact]
    public void Load_accepts_signed_image_with_signature_bytes()
    {
        var b = new List<byte>();
        Op(b, 923426);
        Op(b, 2);
        b.Add(0xaa); b.Add(0xbb);
        Op(b, 0); Op(b, 0); Op(b, 0); Op(b, 0); Op(b, 0); Op(b, 0);
        Op(b, 0); Op(b, 0);
        b.Add(0); b.Add((byte)'T'); b.Add(0);
        var module = DisModule.Load(b.ToArray(), WordSize.Bits32, "signed");
        Assert.True(module.IsSigned);
        Assert.Equal("T", module.Name);
    }

    [Fact]
    public void Load_rejects_bad_magic_and_bad_section_counts()
    {
        var badMagic = new List<byte>(); Op(badMagic, 0);
        Assert.Contains("bad Dis magic 0", Assert.Throws<DisFormatException>(() => DisModule.Load(badMagic.ToArray(), WordSize.Bits32, "s")).Message);
        Assert.Contains("negative signature length", Assert.Throws<DisFormatException>(() =>
        {
            var b = new List<byte>(); Op(b, 923426); Op(b, -1);
            return DisModule.Load(b.ToArray(), WordSize.Bits32, "s");
        }).Message);
        Assert.Contains("negative section count", Assert.Throws<DisFormatException>(() => DisModule.Load(Minimal(isize: -1), WordSize.Bits32, "s")).Message);
        Assert.Contains("section count exceeds image", Assert.Throws<DisFormatException>(() => DisModule.Load(Minimal(isize: 60), WordSize.Bits32, "s")).Message);
    }

    [Fact]
    public void Load_rejects_bad_type_descriptors()
    {
        byte[] oneType(int id, int size, int mapLen)
        {
            var b = new List<byte>();
            Op(b, id); Op(b, size); Op(b, mapLen);
            return b.ToArray();
        }
        Assert.Contains("heap type id 2 out of range", Assert.Throws<DisFormatException>(() =>
            DisModule.Load(Minimal(hsize: 1, beforeName: oneType(2, 1, 0)), WordSize.Bits32, "s")).Message);
        Assert.Contains("implausible type descriptor", Assert.Throws<DisFormatException>(() =>
            DisModule.Load(Minimal(hsize: 1, beforeName: oneType(0, -1, 0)), WordSize.Bits32, "s")).Message);
    }

    [Fact]
    public void Load_data_item_payload_boundaries_and_kinds()
    {
        // Empty DEFW record is valid: count zero needs no payload.
        var empty = new List<byte>();
        empty.Add(0x20); Op(empty, 0); Op(empty, 0); // kind 2, count 0, target 0
        var m = DisModule.Load(Minimal(beforeName: empty.ToArray()), WordSize.Bits32, "s");
        var rec = Assert.Single(m.DataRecords);
        Assert.Equal(2, rec.Kind);
        Assert.Equal(0, rec.Count);
        Assert.Equal(0, rec.PayloadLength);

        // One DEFW needs four bytes; three remain.
        var shortData = new List<byte>();
        shortData.Add(0x21); Op(shortData, 0);
        shortData.AddRange(new byte[] { 1, 2, 3 });
        var ex = Assert.Throws<DisFormatException>(() =>
            DisModule.Load(Minimal(beforeName: shortData.ToArray(), withName: false, includeDataTerminator: false), WordSize.Bits32, "s"));
        Assert.Contains("truncated data: need 4 bytes, have 3", ex.Message);

        // Exactly all remaining bytes are consumed as payload, leaving no name.
        var exact = new List<byte>();
        exact.Add(0x21); Op(exact, 0);
        exact.AddRange(new byte[] { 1, 2, 3, 4 });
        Assert.Contains("unexpected end of file", Assert.Throws<DisFormatException>(() =>
            DisModule.Load(Minimal(beforeName: exact.ToArray(), withName: false, includeDataTerminator: false), WordSize.Bits32, "s")).Message);

        // Negative count is rejected as truncated data.
        var neg = new List<byte>();
        neg.Add(0x20); Op(neg, -1); Op(neg, 0);
        Assert.Contains("truncated data: need -4 bytes", Assert.Throws<DisFormatException>(() =>
            DisModule.Load(Minimal(beforeName: neg.ToArray(), withName: false, includeDataTerminator: false), WordSize.Bits32, "s")).Message);

        // Unknown data kind reports the 4-bit kind.
        var kind = new List<byte>();
        kind.Add(0xF0); Op(kind, 0); Op(kind, 0);
        Assert.Contains("bad data item kind 15", Assert.Throws<DisFormatException>(() =>
            DisModule.Load(Minimal(beforeName: kind.ToArray(), withName: false, includeDataTerminator: false), WordSize.Bits32, "s")).Message);
    }

    [Fact]
    public void Load_linkage_and_handler_tables_validate_counts()
    {
        var negNl = new List<byte>(); Op(negNl, -1);
        Assert.Contains("negative linkage descriptor count", Assert.Throws<DisFormatException>(() =>
            DisModule.Load(Minimal(rt: DisModule.HasLdt, tail: negNl.ToArray()), WordSize.Bits32, "s")).Message);

        var negImports = new List<byte>(); Op(negImports, 1); Op(negImports, -1);
        Assert.Contains("negative linkage import count", Assert.Throws<DisFormatException>(() =>
            DisModule.Load(Minimal(rt: DisModule.HasLdt, tail: negImports.ToArray()), WordSize.Bits32, "s")).Message);

        Assert.Contains("obsolete Dis linkage descriptor format", Assert.Throws<DisFormatException>(() =>
            DisModule.Load(Minimal(rt: DisModule.HasLdt0), WordSize.Bits32, "s")).Message);

        var negNh = new List<byte>(); Op(negNh, -1);
        Assert.Contains("negative handler count", Assert.Throws<DisFormatException>(() =>
            DisModule.Load(Minimal(rt: DisModule.HasExcept, tail: negNh.ToArray()), WordSize.Bits32, "s")).Message);

        var zeroNh = new byte[] { 0, 0 };
        var m = DisModule.Load(Minimal(rt: DisModule.HasExcept, tail: zeroNh), WordSize.Bits32, "s");
        Assert.Equal(0, m.ExceptionCount);
        Assert.Empty(m.Handlers);
    }

    [Fact]
    public void Load_validates_module_data_descriptor_when_data_is_present()
    {
        Assert.Contains("bad descriptor for module data", Assert.Throws<DisFormatException>(() =>
            DisModule.Load(Minimal(dsize: 4), WordSize.Bits32, "s")).Message);
    }

    [Fact]
    public void Load_section_count_equal_to_image_length_is_not_rejected_early()
    {
        int len = Minimal().Length;
        foreach (var img in new[]
        {
            Minimal(isize: len),
            Minimal(hsize: len),
            Minimal(lsize: len),
        })
        {
            Assert.Equal(len, img.Length);
            var ex = Assert.Throws<DisFormatException>(() => DisModule.Load(img, WordSize.Bits32, "s"));
            Assert.DoesNotContain("section count exceeds image", ex.Message);
        }
    }

    [Fact]
    public void Load_accepts_type_map_at_128_kib_boundary()
    {
        var before = new List<byte>();
        Op(before, 0); Op(before, 1); Op(before, 128 * 1024);
        before.AddRange(new byte[128 * 1024]);
        var m = DisModule.Load(Minimal(hsize: 1, beforeName: before.ToArray()), WordSize.Bits32, "s");
        var type = Assert.Single(m.Types);
        Assert.Equal(128 * 1024, type.PointerMap.Length);
        Assert.Equal(1, type.Size);
    }

    [Fact]
    public void Load_section_lengths_and_ldt_import_count_are_exact()
    {
        var b = new TestModuleBuilder(WordSize.Bits32);
        b.AddType(4);
        b.AddType(8);
        b.AddDefW(1, 0);
        b.AddLinkage("one", "two");
        b.AddExternalLink(0, 0, 0, "run");
        b.AddHandler(0, 0, 1, 1, ("boom", 1));
        b.Ret();
        var img = b.Build(0, 0, 4);
        var m = DisModule.Load(img, WordSize.Bits32, "s");
        Assert.Equal(m.TypeOffset - m.CodeOffset, m.CodeLength);
        Assert.Equal(m.DataOffset - m.TypeOffset, m.TypeLength);
        Assert.True(m.DataLength > 0);
        Assert.Equal(m.LinkageDescriptorOffset - m.LinkOffset, m.LinkLength);
        Assert.Equal(m.ExceptionOffset - m.LinkageDescriptorOffset, m.LinkageDescriptorLength);
        Assert.Equal(m.Image.Length - m.ExceptionOffset, m.ExceptionLength);
        Assert.Equal(2, m.LdtImportCount);
        Assert.Equal(1, m.ExceptionCount);
        Assert.True(m.CodeLength > 0);
        Assert.True(m.LinkLength > 0);
        Assert.True(m.LinkageDescriptorLength > 0);
        Assert.True(m.ExceptionLength > 0);
    }
}
