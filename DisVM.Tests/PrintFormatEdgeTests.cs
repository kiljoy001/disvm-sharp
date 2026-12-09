using DisVM;

namespace DisVM.Tests;

// Edge cases for the ported formatter, especially the branches the broad fixtures and
// FsCheck properties do not always reach.
public class PrintFormatEdgeTests
{
    private static void Check(string format, string kind, string payload, string expected)
    {
        foreach (var ws in new[] { WordSize.Bits32, WordSize.Bits64 })
            Assert.Equal(expected, FormatPropertyTests.FormatOne(ws, format, kind, payload));
    }

    [Fact]
    public void Incomplete_and_unknown_specs_follow_xprint()
    {
        Check("%", "w", "0", "");
        Check("abc%5", "w", "0", "abc");
        Check("%b", "w", "0", "");
        Check("a%zb", "w", "0", "a%zb");
        Check("%5%", "w", "0", "%");
        Check("100%%", "w", "0", "100%");
    }

    [Fact]
    public void Integer_edges_include_the_buffer_limits_and_extremes()
    {
        Check("%d", "w", int.MinValue.ToString(), "-2147483648");
        Check("%bd", "b", long.MinValue.ToString(), "-9223372036854775808");
        Check("%,d", "w", "-1234567", "-1,234,567");
        Check("%#.5o", "w", "8", "00010");
        Check("%+d", "w", "0", "+0");
        Check("% d", "w", "0", " 0");
        Check("%-+5d|", "w", "0", "+0   |");
        Check("%0.100d", "w", "1", new string('0', 65) + "1");
        Check("%0100d", "w", "1", new string('0', 65) + "1");
    }

    [Fact]
    public void Char_uses_a_rune_and_replaces_non_scalars()
    {
        Check("%c", "w", "-1", "\uFFFD");
        Check("%c", "w", "1114112", "\uFFFD");
        Check("%c", "w", "55296", "\uFFFD");
        Check("%c", "w", "1114111", char.ConvertFromUtf32(0x10FFFF));
        Check("%5c", "w", "65", "    A");
        Check("%-5c|", "w", "65", "A    |");
        Check("%.0c", "w", "65", "");
        Check("%.1c", "w", "65", "A");
        Check("%bc", "b", "65", "A");
    }

    [Fact]
    public void Strings_and_quotes_stop_at_nul_and_count_runes()
    {
        Check("%s", "s", "a\0b", "a");
        Check("%5s", "s", "a\0b", "    a");
        Check("%.1s", "s", "日本", "日");
        Check("%q", "s", "a\0b", "a");
        Check("%#q", "s", "abc", "'abc'");
        Check("%#q", "s", "", "''");
        Check("%q", "s", "'", "''''");
        Check("%8q", "s", "a b", "   'a b'");
        Check("%-8q|", "s", "a b", "'a b'   |");
        Check("%q", "s", "a\tb", "'a\tb'");
    }

    [Fact]
    public void Error_text_ignores_width_and_empty_error_is_error()
    {
        Check("%r", "w", "0", "error");
        Check("%10r", "w", "0", "error");
        Check("%-10r|", "w", "0", "error|");
    }

    [Fact]
    public void Real_edges_use_gfltconv_and_g_fmt()
    {
        Check("%010.2f", "f", "2.5", "      2.50");
        Check("%+g", "f", "1.5", "1.5");
        Check("%#g", "f", "1.5", "1.5");
        Check("%.0f", "f", "0.5", "0");
        Check("%.0f", "f", "2.5", "2");
        Check("%.20f", "f", "0.1", "0.10000000000000000555");
        Check("%.30f", "f", "0.1", "0.10000000000000000555");
        Check("%e", "f", "0", "0.000000e+00");
        Check("%G", "f", "1E-10", "1E-10");
        Check("%g", "f", "1E+100", "1e+100");
        Check("%g", "f", "0.0001", ".0001");
        Check("%8g", "f", "NaN", "    -NaN");
    }

    [Fact]
    public void Overflowing_width_or_precision_is_nomem()
    {
        foreach (var ws in new[] { WordSize.Bits32, WordSize.Bits64 })
        {
            var ex = Assert.Throws<FormatProbeException>(
                () => FormatPropertyTests.FormatOne(ws, "%2147483648d", "w", "0"));
            Assert.Equal("out of memory: main", ex.Value);
            ex = Assert.Throws<FormatProbeException>(
                () => FormatPropertyTests.FormatOne(ws, "%100000000d", "w", "0"));
            Assert.Equal("out of memory: main", ex.Value);
        }
    }
}
