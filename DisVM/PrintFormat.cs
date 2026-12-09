using System.Globalization;
using System.Text;

namespace DisVM;

/// <summary>
/// The formatter behind <see cref="SysNative.Format"/>: libinterp/runt.c's xprint
/// scanning over lib9's fmt (dofmt.c, fmtquote.c). docs/HOSTING.md H5.
/// </summary>
internal static class PrintFormat
{
    // xprint buffers at most 16 MiB of output (docs/HOSTING.md H5.4).
    private const int MaxOutput = 16 * 1024 * 1024;

    private const string LowerDigits = "0123456789abcdef";
    private const string UpperDigits = "0123456789ABCDEF";

    private struct Spec
    {
        public int Width, Prec;
        public bool HasWidth, HasPrec;
        public bool Zero, Left, Plus, Sharp, Comma, Unsigned, Space;
    }

    public static string Format(DisVm vm, DisFrame frame, string format, int firstArg)
    {
        var sb = new StringBuilder();
        int arg = firstArg;
        int i = 0;
        while (i < format.Length)
        {
            char c = format[i++];
            if (c != '%')
            {
                Append(sb, c);
                continue;
            }
            // Stryker disable once Equality : at i == Length the scan ends either way
            if (i >= format.Length)
                // Stryker disable once Statement : falling through also finds no verb and writes nothing
                break;

            // xprint scans the spec itself and rewrites '*' and 'b' before handing it to lib9's fmt.
            var user = new StringBuilder();
            bool big = false;
            char verb = '\0';
            bool haveVerb = false;
            while (i < format.Length)
            {
                char s = format[i++];
                if (s == '*')
                {
                    int star = ReadWordArg(vm, frame, ref arg);
                    user.Append(star.ToString(CultureInfo.InvariantCulture));
                    continue;
                }
                if (s == 'b')
                {
                    big = true;
                    user.Append(s);
                    continue;
                }
                if (s is '-' or '+' or '#' or ',' or 'u' or ' ' or '.'
                    || (s >= '0' && s <= '9'))
                {
                    user.Append(s);
                    continue;
                }
                verb = s;
                haveVerb = true;
                break;
            }
            if (!haveVerb)
                continue;

            if (verb == '%')
            {
                Append(sb, '%');
                continue;
            }
            if (verb is 'd' or 'o' or 'x' or 'X' or 'c' or 's' or 'q' or 'r'
                or 'e' or 'E' or 'f' or 'g' or 'G')
            {
                Spec f = ParseSpec(user);
                switch (verb)
                {
                    case 'd':
                    case 'o':
                    case 'x':
                    case 'X':
                        FormatInt(vm, frame, ref arg, f, big, verb, sb);
                        break;
                    case 'c':
                        FormatChar(vm, frame, ref arg, f, big, sb);
                        break;
                    case 's':
                        FormatString(vm, frame, ref arg, f, sb);
                        break;
                    case 'q':
                        FormatQuote(vm, frame, ref arg, f, sb);
                        break;
                    case 'r':
                        AppendText(sb, string.IsNullOrEmpty(vm.LastError) ? "error" : vm.LastError);
                        break;
                    case 'e':
                    case 'E':
                    case 'f':
                    case 'g':
                    case 'G':
                        FormatReal(vm, frame, ref arg, f, verb, sb);
                        break;
                }
                continue;
            }

            // H5.4: an unrecognised verb writes the text from '%' through it and consumes no argument.
            Append(sb, '%');
            AppendText(sb, user.ToString());
            Append(sb, verb);
        }
        return sb.ToString();
    }

    // lib9/fmt.c _fmtdispatch: flags, width, '.' and precision.
    private static Spec ParseSpec(StringBuilder spec)
    {
        var f = new Spec();
        int i = 0;
        while (i < spec.Length)
        {
            char c = spec[i];
            switch (c)
            {
                case '-': f.Left = true; i++; continue;
                case '+': f.Plus = true; i++; continue;
                case '#': f.Sharp = true; i++; continue;
                case ',': f.Comma = true; i++; continue;
                case 'u': f.Unsigned = true; i++; continue;
                case ' ':
                    f.Space = true;
                    i++;
                    continue;
                case '.':
                    f.HasWidth = true;
                    f.HasPrec = true;
                    i++;
                    continue;
            }
            if (c == '0' && !f.HasWidth)
            {
                f.Zero = true;
                i++;
                continue;
            }
            // Stryker disable once Equality : leading zero is insignificant in the number
            if (c >= '0' && c <= '9')
            {
                int n = 0;
                while (i < spec.Length && spec[i] >= '0' && spec[i] <= '9')
                {
                    int d = spec[i] - '0';
                    if (n > (int.MaxValue - d) / 10)
                        throw new DisRaiseException("out of memory: main");
                    n = n * 10 + d;
                    i++;
                }
                if (f.HasWidth)
                {
                    f.HasPrec = true;
                    f.Prec = n;
                }
                else
                {
                    f.HasWidth = true;
                    f.Width = n;
                }
                continue;
            }
            i++;
        }
        return f;
    }

