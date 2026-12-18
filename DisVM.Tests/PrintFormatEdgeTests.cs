using System.Reflection;
using System.Text;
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
        Check("%bz", "w", "0", "%bz");
        Check("%5z", "w", "0", "%5z");
        Check("%5%", "w", "0", "%");
        Check("100%%", "w", "0", "100%");
    }

    [Fact]
    public void Dot_without_digits_is_precision_zero()
    {
        Check("%.s", "s", "abc", "");
        Check("%.d", "w", "42", "42");
        Check("%.0s", "s", "abc", "");
    }

    [Fact]
    public void Width_and_precision_parse_without_a_dot()
    {
        // lib9/fmt.c _fmtdispatch: after a width, a second number is the precision.
        Check("%5-3d", "w", "42", "042  ");
    }

    [Fact]
    public void Integer_edges_include_the_buffer_limits_and_extremes()
    {
        Check("%d", "w", int.MinValue.ToString(), "-2147483648");
        Check("%bd", "b", long.MinValue.ToString(), "-9223372036854775808");
        Check("%,d", "w", "-1234567", "-1,234,567");
        Check("%X", "w", "255", "FF");
        Check("%#.5o", "w", "8", "00010");
        Check("%+d", "w", "0", "+0");
        Check("% d", "w", "0", " 0");
        Check("%-+5d|", "w", "0", "+0   |");
        Check("%0.100d", "w", "1", new string('0', 65) + "1");
        Check("%0100d", "w", "1", new string('0', 65) + "1");
        Check("%.2147483647d", "w", "1", new string('0', 65) + "1");
    }

    [Fact]
    public void A_second_format_argument_follows_the_first()
    {
        Check("%q %d", "Q", "a b\0" + "7", "'a b' 7");
    }

    [Fact]
    public void Char_uses_a_rune_and_replaces_non_scalars()
    {
        Check("%c", "w", "0", "\0");
        Check("%c", "w", "-1", "\uFFFD");
        Check("%c", "w", "1114112", "\uFFFD");
        Check("%c", "w", "55296", "\uFFFD");
        Check("%c", "w", "57343", "\uFFFD");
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
        Check("%s", "s", "\0abc", "");
        Check("%d", "f", "2.5", "0");
        Check("%5s", "s", "a\0b", "    a");
        Check("%.1s", "s", "日本", "日");
        Check("%q", "s", "a\0b", "a");
        Check("%#q", "s", "abc", "'abc'");
        Check("%#q", "s", "", "''");
        Check("%q", "s", "'", "''''");
        Check("%8q", "s", "'", "    ''''");
        Check("%8q", "s", "a b", "   'a b'");
        Check("%-8q|", "s", "a b", "'a b'   |");
        Check("%q", "s", "a\tb", "'a\tb'");
    }

    [Fact]
    public void Error_text_ignores_width_and_empty_error_is_error()
    {
        Check("%r", "r", "", "error");
        Check("%10r", "r", "", "error");
        Check("%-10r|", "r", "", "error|");
        Check("%r", "r", "oops", "oops");
        Check("%10r", "r", "oops", "oops");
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
    public void Real_values_from_the_fmtverbs_fixture_match_infernos_emu()
    {
        // fmtverbs.expected, produced by Inferno's emu; libmath/gfltconv.c and g_fmt.c.
        Check("%g", "f", "0.1", ".1");
        Check("%g", "f", "1E+10", "1e+10");
        Check("%g", "f", "100000", "100000");
        Check("%g", "f", "1E+06", "1e+06");
        Check("%g", "f", "1E+07", "1e+07");
        Check("%g", "f", "1.5E-05", "1.5e-05");
        Check("%g", "f", "0", "0");
        Check("%g", "f", "-2.5", "-2.5");
        Check("%.3g", "f", "1234.5678", "1.23e+03");
        Check("%10g", "f", "2.5", "       2.5");
        Check("%-10g|", "f", "2.5", "2.5       |");
        Check("%g", "f", "123456789", "123456789");
        Check("%g", "f", "1E+100", "1e+100");
        Check("%g", "f", "0.0001", ".0001");
        Check("%g", "f", "1", "1");
        Check("%g", "f", "100", "100");
        Check("%.10g", "f", "0.3333333333333333", "0.3333333333");
        Check("%.0g", "f", "15", "15");
        Check("%.0g", "f", "1000", "1000");
        Check("%.0g", "f", "100000", "1e+05");
        Check("%g", "f", "1E-05", "1e-05");
        Check("%g", "f", "0.000123456", ".000123456");
        Check("%f", "f", "3.14159", "3.141590");
        Check("%.2f", "f", "3.14159", "3.14");
        Check("%8.3f", "f", "3.14159", "   3.142");
        Check("%-8.1f|", "f", "3.14159", "3.1     |");
        Check("%.1f", "f", "0.05", "0.1");
        Check("%f", "f", "1E+20", "100000000000000000000.000000");
        Check("%f", "f", "-0.5", "-0.500000");
        Check("%f", "f", "0", "0.000000");
        Check("%.3f", "f", "1234.5678", "1234.568");
        Check("%10.2f", "f", "-1.005", "     -1.00");
        Check("%010.2f", "f", "2.5", "      2.50");
        Check("%+f", "f", "2.5", "+2.500000");
        Check("%e", "f", "31415.9", "3.141590e+04");
        Check("%.2e", "f", "31415.9", "3.14e+04");
        Check("%e", "f", "0", "0.000000e+00");
        Check("%e", "f", "1E-100", "1.000000e-100");
        Check("%.0e", "f", "5", "5e+00");
        Check("%12.3e|", "f", "12345.6789", "   1.235e+04|");
        Check("%e", "f", "-1", "-1.000000e+00");
        Check("%E", "f", "31415.9", "3.141590E+04");
        Check("%.3E", "f", "31415.9", "3.142E+04");
        Check("%G", "f", "1E-10", "1E-10");
        Check("%G", "f", "1E+10", "1E+10");
        Check("%.3G", "f", "1234.5678", "1.23E+03");
        Check("%.0g", "f", "10000", "10000");
        Check("%.1g", "f", "1.5", "2");
        Check("%10g", "f", "0.0001", "    0.0001");
        Check("%10g", "f", "100", "       100");
        Check("%10.3g", "f", "1200", "   1.2e+03");
        Check("%10g", "f", "1E+10", "     1e+10");
        Check("%g", "f", "123", "123");
        Check("% f", "f", "1.5", " 1.500000");
        Check("% e", "f", "1.5", " 1.500000e+00");
        Check("%+g", "f", "1.5", "1.5");
        Check("%+e", "f", "1.5", "+1.500000e+00");
        Check("%#g", "f", "1.5", "1.5");
        Check("%#.0f", "f", "3", "3.");
        Check("%#.3g", "f", "1", "1.00");
        Check("%#e", "f", "1", "1.000000e+00");
        Check("%g", "f", "Infinity", "Infinity");
        Check("%g", "f", "-Infinity", "-Infinity");
        Check("%g", "f", "NaN", "-NaN");
        Check("%f", "f", "Infinity", "Infinity");
        Check("%e", "f", "-Infinity", "-Infinity");
        Check("%8g", "f", "NaN", "    -NaN");
        Check("%.30f", "f", "0.1", "0.10000000000000000555");
        Check("%.40f", "f", "0.1", "0.10000000000000000555");
        Check("%.17g", "f", "0.1", "0.10000000000000001");
        Check("%.20g", "f", "0.1", "0.10000000000000000555");
    }

    [Fact]
    public void Output_cap_boundaries_follow_the_16MiB_rule()
    {
        const int max = 16 * 1024 * 1024;
        foreach (var ws in new[] { WordSize.Bits32, WordSize.Bits64 })
        {
            Assert.Equal(max, FormatPropertyTests.FormatOne(ws, "%16777216.0c", "w", "65").Length);
            AssertCap(ws, "%16777217.0c", "w", "65");
            AssertCap(ws, "x%16777216.0c", "w", "65");
            AssertCap(ws, new string('x', max + 1), "w", "0");
            Assert.Equal(max, FormatPropertyTests.FormatOne(ws, "x%s", "s", new string('x', max - 1)).Length);
            AssertCap(ws, "x%s", "s", new string('x', max));
            Assert.Equal(max, FormatPropertyTests.FormatOne(ws, "%s%d", "Q",
                new string('x', max - 1) + "\0" + "1").Length);
            AssertCap(ws, "%s%d", "Q", new string('x', max) + "\0" + "1");
        }
    }

    private static void AssertCap(WordSize ws, string format, string kind, string payload)
    {
        var ex = Assert.Throws<FormatProbeException>(
            () => FormatPropertyTests.FormatOne(ws, format, kind, payload));
        Assert.Equal("out of memory: main", ex.Value);
    }

    [Fact]
    public void Direct_format_rejects_an_int_overflowing_width_or_precision()
    {
        foreach (var ws in new[] { WordSize.Bits32, WordSize.Bits64 })
        {
            var b = new TestModuleBuilder(ws);
            int type = b.AddType(64, 0x00);
            int entry = b.AddFrameType(2);
            var module = DisModule.Load(b.Build(0, entry, dataSize: 64), ws);
            var frame = new DisFrame(1, module.GetType(type)!, new byte[64], module);
            var vm = new DisVm(ws);
            var ex = Assert.Throws<DisRaiseException>(() => PrintFormat.Format(vm, frame, "%2147483648d", 0));
            Assert.Equal("out of memory: main", ex.Value);
            ex = Assert.Throws<DisRaiseException>(() => PrintFormat.Format(vm, frame, "%.2147483648d", 0));
            Assert.Equal("out of memory: main", ex.Value);
        }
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

    private static void InvokeFormatHelper(string name, Type[] parameterTypes, params object[] args)
    {
        var method = typeof(PrintFormat).GetMethod(name,
            BindingFlags.Static | BindingFlags.NonPublic, parameterTypes)!;
        try
        {
            method.Invoke(null, args);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            throw ex.InnerException;
        }
    }

    [Fact]
    public void Output_cap_helpers_guard_exact_boundaries()
    {
        const int max = 16 * 1024 * 1024;
        var sb = new StringBuilder(max);
        sb.Length = max;

        var pad = new[] { typeof(StringBuilder), typeof(int) };
        sb.Length = max - 1;
        InvokeFormatHelper("Pad", pad, sb, 1);
        Assert.Equal(max, sb.Length);
        sb.Length = max - 1;
        Assert.Equal("out of memory: main",
            Assert.Throws<DisRaiseException>(() => InvokeFormatHelper("Pad", pad, sb, 2)).Value);

        var append = new[] { typeof(StringBuilder), typeof(char) };
        sb.Length = max - 1;
        InvokeFormatHelper("Append", append, sb, 'x');
        Assert.Equal(max, sb.Length);
        sb.Length = max;
        Assert.Equal("out of memory: main",
            Assert.Throws<DisRaiseException>(() => InvokeFormatHelper("Append", append, sb, 'x')).Value);

        var appendText = new[] { typeof(StringBuilder), typeof(string) };
        sb.Length = max - 1;
        InvokeFormatHelper("AppendText", appendText, sb, "x");
        Assert.Equal(max, sb.Length);
        sb.Length = max - 1;
        Assert.Equal("out of memory: main",
            Assert.Throws<DisRaiseException>(() => InvokeFormatHelper("AppendText", appendText, sb, "xy")).Value);

        var appendBuffer = new[] { typeof(StringBuilder), typeof(char[]), typeof(int), typeof(int) };
        var buffer = new[] { 'x', 'y' };
        sb.Length = max - 1;
        InvokeFormatHelper("AppendText", appendBuffer, sb, buffer, 0, 1);
        Assert.Equal(max, sb.Length);
        sb.Length = max - 1;
        Assert.Equal("out of memory: main",
            Assert.Throws<DisRaiseException>(() => InvokeFormatHelper("AppendText", appendBuffer, sb, buffer, 0, 2)).Value);
    }
}
