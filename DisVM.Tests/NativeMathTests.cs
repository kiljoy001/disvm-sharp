using System.Buffers.Binary;
using System.Globalization;
using DisVM;

namespace DisVM.Tests;

public sealed class NativeMathTests
{
    private static string FixtureRoot => Path.Combine(AppContext.BaseDirectory, "fixtures", "sys");

    private static string Bits(double x) =>
        ((ulong)BitConverter.DoubleToInt64Bits(x)).ToString("x", CultureInfo.InvariantCulture);

    private static double Erf(double x)
    {
        double t = 1 / (1 + 0.3275911 * Math.Abs(x));
        double y = 1 - (((((1.061405429 * t - 1.453152027) * t) + 1.421413741) * t - 0.284496736) * t + 0.254829592) * t * Math.Exp(-x * x);
        return Math.CopySign(y, x);
    }

    private static double NextAfter(double x, double y)
    {
        if (double.IsNaN(x) || double.IsNaN(y)) return x + y;
        if (x == y) return y;
        long bits = BitConverter.DoubleToInt64Bits(x);
        if ((y > x) == (x >= 0)) bits++;
        else bits--;
        return BitConverter.Int64BitsToDouble(bits);
    }

    private static List<string> Expected()
    {
        var lines = new List<string>();
        void P(string name, double x) => lines.Add($"{name} {Bits(x)}");
        void I(string name, int x) => lines.Add($"{name} {x.ToString(CultureInfo.InvariantCulture)}");

        P("sin", Math.Sin(0.5));
        P("cos", Math.Cos(-1.25));
        P("tan", Math.Tan(0.75));
        P("asin", Math.Asin(0.5));
        P("acos", Math.Acos(-0.25));
        P("atan", Math.Atan(2.0));
        P("sinh", Math.Sinh(1.5));
        P("cosh", Math.Cosh(-0.5));
        P("tanh", Math.Tanh(0.75));
        P("asinh", Math.Asinh(-2.0));
        P("acosh", Math.Acosh(2.5));
        P("atanh", Math.Atanh(0.25));
        P("exp", Math.Exp(1.25));
        P("expm1", Math.Exp(0.125) - 1);
        P("log", Math.Log(7.5));
        P("log10", Math.Log10(1000.0));
        P("log1p", Math.Log(1 + 0.125));
        P("sqrt", Math.Sqrt(2.0));
        P("cbrt", Math.Cbrt(27.0));
        P("ceil", Math.Ceiling(-1.25));
        P("floor", Math.Floor(-1.25));
        P("fabs", Math.Abs(-3.5));
        P("rint1", Math.Round(2.5));
        P("rint2", Math.Round(3.5));
        P("erf", Erf(0.75));
        P("erfneg", Erf(-0.75));
        P("erfc", 1 - Erf(0.75));
        P("atan2", Math.Atan2(3.0, -2.0));
        P("pow", Math.Pow(2.0, 10.0));
        P("fmod", -7.5 % 2.0);
        P("remainder", 7.5 - Math.Round(7.5 / 2.0) * 2.0);
        P("hypot", Math.Sqrt(3.0 * 3.0 + 4.0 * 4.0));
        P("copysign", Math.CopySign(2.0, -0.0));
        P("fdim", Math.Max(1.5 - 3.0, 0));
        P("fdim2", Math.Max(3.0 - 1.5, 0));
        P("fmin", Math.Min(-2.0, 1.0));
        P("fmax", Math.Max(-2.0, 1.0));
        P("nextafter1", NextAfter(2.0, 3.0));
        P("nextafter2", NextAfter(2.0, 1.0));
        P("nextafter3", NextAfter(-2.0, 3.0));
        P("nextafter4", NextAfter(2.0, 2.0));
        P("nextafter5", NextAfter(0.0, 1.0));

        I("finite", 1);
        I("finite2", 0);
        I("isnan", 0);
        I("isnan2", 1);
        I("ilogb", Math.ILogB(12.0));
        P("pow10", Math.Pow(10, 3));
        P("scalbn", Math.ScaleB(1.5, 4));
        P("bits32real", BitConverter.Int32BitsToSingle(0x3f800000));
        P("bits64real", BitConverter.Int64BitsToDouble(0x3ff0000000000000));
        I("realbits32", BitConverter.SingleToInt32Bits((float)2.5));
        lines.Add($"realbits64 {((ulong)BitConverter.DoubleToInt64Bits(2.5)).ToString("x")}");

        P("dot", 1.0 * 2.0 + -2.0 * 4.0 + 3.0 * -1.0);
        P("norm1", Math.Abs(1.0) + Math.Abs(-2.0) + Math.Abs(3.0));
        P("norm2", Math.Sqrt(1.0 * 1.0 + 4.0 + 9.0));
        I("iamax", 2);

        var b8 = new byte[16];
        BinaryPrimitives.WriteDoubleBigEndian(b8.AsSpan(0, 8), 1.5);
        BinaryPrimitives.WriteDoubleBigEndian(b8.AsSpan(8, 8), -2.25);
        foreach (byte b in b8) lines.Add($"export_real {b}");
        P("import_real0", BitConverter.Int64BitsToDouble(0x3f80000000000000));
        P("import_real1", 0.0);

        var b4 = new byte[8];
        BinaryPrimitives.WriteSingleBigEndian(b4.AsSpan(0, 4), 1.5f);
        BinaryPrimitives.WriteSingleBigEndian(b4.AsSpan(4, 4), -2.25f);
        foreach (byte b in b4) lines.Add($"export_real32 {b}");
        P("import_real32_0", BitConverter.Int32BitsToSingle(0x3f800000));
        P("import_real32_1", 0.0);

        BinaryPrimitives.WriteInt32BigEndian(b4.AsSpan(0, 4), 0x01020304);
        BinaryPrimitives.WriteInt32BigEndian(b4.AsSpan(4, 4), -5);
        foreach (byte b in b4) lines.Add($"export_int {b}");
        I("import_int0", BinaryPrimitives.ReadInt32BigEndian(new byte[] { 0xff, 0xff, 0xff, 0xfe }));
        I("import_int1", 9);
        I("iamaxsmall", 1);
        I("iamaxtie", 0);
        P("dotmin", 1.0 * 1.0 + -2.0 * 2.0);
        I("iamaxnil", 0);
        P("norm1nil", 0);
        P("norm2nil", 0);
        P("dotnil", 0);
        I("nextnanx", 1);
        I("nextnany", 1);
        P("nextzero", NextAfter(0.0, 1.0));
        P("nextnegup", NextAfter(-2.0, 3.0));
        P("nextnegdown", NextAfter(-2.0, -3.0));
        P("nextposdown", NextAfter(2.0, 1.0));
        lines.Add("badargs invalid math argument");
        lines.Add("badargs2 invalid math argument");
        lines.Add("mathfull-ok");
        return lines;
    }

    [Theory]
    [InlineData(WordSize.Bits32, "mathfull32.dis")]
    [InlineData(WordSize.Bits64, "mathfull64.dis")]
    public void Math_native_functions_match_the_managed_reference(WordSize ws, string fixture)
    {
        var output = new StringWriter();
        var vm = new DisVm(ws, output);
        vm.RegisterNativeModule(SysNative.Create(output, Path.GetTempPath()));
        vm.RegisterNativeModule(MathNative.Create());
        var result = vm.Run(DisModule.Load(Path.Combine(FixtureRoot, fixture), ws), 1_000_000, ["mathfull"]);
        Assert.True(result.ExitCode == 0, result.ExitMessage + output.ToString());
        var actual = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var expected = Expected();
        Assert.Equal(expected.Count, actual.Length);
        for (int i = 0; i < expected.Count; i++)
            Assert.Equal(expected[i], actual[i]);
    }
}
