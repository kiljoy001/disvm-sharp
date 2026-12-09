using DisVM;

namespace DisVM.Tests;

// libmath/dtoa.c's contract: digits with no leading or trailing zeros, decpt in ecvt form,
// the sign bit kept for zero and NaN, and modes 2/3 rounded half to even on the exact value.
public class DtoaTests
{
    private static void AssertDtoa(double value, int mode, int ndigits, string digits, int decpt, bool sign)
    {
        var (d, p, s) = Dtoa.Convert(value, mode, ndigits);
        Assert.Equal(digits, d);
        Assert.Equal(decpt, p);
        Assert.Equal(sign, s);
    }

    [Fact]
    public void Mode_3_rounds_zero_places_half_to_even()
    {
        // 0.5 is exactly half way between 0 and 1; 0 is even. 2.5 and 3.5 go to 2 and 4.
        AssertDtoa(0.5, 3, 0, "0", 1, false);
        AssertDtoa(2.5, 3, 0, "2", 1, false);
        AssertDtoa(3.5, 3, 0, "4", 1, false);
    }

    [Fact]
    public void Mode_3_rounds_two_places_half_to_even()
    {
        // 0.125 * 100 is exactly 12.5 (12 even); 0.375 * 100 is exactly 37.5 (38 even).
        AssertDtoa(0.125, 3, 2, "12", 0, false);
        AssertDtoa(0.375, 3, 2, "38", 0, false);
        AssertDtoa(-0.125, 3, 2, "12", 0, true);
    }

    [Fact]
    public void Mode_3_carries_into_a_new_decade()
    {
        // 9.99 * 10 is 99.9, which rounds to 100; trailing zeros are suppressed but decpt is 3.
        AssertDtoa(9.99, 3, 1, "1", 2, false);
    }

    [Fact]
    public void One_significant_digit_of_1e22_is_exact()
    {
        // The double nearest 1e22 is exactly 10^22, so one digit is "1" with decpt 23.
        AssertDtoa(1e22, 2, 1, "1", 23, false);
    }

    [Fact]
    public void Smallest_subnormal_has_five_as_its_shortest_digit()
    {
        // 2^-1074 is about 4.9406564584124654e-324.
        AssertDtoa(5e-324, 2, 1, "5", -323, false);
        AssertDtoa(5e-324, 0, 0, "5", -323, false);
        AssertDtoa(3 * double.Epsilon, 0, 0, "15", -322, false);
    }

    [Fact]
    public void Double_max_value_keeps_seventeen_significant_digits()
    {
        // The exact integer starts 1797693134862315708..., so the 18th digit is 0.
        AssertDtoa(double.MaxValue, 2, 17, "17976931348623157", 309, false);
    }

    [Fact]
    public void One_tenth_at_twenty_places_is_its_exact_binary_expansion()
    {
        // 0.1 as a double is 0.1000000000000000055511151231257827...
        AssertDtoa(0.1, 3, 20, "10000000000000000555", 0, false);
        AssertDtoa(0.1, 3, 1, "1", 0, false);
    }

    [Fact]
    public void Mode_2_clamps_zero_digits_and_handles_power_boundaries()
    {
        AssertDtoa(1e22, 2, 0, "1", 23, false);
        AssertDtoa(1e22, 2, 3, "1", 23, false);
        AssertDtoa(1e22, 3, 0, "1", 23, false);
        AssertDtoa(100, 2, 1, "1", 3, false);
        AssertDtoa(123456789, 2, 9, "123456789", 9, false);
        AssertDtoa(1000, 2, 4, "1", 4, false);
        AssertDtoa(999.9999999999999, 2, 4, "1", 4, false);
        AssertDtoa(0.001, 2, 1, "1", -2, false);
        AssertDtoa(0.0009999, 2, 1, "1", -2, false);
    }

    [Fact]
    public void Shortest_suppresses_trailing_zeros()
    {
        AssertDtoa(100000, 0, 0, "1", 6, false);
        AssertDtoa(1000, 0, 0, "1", 4, false);
        AssertDtoa(0.001, 0, 0, "1", -2, false);
    }

    [Fact]
    public void Every_decimal_power_has_one_significant_digit()
    {
        for (int i = -300; i <= 300; i++)
        {
            double value = Math.Pow(10, i);
            if (value == 0 || double.IsInfinity(value))
                continue;
            var (digits, decpt, sign) = Dtoa.Convert(value, 2, 1);
            Assert.Equal("1", digits);
            Assert.Equal(i + 1, decpt);
            Assert.False(sign);
        }
    }

    [Fact]
    public void Zero_keeps_its_sign_and_has_one_decpt()
    {
        AssertDtoa(0.0, 0, 0, "0", 1, false);
        AssertDtoa(-0.0, 0, 0, "0", 1, true);
        AssertDtoa(-0.0, 3, 6, "0", 1, true);
    }

    [Fact]
    public void Infinity_and_nan_use_decpt_9999_and_keep_their_sign()
    {
        AssertDtoa(double.PositiveInfinity, 0, 0, "Infinity", 9999, false);
        AssertDtoa(double.NegativeInfinity, 2, 6, "Infinity", 9999, true);
        long negative = unchecked((long)0xFFF8000000000000);
        AssertDtoa(BitConverter.Int64BitsToDouble(negative), 3, 2, "NaN", 9999, true);
        long positive = 0x7FF8000000000000;
        AssertDtoa(BitConverter.Int64BitsToDouble(positive), 0, 0, "NaN", 9999, false);
    }
}
