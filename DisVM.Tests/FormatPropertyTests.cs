using System.Globalization;
using System.Text;
using DisVM;
using FsCheck.Xunit;

namespace DisVM.Tests;

internal sealed class FormatProbeException : Exception
{
    public FormatProbeException(string value) : base(value) => Value = value;
    public string Value { get; }
}

// docs/HOSTING.md H5: Format against a model of lib9 dofmt.c's _ifmt and the verbs
// libinterp/runt.c's xprint hands it.
public class FormatPropertyTests
{
    private static readonly WordSize[] WordSizes = [WordSize.Bits32, WordSize.Bits64];

    // A host's Probe module, as HostingTests' HostSys does: the export formats from its own frame
    // and writes the text to the test's writer. `kind` says how to read the payload string as the
    // Dis argument at index 1, where Format starts.
    internal static string FormatOne(WordSize wordSize, string format, string kind, string payload)
    {
        var output = new StringWriter();
        var native = new DisNativeModule("Probe").Export("fmt", (vm, frame) =>
        {
            string fmt = vm.ReadArgString(frame, 0) ?? "";
            string k = vm.ReadArgString(frame, 1) ?? "";
            string arg = vm.ReadArgString(frame, 2) ?? "";
            // xprint aligns a big or real to 8 bytes: on a 32-bit VM the probe's value starts
            // at argument slot 2, leaving the padding slot 1 as the compiled caller would.
            int start = k is "b" or "f" && vm.Layout.WordBytes == 4 ? 2 : 1;
            int at = vm.ArgumentOffset(start);
            switch (k)
            {
                case "w":
                    vm.Layout.WriteWord(frame.Data, at, int.Parse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture));
                    break;
                case "b":
                    vm.Layout.WriteBig(frame.Data, at, long.Parse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture));
                    break;
                case "f":
                    vm.Layout.WriteReal(frame.Data, at, double.Parse(arg, NumberStyles.Float, CultureInfo.InvariantCulture));
                    break;
                case "s":
                    vm.Layout.WriteHandle(frame.Data, at, vm.Heap.NewString(arg).Handle);
                    break;
                case "r":
                    break;
                case "Q":
                {
                    string[] parts = arg.Split('\0');
                    vm.Layout.WriteHandle(frame.Data, at, vm.Heap.NewString(parts[0]).Handle);
                    vm.Layout.WriteWord(frame.Data, at + vm.Layout.WordBytes,
                        int.Parse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture));
                    break;
                }
                default:
                    throw new InvalidOperationException("unknown probe kind " + k);
            }
            try
            {
                output.Write(SysNative.Format(vm, frame, fmt, start));
            }
            catch (DisRaiseException ex)
            {
                throw new FormatProbeException(ex.Value);
            }
        });

        var b = new TestModuleBuilder(wordSize);
        int w = b.Word;
        b.AddType(4 * w, 0xf0);
        int entry = b.AddFrameType(3);
        b.AddDefS("Probe", 0);
        b.AddDefS(format, w);
        b.AddDefS(kind, 2 * w);
        b.AddDefS(payload, 3 * w);
        int group = b.AddLinkage("fmt");
        b.Iload(0, group, b.LocalOffset(0));
        b.Mframe(b.LocalOffset(0), 0, b.LocalOffset(1));
        b.MovwMpToFrameIndirect(w, b.LocalOffset(1), 8 * w);
        b.MovwMpToFrameIndirect(2 * w, b.LocalOffset(1), 9 * w);
        b.MovwMpToFrameIndirect(3 * w, b.LocalOffset(1), 10 * w);
        b.Mcall(b.LocalOffset(1), 0, b.LocalOffset(0));
        b.Ret();

        var vm = new DisVm(wordSize);
        if (kind == "r")
            vm.LastError = payload;
        vm.RegisterNativeModule(native);
        var result = vm.Run(DisModule.Load(b.Build(0, entry, dataSize: 4 * w), wordSize), 1_000_000);
        if (result.ExitCode != 0)
            throw new InvalidOperationException($"{wordSize} probe failed: {result.ExitMessage}");
        return output.ToString();
    }

    private static string FormatString(bool big, bool unsigned, char verb, bool left, bool zero,
        bool plus, bool sharp, bool comma, int width, int prec)
    {
        var f = new StringBuilder("%");
        if (left) f.Append('-');
        if (zero) f.Append('0');
        if (plus) f.Append('+');
        if (sharp) f.Append('#');
        if (comma) f.Append(',');
        if (unsigned) f.Append('u');
        if (big) f.Append('b');
        if (width > 0) f.Append(width.ToString(CultureInfo.InvariantCulture));
        f.Append('.').Append(prec.ToString(CultureInfo.InvariantCulture)).Append(verb);
        return f.ToString();
    }

    // lib9 dofmt.c _ifmt: magnitude digits, commas, precision zero pad, sign and sharp count,
    // zero pad to the width unless '-', then _fmtcpy's space pad.
    private static string Ifmt(bool big, bool unsigned, char verb, long value, bool left, bool zero,
        bool plus, bool sharp, bool comma, int width, int prec)
    {
        int radix = verb is 'x' or 'X' ? 16 : verb == 'o' ? 8 : 10;
        bool upper = verb == 'X';
        string conv = upper ? "0123456789ABCDEF" : "0123456789abcdef";

        bool neg = false;
        ulong u;
        if (big)
        {
            if (!unsigned && value < 0)
            {
                neg = true;
                u = value == long.MinValue ? 0x8000000000000000UL : (ulong)(-value);
            }
            else
                u = (ulong)value;
        }
        else
        {
            int v = (int)value;
            if (!unsigned && v < 0)
            {
                neg = true;
                u = (uint)(-(long)v);
            }
            else
                u = (uint)v;
        }

        var digits = new StringBuilder(80);
        int n = 0;
        if (u == 0)
        {
            digits.Insert(0, '0');
            n = 1;
        }
        while (u != 0)
        {
            if (comma && n % 4 == 3)
            {
                digits.Insert(0, ',');
                n++;
            }
            digits.Insert(0, conv[(int)(u % (ulong)radix)]);
            u /= (ulong)radix;
            n++;
        }
        for (int pad = prec; n < pad; n++)
            digits.Insert(0, '0');
        if (neg || plus)
            n++;
        bool sharpUsed = sharp;
        if (sharp)
        {
            if (radix == 16)
                n += 2;
            else if (radix == 8)
            {
                if (digits[0] == '0')
                    sharpUsed = false;
                else
                    n++;
            }
        }
        if (zero && !left)
        {
            int pad = width - n;
            if (pad > 0)
            {
                digits.Insert(0, new string('0', pad));
                n += pad;
            }
            width = 0;
        }
        string prefix = "";
        if (sharpUsed)
        {
            if (radix == 16)
                prefix = upper ? "0X" : "0x";
            else if (radix == 8)
                prefix = "0";
        }
        string sign = neg ? "-" : plus ? "+" : "";
        string s = sign + prefix + digits;
        if (s.Length < width)
            s = left ? s.PadRight(width) : s.PadLeft(width);
        return s;
    }

    [Property(MaxTest = 100)]
    public bool Word_signed_verbs_match_ifmt(int value, int width, int prec,
        bool left, bool zero, bool plus, bool sharp, bool comma)
    {
        int w = (int)((uint)width % 21), p = (int)((uint)prec % 21);
        foreach (var ws in WordSizes)
        {
            foreach (char verb in "dxXo")
            {
                string fmt = FormatString(false, false, verb, left, zero, plus, sharp, comma, w, p);
                string expected = Ifmt(false, false, verb, value, left, zero, plus, sharp, comma, w, p);
                string actual = FormatOne(ws, fmt, "w", value.ToString(CultureInfo.InvariantCulture));
                if (actual != expected)
                    throw new Exception(
                        $"{ws} {fmt} value={value}: expected \"{expected}\", got \"{actual}\"");
            }
        }
        return true;
    }

    [Property(MaxTest = 100)]
    public bool Word_unsigned_verbs_match_ifmt(int value, int width, int prec,
        bool left, bool zero, bool plus, bool sharp, bool comma)
    {
        int w = (int)((uint)width % 21), p = (int)((uint)prec % 21);
        foreach (var ws in WordSizes)
        {
            foreach (char verb in "dx")
            {
                string fmt = FormatString(false, true, verb, left, zero, plus, sharp, comma, w, p);
                string expected = Ifmt(false, true, verb, value, left, zero, plus, sharp, comma, w, p);
                string actual = FormatOne(ws, fmt, "w", value.ToString(CultureInfo.InvariantCulture));
                if (actual != expected)
                    throw new Exception(
                        $"{ws} {fmt} value={value}: expected \"{expected}\", got \"{actual}\"");
            }
        }
        return true;
    }

    [Property(MaxTest = 100)]
    public bool Big_signed_verbs_match_ifmt(long value, int width, int prec,
        bool left, bool zero, bool plus, bool sharp, bool comma)
    {
        int w = (int)((uint)width % 21), p = (int)((uint)prec % 21);
        foreach (var ws in WordSizes)
        {
            foreach (char verb in "dx")
            {
                string fmt = FormatString(true, false, verb, left, zero, plus, sharp, comma, w, p);
                string expected = Ifmt(true, false, verb, value, left, zero, plus, sharp, comma, w, p);
                string actual = FormatOne(ws, fmt, "b", value.ToString(CultureInfo.InvariantCulture));
                if (actual != expected)
                    throw new Exception(
                        $"{ws} {fmt} value={value}: expected \"{expected}\", got \"{actual}\"");
            }
        }
        return true;
    }

    private static bool IsWellFormed(string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            if (char.IsHighSurrogate(s[i]))
            {
                if (i + 1 >= s.Length || !char.IsLowSurrogate(s[i + 1]))
                    return false;
                i++;
            }
            else if (char.IsLowSurrogate(s[i]))
                return false;
        }
        return true;
    }

    [Property(MaxTest = 100)]
    public bool String_verb_counts_width_and_precision_in_runes(string? value, int width, int prec, bool left)
    {
        string s = value ?? "";
        if (!IsWellFormed(s) || s.Contains('\0'))
            return true;
        int w = (int)((uint)width % 21), p = (int)((uint)prec % 21);
        string format = "%" + (left ? "-" : "") + (w > 0 ? w.ToString(CultureInfo.InvariantCulture) : "")
            + "." + p.ToString(CultureInfo.InvariantCulture) + "s";

        var runes = s.EnumerateRunes().ToArray();
        int shown = Math.Min(runes.Length, p);
        string body = string.Concat(runes.Take(shown).Select(r => r.ToString()));
        int pad = w - shown;
        string expected = pad > 0
            ? left ? body + new string(' ', pad) : new string(' ', pad) + body
            : body;

        foreach (var ws in WordSizes)
        {
            string actual = FormatOne(ws, format, "s", s);
            if (actual != expected)
                throw new Exception(
                    $"{ws} {format} value=\"{(value is null ? "<nil>" : s)}\": expected \"{expected}\", got \"{actual}\"");
        }
        return true;
    }

    [Property(MaxTest = 100)]
    public bool Quote_verb_quotes_only_when_needed(string? value)
    {
        string s = value ?? "";
        if (!IsWellFormed(s) || s.Contains('\0'))
            return true;
        string expected = s.Length == 0 || s.Any(c => c <= ' ' || c == '\'')
            ? "'" + s.Replace("'", "''") + "'"
            : s;

        foreach (var ws in WordSizes)
        {
            string actual = FormatOne(ws, "%q", "s", s);
            if (actual != expected)
                throw new Exception(
                    $"{ws} %q value=\"{(value is null ? "<nil>" : s)}\": expected \"{expected}\", got \"{actual}\"");
        }
        return true;
    }

    private static double ParseReal(string text)
    {
        // g_fmt writes .1 rather than 0.1; the C# parser wants a digit before the point.
        if (text.StartsWith('.'))
            text = "0" + text;
        else if (text.StartsWith("-."))
            text = "-0" + text[1..];
        else if (text.StartsWith("+."))
            text = "+0" + text[1..];
        return double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    [Property(MaxTest = 100)]
    public bool Fixed_real_parses_back_within_half_a_unit_of_the_last_digit(double value, int prec)
    {
        if (!double.IsFinite(value))
            return true;
        int n = (int)((uint)prec % 16);
        string format = "%." + n.ToString(CultureInfo.InvariantCulture) + "f";
        // Half a unit in the last decimal place, plus the half-ulp that double.Parse's
        // nearest-double result can add to the exact original value.
        double halfUlp = 0.5 * (Math.BitIncrement(Math.Abs(value)) - Math.Abs(value));
        double tolerance = 0.5 * Math.Pow(10, -n) + halfUlp;

        foreach (var ws in WordSizes)
        {
            string text = FormatOne(ws, format, "f", value.ToString("R", CultureInfo.InvariantCulture));
            double back;
            try
            {
                back = ParseReal(text);
            }
            catch (FormatException)
            {
                throw new Exception(
                    $"{ws} {format} value={value:R}: output \"{text}\" is not a number");
            }
            double error = Math.Abs(back - value);
            if (!(error <= tolerance || double.IsNaN(error)))
                throw new Exception(
                    $"{ws} {format} value={value:R}: \"{text}\" parses to {back:R}, error {error:R}");
        }
        return true;
    }

    [Property(MaxTest = 100)]
    public bool General_reals_round_trip_at_seventeen_digits(double value)
    {
        if (!double.IsFinite(value))
            return true;
        string payload = value.ToString("R", CultureInfo.InvariantCulture);

        foreach (var ws in WordSizes)
        {
            foreach (string format in new[] { "%.17g", "%g", "%.17e" })
            {
                string text = FormatOne(ws, format, "f", payload);
                double back;
                try
                {
                    back = ParseReal(text);
                }
                catch (FormatException)
                {
                    throw new Exception(
                        $"{ws} {format} value={value:R}: output \"{text}\" is not a number");
                }
                if (BitConverter.DoubleToInt64Bits(back) != BitConverter.DoubleToInt64Bits(value))
                    throw new Exception(
                        $"{ws} {format} value={value:R}: \"{text}\" parses to {back:R}");
            }
        }
        return true;
    }
}
