using DisVM;
using FsCheck.Xunit;

namespace DisVM.Tests;

// docs/HOSTING.md H10: detect an image's word size from its type maps and module data.
public class WordSizeTests
{
    private static string FixtureRoot => Path.Combine(AppContext.BaseDirectory, "fixtures");

    [Theory]
    [InlineData("purgatorio32", WordSize.Bits32)]
    [InlineData("purgatorio64", WordSize.Bits64)]
    [InlineData("sweep32", WordSize.Bits32)]
    [InlineData("sweep64", WordSize.Bits64)]
    [InlineData("infernode64", WordSize.Bits64)]
    public void Sized_directories_detect_their_word_size(string directory, WordSize expected)
    {
        var files = Directory.GetFiles(Path.Combine(FixtureRoot, directory), "*.dis");
        Assert.NotEmpty(files);
        foreach (string file in files)
        {
            byte[] image = File.ReadAllBytes(file);
            Assert.Equal(expected, DisModule.DetectWordSize(image));
            Assert.Equal(expected, DisModule.Load(image).WordSize);
        }
    }

    [Fact]
    public void Suffixed_fixture_files_detect_their_word_size()
    {
        int checked32 = 0, checked64 = 0;
        foreach (string file in Directory.GetFiles(FixtureRoot, "*.dis", SearchOption.AllDirectories))
        {
            WordSize? expected = file.EndsWith("32.dis", StringComparison.Ordinal) ? WordSize.Bits32
                : file.EndsWith("64.dis", StringComparison.Ordinal) ? WordSize.Bits64
                : null;
            if (expected is null)
                continue;
            byte[] image = File.ReadAllBytes(file);
            Assert.Equal(expected, DisModule.DetectWordSize(image));
            if (expected == WordSize.Bits32) checked32++;
            else checked64++;
        }
        Assert.True(checked32 >= 20, checked32.ToString());
        Assert.True(checked64 >= 15, checked64.ToString());
    }

    [Fact]
    public void Malformed_fixture_images_throw_a_format_exception()
    {
        foreach (string file in Directory.GetFiles(Path.Combine(FixtureRoot, "fuzz"), "*.dis"))
        {
            var ex = Assert.Throws<DisFormatException>(
                () => DisModule.DetectWordSize(File.ReadAllBytes(file)));
            Assert.StartsWith("<detect>:", ex.Message);
        }
        Assert.Throws<ArgumentNullException>(() => DisModule.DetectWordSize(null!));
    }

    private static byte[] Synthetic(int typeSize, byte pointerMap, int dataSize,
        Action<TestModuleBuilder>? data = null)
    {
        var b = new TestModuleBuilder(WordSize.Bits64);
        b.AddType(Math.Max(typeSize, dataSize), 0x00); // module data type (id 0)
        b.AddType(typeSize, pointerMap);
        int entry = b.AddFrameType(0);
        data?.Invoke(b);
        return b.Build(0, entry, dataSize: dataSize);
    }

    [Fact]
    public void A_pointer_bit_past_the_eight_byte_extent_proves_bits32()
    {
        // Size 8 with a pointer at word 1: (1+1)*8 = 16 > 8.
        Assert.Equal(WordSize.Bits32, DisModule.DetectWordSize(Synthetic(8, 0x40, 8)));
        // Size 32 with a pointer at word 7: (7+1)*8 = 64 > 32.
        Assert.Equal(WordSize.Bits32, DisModule.DetectWordSize(Synthetic(32, 0x01, 32)));
        // The same bit within the 8-byte extent is consistent with 64-bit.
        Assert.Equal(WordSize.Bits64, DisModule.DetectWordSize(Synthetic(8, 0x80, 8)));
    }

    [Fact]
    public void A_pointer_item_at_four_mod_eight_proves_bits32()
    {
        byte[] defs = Synthetic(8, 0x00, 16, b => b.AddDefS("x", 4));
        Assert.Equal(WordSize.Bits32, DisModule.DetectWordSize(defs));
        byte[] defa = Synthetic(8, 0x00, 16, b => b.AddDefA(0, 1, 4));
        Assert.Equal(WordSize.Bits32, DisModule.DetectWordSize(defa));
    }

    [Fact]
    public void Pointer_bits_outside_both_layouts_are_a_contradiction()
    {
        // Size 4 with a pointer at word 1 is outside a 4-byte and an 8-byte element.
        var ex = Assert.Throws<DisFormatException>(
            () => DisModule.DetectWordSize(Synthetic(4, 0x40, 8)));
        Assert.Contains("contradict", ex.Message);
    }

    [Property(MaxTest = 200)]
    public bool Only_a_format_exception_escapes_arbitrary_bytes(byte[]? data)
    {
        byte[] image = data ?? Array.Empty<byte>();
        try
        {
            DisModule.DetectWordSize(image);
            return true;
        }
        catch (DisFormatException)
        {
            return true;
        }
        catch
        {
            return false;
        }
    }
}
