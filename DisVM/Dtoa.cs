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
        // Stryker disable once Bitwise : bits is ulong, so >> is already a logical shift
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
        int k = DecimalExponent(m, e2);
        return Rounded(m, e2, sign, ndigits - 1 - k);
    }

    // dtoa.c mode 0: the shortest digits that read back as the same double. .NET's "R"
    // gives those digits; split them into ecvt form without using "E16"-style output.
    private static (string Digits, int Decpt, bool Sign) Shortest(double a, bool sign)
    {
        // Stryker disable once String : "" is .NET's general format, also shortest round-trip
        string text = a.ToString("R", CultureInfo.InvariantCulture);
        int epos = text.IndexOfAny(['E', 'e']);
        int exp10 = 0;
        string mant = text;
        // Stryker disable once Equality : "R" never begins with an exponent marker
        if (epos >= 0)
        {
            exp10 = int.Parse(text[(epos + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            mant = text[..epos];
        }

        int dot = mant.IndexOf('.');
        // Stryker disable once Equality : shortest text has a digit before '.', so dot != 0
        int before = dot >= 0 ? dot : mant.Length;
        // Stryker disable once Equality : shortest text has a digit before '.', so dot != 0
        string digits = dot >= 0 ? mant.Remove(dot, 1) : mant;
        int decpt = before + exp10;

        int lead = 0;
        // Stryker disable once Equality, Arithmetic : the scan stops on the last digit or first nonzero
        while (lead < digits.Length - 1 && digits[lead] == '0')
            lead++;
        digits = digits[lead..];
        decpt -= lead;

        int end = digits.Length;
        // Stryker disable once Equality : a nonzero digit stops the scan when end == 1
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
        // Stryker disable once Equality : scale == 0 makes both branches the same exact value
        if (scale >= 0)
        {
            num *= BigInteger.Pow(5, scale);
            int e = e2 + scale;
            // Stryker disable once Equality : shifting by zero is the same in either branch
            if (e >= 0)
                num <<= e;
            else
                den <<= -e;
        }
        else
        {
            den *= BigInteger.Pow(5, -scale);
            int e = e2 + scale;
            // Stryker disable once Equality : shifting by zero is the same in either branch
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
        // Stryker disable once Equality : a nonzero digit stops the scan when end == 1
        while (end > 1 && full[end - 1] == '0')
            end--;
        return (full[..end], decpt, sign);
    }

    // floor(log10(value)): binary search over the decimal exponent, comparing the exact
    // binary value with powers of ten (dtoa.c needs that floor to place the digits).
    private static int DecimalExponent(ulong m, int e2)
    {
        int lo = -324, hi = 309; // 10^-324 < 2^-1074 and 10^309 > double.MaxValue
        while (lo < hi)
        {
            int mid = lo + (hi - lo + 1) / 2;
            // Stryker disable once Equality : equality means value is 10^mid, and an off-by-one k
            // still yields digits "1" with the same decpt after trailing-zero suppression
            if (ComparePowerOfTen(m, e2, mid) >= 0)
                lo = mid;
            else
                hi = mid - 1;
        }
        return lo;
    }

    private static int ComparePowerOfTen(ulong m, int e2, int k)
    {
        BigInteger vnum = m, vden = BigInteger.One;
        // Stryker disable once Equality : e2 == 0 shifts by zero either way
        if (e2 >= 0)
            vnum <<= e2;
        else
            vden <<= -e2;

        BigInteger pnum = BigInteger.One, pden = BigInteger.One;
        // Stryker disable once Equality : k == 0 uses 10^0 == 1 either way
        if (k >= 0)
            pnum = BigInteger.Pow(10, k);
        else
            pden = BigInteger.Pow(10, -k);

        return (vnum * pden).CompareTo(pnum * vden);
    }
}