    // lib9/dofmt.c _ifmt, including its 70-character buffer and p > buf+3 limits.
    private static void FormatInt(DisVm vm, DisFrame frame, ref int arg, Spec f, bool big, char verb,
        StringBuilder sb)
    {
        bool neg = false;
        ulong u;
        if (big)
        {
            long v = ReadBigArg(vm, frame, ref arg);
            if (!f.Unsigned && v < 0)
            {
                neg = true;
                // Stryker disable once Conditional : unchecked -long.MinValue is the same 2^63 pattern
                u = v == long.MinValue ? 0x8000000000000000UL : (ulong)(-v);
            }
            else
                u = (ulong)v;
        }
        else
        {
            int v = ReadWordArg(vm, frame, ref arg);
            if (!f.Unsigned && v < 0)
            {
                neg = true;
                u = (uint)(-(long)v);
            }
            else
                u = (uint)v;
        }

        int radix = verb switch { 'o' => 8, 'x' or 'X' => 16, _ => 10 };
        string conv = verb == 'X' ? UpperDigits : LowerDigits;
        var buf = new char[70];
        int p = buf.Length - 1;
        int n = 0;
        if (u == 0)
        {
            buf[p--] = '0';
            n = 1;
        }
        while (u != 0)
        {
            if (f.Comma && n % 4 == 3)
            {
                buf[p--] = ',';
                n++;
            }
            buf[p--] = conv[(int)(u % (ulong)radix)];
            u /= (ulong)radix;
            n++;
        }
        for (int w = f.Prec; n < w && p > 3; n++)
            buf[p--] = '0';
        if (neg || f.Plus || f.Space)
            n++;
        bool sharp = f.Sharp;
        if (sharp)
        {
            if (radix == 16)
                n += 2;
            else if (radix == 8)
            {
                if (buf[p + 1] == '0')
                    sharp = false;
                else
                    n++;
            }
        }
        int width = f.Width;
        if (f.Zero && !f.Left)
        {
            for (int w = width; n < w && p > 3; n++)
                buf[p--] = '0';
            width = 0;
        }
        if (sharp)
        {
            if (radix == 16)
                buf[p--] = verb;
            if (radix == 16 || radix == 8)
                buf[p--] = '0';
        }
        if (neg)
            buf[p--] = '-';
        else if (f.Plus)
            buf[p--] = '+';
        else if (f.Space)
            buf[p--] = ' ';

        int pad = width - n;
        if (!f.Left)
            Pad(sb, pad);
        AppendText(sb, buf, p + 1, n);
        if (f.Left)
            Pad(sb, pad);
    }

    // xprint turns %c into lib9's %C, so it is one rune formatted by _runefmt.
    private static void FormatChar(DisVm vm, DisFrame frame, ref int arg, Spec f, bool big, StringBuilder sb)
    {
        // Stryker disable once Conditional : both branches are truncated to the same low word
        int value = big ? (int)ReadBigArg(vm, frame, ref arg) : ReadWordArg(vm, frame, ref arg);
        if (value < 0 || value > 0x10FFFF || (value >= 0xD800 && value <= 0xDFFF))
            value = 0xFFFD;

        int n = 1;
        if (f.HasPrec && n > f.Prec)
            n = 0;
        int pad = f.Width - n;
        if (!f.Left)
            Pad(sb, pad);
        if (n > 0)
            AppendText(sb, new Rune(value).ToString());
        if (f.Left)
            Pad(sb, pad);
    }

    // lib9/dofmt.c fmtstrcpy and _fmtcpy: C strings end at NUL; width and precision are runes.
    private static void FormatString(DisVm vm, DisFrame frame, ref int arg, Spec f, StringBuilder sb)
    {
        string s = CString(vm.ReadArgString(frame, arg++));
        var runes = s.EnumerateRunes().ToArray();
        int n = runes.Length;
        // Stryker disable once Equality : cutting to the precision already present is a no-op
        if (f.HasPrec && n > f.Prec)
            n = f.Prec;
        int pad = f.Width - n;
        if (!f.Left)
            Pad(sb, pad);
        for (int k = 0; k < n; k++)
            AppendText(sb, runes[k].ToString());
        if (f.Left)
            Pad(sb, pad);
    }

