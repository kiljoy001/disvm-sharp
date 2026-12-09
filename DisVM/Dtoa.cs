using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("DisVM.Tests")]

namespace DisVM;

/// <summary>
/// libmath/dtoa.c's contract: (digits, decpt, sign) for a double. Digits have no
/// leading or trailing zeros; value = 0.digits * 10^decpt.
/// </summary>
internal static class Dtoa
{
    public static (string Digits, int Decpt, bool Sign) Convert(double value, int mode, int ndigits)
    {
        bool sign = BitConverter.DoubleToInt64Bits(value) < 0;
        double a = Math.Abs(value);
        ulong bits = (ulong)BitConverter.DoubleToInt64Bits(a);
        int exp = (int)((bits >> 52) & 0x7FF);
        ulong frac = bits & 0x000F_FFFF_FFFF_FFFFUL;

        if (exp == 0x7FF)
            return (frac == 0 ? "Infinity" : "NaN", 9999, sign);
        if (a == 0)
            return ("0", 1, sign);

        ulong m;
        int e2;
        if (exp == 0)
        {
            m = frac;
            e2 = -1074;
        }
        else
        {
            m = (1UL << 52) | frac;
            e2 = exp - 1023 - 52;
        }

        if (mode is 0 or 1)
            return Shortest(a, sign);
        if (mode == 3)
            return Rounded(m, e2, sign, ndigits);

        if (ndigits <= 0)
            ndigits = 1;
        int k = DecimalExponent(m, e2, a);
        return Rounded(m, e2, sign, ndigits - 1 - k);
    }

    // dtoa.c mode 0: the shortest digits that read back as the same double. .NET's "R"
    // gives those digits; split them into ecvt form without using "E16"-style output.
    private static (string Digits, int Decpt, bool Sign) Shortest(double a, bool sign)
    {
        string text = a.ToString("R", CultureInfo.InvariantCulture);
        int epos = text.IndexOfAny(['E', 'e']);
        int exp10 = 0;
        string mant = text;
        if (epos >= 0)
        {
            exp10 = int.Parse(text[(epos + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            mant = text[..epos];
        }

        int dot = mant.IndexOf('.');
        int before = dot >= 0 ? dot : mant.Length;
        string digits = dot >= 0 ? mant.Remove(dot, 1) : mant;
        int decpt = before + exp10;

        int lead = 0;
        while (lead < digits.Length - 1 && digits[lead] == '0')
            lead++;
        digits = digits[lead..];
        decpt -= lead;

        int end = digits.Length;
        while (end > 1 && digits[end - 1] == '0')
            end--;
        return (digits[..end], decpt, sign);
    }

    // dtoa.c mode 2/3: round the exact binary value to an integer times 10^-scale,
    // half to even, then suppress trailing zeros and return ecvt's decpt.
    private static (string Digits, int Decpt, bool Sign) Rounded(ulong m, int e2, bool sign, int scale)
    {
        BigInteger num = m;
        BigInteger den = BigInteger.One;
        if (scale >= 0)
        {
            num *= BigInteger.Pow(5, scale);
            int e = e2 + scale;
            if (e >= 0)
                num <<= e;
            else
                den <<= -e;
        }
        else
        {
            den *= BigInteger.Pow(5, -scale);
            int e = e2 + scale;
            if (e >= 0)
                num <<= e;
            else
                den <<= -e;
        }

        BigInteger q = BigInteger.DivRem(num, den, out BigInteger r);
        int half = (r << 1).CompareTo(den);
        if (half > 0 || (half == 0 && !q.IsEven))
            q++;

        if (q.IsZero)
            return ("0", 1, sign);
        string full = q.ToString(CultureInfo.InvariantCulture);
        int decpt = full.Length - scale;
        int end = full.Length;
        while (end > 1 && full[end - 1] == '0')
            end--;
        return (full[..end], decpt, sign);
    }

    // floor(log10(value)); log10 gives the neighbourhood, the exact comparison fixes it.
    private static int DecimalExponent(ulong m, int e2, double a)
    {
        int k = (int)Math.Floor(Math.Log10(a));
        while (ComparePowerOfTen(m, e2, k) < 0)
            k--;
        while (ComparePowerOfTen(m, e2, k + 1) >= 0)
            k++;
        return k;
    }

    private static int ComparePowerOfTen(ulong m, int e2, int k)
    {
        BigInteger vnum = m, vden = BigInteger.One;
        if (e2 >= 0)
            vnum <<= e2;
        else
            vden <<= -e2;

        BigInteger pnum = BigInteger.One, pden = BigInteger.One;
        if (k >= 0)
            pnum = BigInteger.Pow(10, k);
        else
            pden = BigInteger.Pow(10, -k);

        return (vnum * pden).CompareTo(pnum * vden);
    }
}
