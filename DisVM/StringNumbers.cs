using System.Globalization;

namespace DisVM;

// The numbers at the start of a string, as libinterp's cvtcw, cvtcl and cvtcf read them with
// strtol, strtoll and strtod: leading white space and a sign are skipped, the longest run of
// digits that follows is the number, and a string that starts with none is 0. Past its range a
// number saturates, as strtol's overflow does, or wraps, as lib9's strtoll does, which 32-bit
// emu's big conversion uses; strtod reads no names such as inf.
internal static class StringNumbers
{
    public static long Integer(string s, long min, long max, bool wrap = false)
    {
        int at = Blanks(s, 0);
        bool negative = false;
        if (at < s.Length && s[at] is '-' or '+')
            negative = s[at++] == '-';

        // strtol accumulates the magnitude and negates it last, saturating on overflow.
        ulong limit = negative ? (ulong)-(min + 1) + 1 : (ulong)max;
        ulong n = 0;
        bool over = false;
        if (wrap)
        {
            long w = 0;
            for (; at < s.Length && s[at] is >= '0' and <= '9'; at++)
                w = unchecked((w * 10) + (s[at] - '0'));
            return negative ? unchecked(-w) : w;
        }

        for (; at < s.Length && s[at] is >= '0' and <= '9'; at++)
        {
            ulong next = (n * 10) + (ulong)(s[at] - '0');
            if (n > (ulong.MaxValue - 9) / 10 || next > limit)
                over = true;
            else
                n = next;
        }

        if (over)
            return negative ? min : max;
        return negative ? (long)(0 - n) : (long)n;
    }

    public static double Real(string s)
    {
        int start = Blanks(s, 0);
        int at = start;
        if (at < s.Length && s[at] is '-' or '+')
            at++;

        int digits = at;
        while (at < s.Length && char.IsAsciiDigit(s[at]))
            at++;
        if (at < s.Length && s[at] == '.')
        {
            at++;
            while (at < s.Length && char.IsAsciiDigit(s[at]))
                at++;
        }

        // A mantissa needs a digit; "." alone, or a sign alone, is no number.
        if (!s.AsSpan(digits, at - digits).ContainsAnyInRange('0', '9'))
            return 0;

        if (at < s.Length && s[at] is 'e' or 'E')
        {
            int e = at + 1;
            if (e < s.Length && s[e] is '-' or '+')
                e++;
            if (e < s.Length && char.IsAsciiDigit(s[e]))
            {
                while (e < s.Length && char.IsAsciiDigit(s[e]))
                    e++;
                at = e;
            }
        }

        return double.Parse(s.AsSpan(start, at - start), NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    private static int Blanks(string s, int at)
    {
        while (at < s.Length && s[at] is ' ' or '\t' or '\n' or '\f' or '\r' or '\v')
            at++;
        return at;
    }
}