    // lib9/fmtquote.c _quotesetup/qstrfmt: '#' or a rune <= space or ' quotes, ' is doubled,
    // the width counts output runes and precision is ignored.
    private static void FormatQuote(DisVm vm, DisFrame frame, ref int arg, Spec f, StringBuilder sb)
    {
        string s = CString(vm.ReadArgString(frame, arg++));
        var runes = s.EnumerateRunes().ToArray();
        bool quoted = f.Sharp || runes.Length == 0;
        if (!quoted)
        {
            foreach (var r in runes)
            {
                if (r.Value <= ' ' || r.Value == '\'')
                {
                    quoted = true;
                    // Stryker disable once Statement : quoted is already true for the remaining runes
                    break;
                }
            }
        }

        int n = runes.Length;
        if (quoted)
        {
            n += 2;
            foreach (var r in runes)
                if (r.Value == '\'')
                    n++;
        }
        int pad = f.Width - n;
        if (!f.Left)
            Pad(sb, pad);
        if (quoted)
            Append(sb, '\'');
        foreach (var r in runes)
        {
            AppendText(sb, r.ToString());
            if (quoted && r.Value == '\'')
                Append(sb, '\'');
        }
        if (quoted)
            Append(sb, '\'');
        if (f.Left)
            Pad(sb, pad);
    }

    // libmath/gfltconv.c gfltconv: precision defaults to 6 and caps at 20; %g without a
    // width or precision is g_fmt; the final _fmtcpy keeps only width and '-'.
    private static void FormatReal(DisVm vm, DisFrame frame, ref int arg, Spec f, char verb,
        StringBuilder sb)
    {
        double d = ReadRealArg(vm, frame, ref arg);
        int precision = f.HasPrec ? f.Prec : 6;
        // Stryker disable once Equality : precision 20 is still 20
        if (precision > 20)
            precision = 20;
        char echr = 'e';
        bool fixedPoint = false;
        string digits;
        int exponent;
        bool sign;

        if ((verb == 'g' || verb == 'G') && !f.HasWidth && !f.HasPrec)
        {
            AppendPadded(sb, GFmt(d, verb == 'G' ? 'E' : 'e'), f.Width, f.Left);
            return;
        }

        if (verb == 'f')
        {
            (digits, exponent, sign) = Dtoa.Convert(d, 3, precision);
            fixedPoint = true;
        }
        else if (verb is 'e' or 'E')
        {
            echr = verb == 'E' ? 'E' : 'e';
            (digits, exponent, sign) = Dtoa.Convert(d, 2, 1 + precision);
        }
        else
        {
            echr = verb == 'G' ? 'E' : 'e';
            if (precision > 0)
                (digits, exponent, sign) = Dtoa.Convert(d, 2, precision);
            else
            {
                (digits, exponent, sign) = Dtoa.Convert(d, 0, precision);
                precision = digits.Length;
                // Stryker disable once Equality : equality assigns the same precision it already has
                if (exponent > precision && exponent <= precision + 4)
                    precision = exponent;
            }
            if (exponent >= -3 && exponent <= precision)
            {
                fixedPoint = true;
                precision -= exponent;
            }
            else
                // Stryker disable once Statement, Update : the g trailing-zero
                // clamp below always reduces this to ndig-1 after either ++ or --
                precision--;
        }

        if (exponent == 9999)
        {
            // Infinity or NaN.
            precision = 0;
            exponent = digits.Length;
            fixedPoint = true;
        }

        int ndig = digits.Length;
        if ((verb is 'g' or 'G') && !f.Sharp)
        {
            if (fixedPoint)
            {
                // Stryker disable once Equality : equality assigns precision the value it already has
                if (precision + exponent > ndig)
                {
                    precision = ndig - exponent;
                    // Stryker disable once Equality : clamping a zero to zero is a no-op
                    if (precision < 0)
                        precision = 0;
                }
            }
            // Stryker disable once Equality, Unary : at equality ndig-1 is already the value
            else if (precision > ndig - 1)
                precision = ndig - 1;
        }

        var text = new StringBuilder();
        if (sign)
            text.Append('-');
        else if (f.Plus)
            text.Append('+');
        else if (f.Space)
            text.Append(' ');
        if (fixedPoint)
        {
            int i;
            for (i = 0; i < exponent; i++)
                text.Append(i < ndig ? digits[i] : '0');
            if (i == 0)
                text.Append('0');
            if (precision > 0 || f.Sharp)
                text.Append('.');
            for (i = 0; i != precision; i++)
                text.Append(0 <= i + exponent && i + exponent < ndig ? digits[i + exponent] : '0');
        }
        else
        {
            text.Append(digits[0]);
            if (precision > 0 || f.Sharp)
                text.Append('.');
            for (int i = 0; i != precision; i++)
                text.Append(i < ndig - 1 ? digits[i + 1] : '0');
            text.Append(echr);
            text.Append(exponent <= 0 ? '-' : '+');
            int e = exponent <= 0 ? 1 - exponent : exponent - 1;
            var rev = new StringBuilder();
            for (; e != 0; e /= 10)
                rev.Append((char)('0' + e % 10));
            while (rev.Length < 2)
                rev.Append('0');
            for (int i = rev.Length - 1; i >= 0; i--)
                text.Append(rev[i]);
        }

        AppendPadded(sb, text.ToString(), f.Width, f.Left);
    }

