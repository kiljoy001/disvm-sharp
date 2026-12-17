using System.Globalization;
using System.Numerics;
using DisVM;

namespace DisVM.Tests;

public sealed class NativeIpTests
{
    private static string FixtureRoot => Path.Combine(AppContext.BaseDirectory, "fixtures", "sys");

    private static string S(BigInteger v) => v.ToString(CultureInfo.InvariantCulture);

    private static byte[] ToBytes(BigInteger v)
    {
        byte[] b = v.ToByteArray(isUnsigned: true, isBigEndian: true);
        return b.Length == 0 ? new byte[] { 0 } : b;
    }

    private static string BytesLine(string name, byte[] b) =>
        name + string.Concat(b.Select(x => " " + x.ToString(CultureInfo.InvariantCulture)));

    private static List<string> Expected()
    {
        var lines = new List<string>();
        var a = BigInteger.Parse("123456789012345678901234567890", CultureInfo.InvariantCulture);
        var b = new BigInteger(-42);
        var c = new BigInteger(7);
        lines.Add($"a10 {S(a)}");
        lines.Add($"a16 {a.ToString("x", CultureInfo.InvariantCulture)}");
        lines.Add($"a2 {ToBinary(a)}");
        lines.Add($"a8 {ToOctal(a)}");
        lines.Add($"a36 {Radix(a, 36)}");
        lines.Add($"b10 {S(b)}");
        lines.Add($"b16 -2a");
        lines.Add("z16 0");
        lines.Add($"badradix2 {S(a)}");
        lines.Add($"badradix3 {S(a)}");
        lines.Add("parse16 255");
        lines.Add("parse2 11");
        lines.Add("parse36 35");
        lines.Add("parseplus16 31");
        lines.Add("parseneg16 -42");
        lines.Add("parsebad16 0");
        lines.Add("parsenil 0");
        lines.Add("badparse 0");
        lines.Add("badradix 1234");
        lines.Add("int 123 -42");
        lines.Add($"bits {a.GetBitLength()} 0");
        lines.Add($"add {S(a + c)}");
        lines.Add($"sub {S(a - c)}");
        lines.Add($"mul {S(a * b)}");
        lines.Add($"neg {S(-b)}");
        lines.Add($"copy {S(a)}");
        lines.Add("eq 1 0");
        lines.Add($"cmp 0 {a.CompareTo(c)} {c.CompareTo(a)}");
        lines.Add($"div {S(a / c)} {S(a % c)}");
        lines.Add($"mod {S(a % c)}");
        lines.Add($"and {S(a & c)}");
        lines.Add($"ori {S(a | c)}");
        lines.Add($"xor {S(a ^ c)}");
        lines.Add($"not {S(-c - 1)}");
        lines.Add($"shl {S(c << 5)}");
        lines.Add($"shr {S(a >> 7)}");
        lines.Add($"invert {S(ModInverse(c, new BigInteger(11)))}");
        lines.Add("invertbad 1");
        lines.Add($"expmod {S(BigInteger.ModPow(2, 10, 1000))}");
        string b64 = Convert.ToBase64String(ToBytes(a));
        lines.Add($"b64 {b64}");
        lines.Add($"b64z {b64}");
        lines.Add($"b64rt {S(a)}");
        lines.Add(BytesLine("bytes", ToBytes(a)));
        lines.Add(BytesLine("bebytes", ToBytes(a)));
        lines.Add($"bytesrt {S(a)}");
        lines.Add("bytes0 0");
        lines.Add($"addnil {S(a)}");
        lines.Add("b64empty 0");
        lines.Add($"bebytesrt {S(a)}");
        lines.Add("rand0 0");
        lines.Add("randneg 0");
        lines.Add("rand8 1");
        lines.Add("rand17 1");
        lines.Add("randloop1 1");
        lines.Add("randloop4 1");
        lines.Add("randloop9 1");
        lines.Add("rand8not255 1");
        lines.Add("ipfull-ok");
        return lines;

        static string ToBinary(BigInteger v)
        {
            if (v.Sign == 0) return "0";
            var chars = new Stack<char>();
            while (v > 0)
            {
                chars.Push((char)('0' + (int)(v & 1)));
                v >>= 1;
            }
            return new string(chars.ToArray());
        }

        static string Radix(BigInteger v, int radix)
        {
            if (radix == 10) return v.ToString(CultureInfo.InvariantCulture);
            if (v.IsZero) return "0";
            bool neg = v.Sign < 0;
            if (neg) v = -v;
            const string digits = "0123456789abcdefghijklmnopqrstuvwxyz";
            var chars = new List<char>();
            while (v > 0)
            {
                v = BigInteger.DivRem(v, radix, out BigInteger rem);
                chars.Add(digits[(int)rem]);
            }
            if (neg) chars.Add('-');
            chars.Reverse();
            return new string(chars.ToArray());
        }

        static string ToOctal(BigInteger v) => Radix(v, 8);

        static BigInteger ModInverse(BigInteger a, BigInteger m)
        {
            BigInteger t = 0, nextT = 1, r = m, nextR = a % m;
            if (nextR.Sign < 0) nextR += m;
            while (!nextR.IsZero)
            {
                BigInteger q = r / nextR;
                (t, nextT) = (nextT, t - q * nextT);
                (r, nextR) = (nextR, r - q * nextR);
            }
            if (r != BigInteger.One) throw new ArithmeticException();
            return t.Sign < 0 ? t + m : t;
        }
    }

    [Theory]
    [InlineData(WordSize.Bits32, "ipfull32.dis")]
    [InlineData(WordSize.Bits64, "ipfull64.dis")]
    public void Ipoints_native_functions_match_the_managed_reference(WordSize ws, string fixture)
    {
        var output = new StringWriter();
        var vm = new DisVm(ws, output);
        vm.RegisterNativeModule(SysNative.Create(output, Path.GetTempPath()));
        vm.RegisterNativeModule(IPintsNative.Create());
        var result = vm.Run(DisModule.Load(Path.Combine(FixtureRoot, fixture), ws), 2_000_000, ["ipfull"]);
        Assert.True(result.ExitCode == 0, result.ExitMessage + output.ToString());
        var actual = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var expected = Expected();
        Assert.Equal(expected.Count, actual.Length);
        for (int i = 0; i < expected.Count; i++)
            Assert.Equal(expected[i], actual[i]);
    }
}
