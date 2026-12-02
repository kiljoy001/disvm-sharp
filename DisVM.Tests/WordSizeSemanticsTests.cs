using DisVM;

namespace DisVM.Tests;

/// <summary>
/// These tests are the guard against silently treating 32- and 64-bit Dis as
/// the same mode. The real trees encode different type sizes and pointer
/// strides (see FORMAT.md §5).
/// </summary>
public class WordSizeSemanticsTests
{
    private static string FixtureRoot => Path.Combine(AppContext.BaseDirectory, "fixtures");

    [Fact]
    public void Entry_frame_and_argument_abi_scale_with_word_size()
    {
        var m32 = DisModule.Load(Path.Combine(FixtureRoot, "purgatorio32", "cat.dis"), WordSize.Bits32);
        var m64 = DisModule.Load(Path.Combine(FixtureRoot, "purgatorio64", "cat.dis"), WordSize.Bits64);
        var l32 = new WordLayout(WordSize.Bits32);
        var l64 = new WordLayout(WordSize.Bits64);

        Assert.Equal(32, l32.WordBytes * 8);   // ArgumentOffset(0) = 8*WORD
        Assert.Equal(64, l64.WordBytes * 8);
        Assert.Equal(64, m32.GetType(m32.EntryType)!.Size);
        Assert.Equal(128, m64.GetType(m64.EntryType)!.Size);
        Assert.Equal(2 * m32.GetType(m32.EntryType)!.Size, m64.GetType(m64.EntryType)!.Size);
    }

    [Fact]
    public void Dis_int_stays_32_bit_in_a_wider_slot_and_big_stays_64_bit()
    {
        foreach (var ws in new[] { WordSize.Bits32, WordSize.Bits64 })
        {
            var layout = new WordLayout(ws);
            var slot = new byte[layout.WordBytes];
            layout.WriteWord(slot, 0, -1);
            Assert.Equal(-1, layout.ReadWord(slot, 0));
            Assert.All(slot, b => Assert.Equal(0xff, b)); // sign-extended across the slot

            var big = new byte[8];
            layout.WriteBig(big, 0, 1L << 40);
            Assert.Equal(1L << 40, layout.ReadBig(big, 0));
        }
    }

    [Fact]
    public void A_32_bit_image_run_in_a_64_bit_vm_is_rejected()
    {
        // The container has no word-size tag; the caller declares the mode.
        // A mismatch shows up as an entry frame that cannot hold the 64-bit
        // register/argument ABI, and must not run silently.
        var module = DisModule.Load(Path.Combine(FixtureRoot, "purgatorio32", "cat.dis"), WordSize.Bits64);
        var output = new StringWriter();
        var vm = new DisVm(WordSize.Bits64, output);
        vm.RegisterNativeModule(SysNative.Create(output, Path.GetTempPath()));

        var ex = Assert.Throws<DisRuntimeException>(() =>
            vm.Run(module, 100_000, new[] { "cat", "/input.txt" }));
        Assert.Contains("word size", ex.Message);
    }

    [Fact]
    public void Pointer_slot_offsets_follow_the_mode_stride()
    {
        var m32 = DisModule.Load(Path.Combine(FixtureRoot, "purgatorio32", "cat.dis"), WordSize.Bits32);
        var m64 = DisModule.Load(Path.Combine(FixtureRoot, "purgatorio64", "cat.dis"), WordSize.Bits64);
        var l32 = new WordLayout(WordSize.Bits32);
        var l64 = new WordLayout(WordSize.Bits64);
        var t32 = m32.Types.First(t => t.Id == 2);
        var t64 = m64.Types.First(t => t.Id == 2);

        Assert.Equal(40, t32.Size);
        Assert.Equal(80, t64.Size);
        Assert.True(l64.IsPointerOffset(t64, 64));  // slot 8 at 8 bytes each
        Assert.True(l32.IsPointerOffset(t32, 32));  // slot 8 at 4 bytes each
        Assert.False(l32.IsPointerOffset(t32, 64)); // 64 is past the 32-bit object
    }
}