    // libmath/g_fmt.c g_fmt: the shortest form, with its decpt <= -4 || decpt > ndigits+5
    // rule, no leading zero before '.', and an exponent of at least two digits.
    private static string GFmt(double d, char echr)
    {
        var (digits, decpt, sign) = Dtoa.Convert(d, 0, 0);
        var b = new StringBuilder();
        if (sign)
            b.Append('-');
        if (decpt == 9999)
        {
            b.Append(digits);
            return b.ToString();
        }

        int ndigits = digits.Length;
        if (decpt <= -4 || decpt > ndigits + 5)
        {
            b.Append(digits[0]);
            if (ndigits > 1)
            {
                b.Append('.');
                b.Append(digits[1..]);
            }
            b.Append(echr);
            int e = decpt - 1;
            // Stryker disable once Equality : this branch has decpt > ndigits+5, so e != 0 here
            if (e < 0)
            {
                b.Append('-');
                e = -e;
            }
            else
                b.Append('+');
            int j = 2, k = 10;
            while (10 * k <= e)
            {
                j++;
                k *= 10;
            }
            for (; ; )
            {
                int digit = e / k;
                b.Append((char)('0' + digit));
                if (--j <= 0)
                    break;
                e -= digit * k;
                e *= 10;
            }
        }
        else if (decpt <= 0)
        {
            b.Append('.');
            for (; decpt < 0; decpt++)
                b.Append('0');
            b.Append(digits);
        }
        else
        {
            int i = 0;
            while (i < ndigits)
            {
                b.Append(digits[i++]);
                if (--decpt == 0 && i < ndigits)
                    b.Append('.');
            }
            for (; decpt > 0; decpt--)
                b.Append('0');
        }
        return b.ToString();
    }

    private static void AppendPadded(StringBuilder sb, string text, int width, bool left)
    {
        int pad = width - text.Length;
        if (!left)
            Pad(sb, pad);
        AppendText(sb, text);
        if (left)
            Pad(sb, pad);
    }

    private static string CString(string? s)
    {
        if (string.IsNullOrEmpty(s))
            return "";
        int nul = s.IndexOf('\0');
        return nul >= 0 ? s[..nul] : s;
    }

    // xprint reads a non-big argument as WORD (runt.c: WORD i = *(WORD*)va;) and hands it to
    // lib9's %d, which takes the low 32 bits; truncate rather than fault on any stored bits.
    private static int ReadWordArg(DisVm vm, DisFrame frame, ref int arg)
    {
        long raw = vm.Layout.WordBytes == 8 ? vm.ReadArgBig(frame, arg) : vm.ReadArgWord(frame, arg);
        arg++;
        return unchecked((int)raw);
    }

    // xprint aligns reals like bigs (runt.c: while((va - fp) & (IBY2LG-1)) va++).
    private static double ReadRealArg(DisVm vm, DisFrame frame, ref int arg)
    {
        if (vm.Layout.WordBytes == 4 && (arg & 1) != 0)
            arg++;
        double v = vm.ReadArgReal(frame, arg);
        arg += 8 / vm.Layout.WordBytes;
        return v;
    }

    // xprint aligns the argument pointer to IBY2LG before a big (runt.c:
    // while((va - fp) & (IBY2LG-1)) va++); a big then takes two words on a 32-bit VM.
    private static long ReadBigArg(DisVm vm, DisFrame frame, ref int arg)
    {
        if (vm.Layout.WordBytes == 4 && (arg & 1) != 0)
            arg++;
        long v = vm.ReadArgBig(frame, arg);
        arg += 8 / vm.Layout.WordBytes;
        return v;
    }

    private static void Pad(StringBuilder sb, int n)
    {
        // Stryker disable once Equality : a zero pad count is already no padding
        if (n <= 0)
            return;
        if (n > MaxOutput - sb.Length)
            throw new DisRaiseException("out of memory: main");
        sb.Append(' ', n);
    }

    private static void Append(StringBuilder sb, char c)
    {
        if (sb.Length >= MaxOutput)
            throw new DisRaiseException("out of memory: main");
        sb.Append(c);
    }

    private static void AppendText(StringBuilder sb, string text)
    {
        if (text.Length > MaxOutput - sb.Length)
            throw new DisRaiseException("out of memory: main");
        sb.Append(text);
    }

    private static void AppendText(StringBuilder sb, char[] buffer, int offset, int count)
    {
        if (count > MaxOutput - sb.Length)
            throw new DisRaiseException("out of memory: main");
        sb.Append(buffer, offset, count);
    }
}
