using DisVM;

namespace DisVM.Tests;

public class LoaderTests
{
    private static string FixtureRoot => Path.Combine(AppContext.BaseDirectory, "fixtures");

    public static IEnumerable<object[]> DisFiles()
    {
        foreach (var dir in new[] { "purgatorio32", "purgatorio64", "infernode64" })
        {
            var root = Path.Combine(FixtureRoot, dir);
            if (!Directory.Exists(root)) continue;
            foreach (var path in Directory.GetFiles(root, "*.dis").OrderBy(p => p))
                yield return new object[] { dir, Path.GetFileName(path) };
        }
    }

    [Theory]
    [MemberData(nameof(DisFiles))]
    public void Parses_real_module_in_both_word_sizes(string dir, string file)
    {
        var path = Path.Combine(FixtureRoot, dir, file);
        var m32 = DisModule.Load(path, WordSize.Bits32);
        var m64 = DisModule.Load(path, WordSize.Bits64);

        Assert.Equal(819248, m32.Magic); // XMAGIC, include/isa.h
        Assert.False(string.IsNullOrEmpty(m32.Name));
        Assert.True(m32.InstructionCount > 0, "module should have code");
        Assert.True(m32.Instructions.Count == m32.InstructionCount);
        Assert.True(m32.Types.Count == m32.TypeCount);
        Assert.True(m32.DeclaredDataSize >= 0);
        Assert.True(m32.CodeLength > 0);
        Assert.InRange(m32.EntryPc, 0, m32.InstructionCount - 1);

        // The .dis header has no word-size field: the same image must load
        // with identical structural facts under both VM modes.
        Assert.Equal(m32.Name, m64.Name);
        Assert.Equal(m32.InstructionCount, m64.InstructionCount);
        Assert.Equal(m32.TypeCount, m64.TypeCount);
        Assert.Equal(m32.ExternalLinkCount, m64.ExternalLinkCount);
        Assert.Equal(m32.EntryPc, m64.EntryPc);
        Assert.Equal(m32.EntryType, m64.EntryType);
        Assert.Equal(m32.DeclaredDataSize, m64.DeclaredDataSize);
        Assert.Equal(m32.StackSize, m64.StackSize);
    }

    [Fact]
    public void Cat_has_stable_parsed_facts()
    {
        var path = Path.Combine(FixtureRoot, "purgatorio64", "cat.dis");
        var m = DisModule.Load(path, WordSize.Bits64);

        Assert.Equal(92, m.InstructionCount);   // load.c isize field
        Assert.Equal(96, m.DeclaredDataSize);   // load.c dsize field
        Assert.Equal(6, m.TypeCount);           // load.c hsize field
        Assert.Equal(1, m.ExternalLinkCount);   // load.c lsize field
        Assert.Equal(0, m.EntryPc);
        Assert.Equal(5, m.EntryType);
        Assert.Equal(1280, m.StackSize);
        Assert.Equal("Cat", m.Name);
        Assert.Equal(96, m.Types[0].Size);      // module-data descriptor
    }

    [Fact]
    public void Real_32_and_64_bit_builds_encode_different_type_layouts()
    {
        var m32 = DisModule.Load(Path.Combine(FixtureRoot, "purgatorio32", "cat.dis"), WordSize.Bits32);
        var m64 = DisModule.Load(Path.Combine(FixtureRoot, "purgatorio64", "cat.dis"), WordSize.Bits64);

        // Same source, same instruction count, but pointer-sized layout differs.
        Assert.Equal(92, m32.InstructionCount);
        Assert.Equal(92, m64.InstructionCount);
        Assert.Equal(48, m32.Types[0].Size);
        Assert.Equal(96, m64.Types[0].Size);
        Assert.Equal(640, m32.StackSize);
        Assert.Equal(1280, m64.StackSize);
        Assert.Equal(new byte[] { 0xff, 0xf0 }, m32.Types[0].PointerMap);
        Assert.Equal(new byte[] { 0xff, 0xf0 }, m64.Types[0].PointerMap);
    }

    [Fact]
    public void Truncated_image_throws_typed_exception()
    {
        var path = Path.Combine(FixtureRoot, "purgatorio64", "cat.dis");
        var bytes = File.ReadAllBytes(path);
        var truncated = bytes.AsSpan(0, 40).ToArray();

        var ex = Assert.Throws<DisFormatException>(() => DisModule.Load(truncated, WordSize.Bits32));
        Assert.False(string.IsNullOrWhiteSpace(ex.Message));

        // Cutting later, inside variable-length sections, must also fail cleanly.
        var lateCut = bytes.AsSpan(0, bytes.Length - 20).ToArray();
        Assert.Throws<DisFormatException>(() => DisModule.Load(lateCut, WordSize.Bits64));
    }

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 0x00 })]
    [InlineData(new byte[] { 0x01, 0x02, 0x03, 0x04 })]
    public void Garbage_throws_typed_exception(byte[] image)
    {
        Assert.Throws<DisFormatException>(() => DisModule.Load(image, WordSize.Bits32));
    }

    [Fact]
    public void Stream_overload_matches_byte_overload()
    {
        var path = Path.Combine(FixtureRoot, "purgatorio64", "echo.dis");
        var bytes = File.ReadAllBytes(path);
        using var ms = new MemoryStream(bytes);
        var a = DisModule.Load(bytes, WordSize.Bits64, path);
        var b = DisModule.Load(ms, WordSize.Bits64, path);
        Assert.Equal(a.Name, b.Name);
        Assert.Equal(a.InstructionCount, b.InstructionCount);
    }

    // Images Fog's fog-dis fuzz target found: a data item whose count times its item size passes
    // int's range. A malformed image is a DisFormatException, never another exception.
    [Theory]
    [InlineData("deff-count-overflow.dis")]
    [InlineData("data-count-overflow-2.dis")]
    public void A_data_item_count_past_ints_range_is_a_format_error(string fixture)
    {
        var image = File.ReadAllBytes(Path.Combine(FixtureRoot, "fuzz", fixture));
        Assert.Throws<DisFormatException>(() => DisModule.Load(image, WordSize.Bits64, fixture));
    }

    // The same for each sized data item: DEFW (4 bytes an item), DEFF and DEFL (8), with the
    // largest count an operand holds.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(8)]
    public void Every_sized_data_items_count_is_checked(int dtype)
    {
        var b = new TestModuleBuilder(WordSize.Bits64);
        b.AddWordType(); // module data
        int entry = b.AddFrameType(0);
        b.Ret();
        var image = b.Build(0, entry, dataSize: 8);
        // The builder ends the data section with a 0 byte, just before the module name; put a data
        // item there whose count operand is 0x1fffffff, the largest positive 4-byte operand.
        int end = DataEnd(image);
        byte[] item = [(byte)(dtype << 4), 0xdf, 0xff, 0xff, 0xff, 0x00];
        byte[] patched = [.. image[..end], .. item, .. image[end..]];
        Assert.Throws<DisFormatException>(() => DisModule.Load(patched, WordSize.Bits64, "patched"));
    }

    // The offset of the data section's terminating 0, found by loading the image.
    private static int DataEnd(byte[] image)
    {
        var m = DisModule.Load(image, WordSize.Bits64, "probe");
        return m.DataOffset + m.DataLength - 1;
    }
}
