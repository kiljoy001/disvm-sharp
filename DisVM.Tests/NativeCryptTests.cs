using System.Security.Cryptography;
using System.Text;
using DisVM;

namespace DisVM.Tests;

public sealed class NativeCryptTests
{
    private static string FixtureRoot => Path.Combine(AppContext.BaseDirectory, "fixtures", "sys");

    private static string Hex(byte[] b) => Convert.ToHexString(b).ToLowerInvariant();
    private static string Line(string name, byte[] b) => name + " " + Hex(b);

    private sealed class Rc4
    {
        private readonly byte[] _s = new byte[256];
        private int _i, _j;
        public Rc4(byte[] seed)
        {
            for (int i = 0; i < 256; i++) _s[i] = (byte)i;
            int j = 0;
            for (int i = 0; i < 256; i++)
            {
                j = (j + _s[i] + (seed.Length == 0 ? 0 : seed[i % seed.Length])) & 255;
                (_s[i], _s[j]) = (_s[j], _s[i]);
            }
        }
        private void Step()
        {
            _i = (_i + 1) & 255;
            byte t = _s[_i];
            _j = (_j + t) & 255;
            _s[_i] = _s[_j];
            _s[_j] = t;
        }
        public void Skip(int n) { for (int k = 0; k < n; k++) Step(); }
        public byte[] Apply(byte[] data)
        {
            var result = (byte[])data.Clone();
            for (int k = 0; k < result.Length; k++)
            {
                Step();
                result[k] ^= _s[(_s[_i] + _s[_j]) & 255];
            }
            return result;
        }
    }

    private static byte[] Cipher(byte[] key, byte[] iv, bool aes, bool cbc, byte[] data, bool encrypt)
    {
        using SymmetricAlgorithm alg = aes ? Aes.Create() : DES.Create();
        alg.Mode = cbc ? CipherMode.CBC : CipherMode.ECB;
        alg.Padding = PaddingMode.None;
        alg.Key = key;
        if (cbc) alg.IV = iv;
        using var tr = encrypt ? alg.CreateEncryptor() : alg.CreateDecryptor();
        return tr.TransformFinalBlock(data, 0, data.Length);
    }

    private static byte[] CipherSized(byte[] key, byte[] iv, bool aes, bool cbc, byte[] data, bool encrypt, int size)
    {
        int block = aes ? 16 : 8;
        var paddedIv = new byte[block];
        if (iv.Length >= block) Array.Copy(iv, paddedIv, block);
        var result = (byte[])data.Clone();
        var curIv = paddedIv;
        for (int off = 0; off < size; off += block)
        {
            var blockIn = new byte[block];
            Array.Copy(result, off, blockIn, 0, block);
            var blockOut = Cipher(key, curIv, aes, cbc, blockIn, encrypt);
            Array.Copy(blockOut, 0, result, off, block);
            if (cbc)
                curIv = encrypt ? blockOut : blockIn;
        }
        return result;
    }

    private static byte[] Pattern(int n) => Enumerable.Range(0, n).Select(i => (byte)((i * 37 + 11) & 255)).ToArray();

    private static readonly uint[] Md4Shift1 = { 3, 7, 11, 19 };
    private static readonly uint[] Md4Shift2 = { 3, 5, 9, 13 };
    private static readonly uint[] Md4Shift3 = { 3, 9, 11, 15 };
    private static readonly int[] Md4Order1 = { 0, 4, 8, 12, 1, 5, 9, 13, 2, 6, 10, 14, 3, 7, 11, 15 };
    private static readonly int[] Md4Order2 = { 0, 8, 4, 12, 2, 10, 6, 14, 1, 9, 5, 13, 3, 11, 7, 15 };
    private static uint Rol(uint v, int n) => (v << n) | (v >> (32 - n));

    private static byte[] Md4(byte[] data)
    {
        int padded = ((data.Length + 8) / 64 + 1) * 64;
        var block = new byte[padded];
        Array.Copy(data, block, data.Length);
        block[data.Length] = 0x80;
        ulong bits = (ulong)data.Length * 8;
        for (int i = 0; i < 8; i++) block[padded - 8 + i] = (byte)(bits >> (8 * i));
        uint a = 0x67452301, b = 0xefcdab89, c = 0x98badcfe, d = 0x10325476;
        var x = new uint[16];
        for (int off = 0; off < padded; off += 64)
        {
            for (int i = 0; i < 16; i++) x[i] = BitConverter.ToUInt32(block, off + i * 4);
            uint aa = a, bb = b, cc = c, dd = d;
            for (int i = 0; i < 16; i++)
            {
                uint f = (b & c) | (~b & d);
                a = Rol(a + f + x[i], (int)Md4Shift1[i & 3]);
                (a, b, c, d) = (d, a, b, c);
            }
            for (int i = 0; i < 16; i++)
            {
                uint f = (b & c) | (b & d) | (c & d);
                a = Rol(a + f + x[Md4Order1[i]] + 0x5a827999, (int)Md4Shift2[i & 3]);
                (a, b, c, d) = (d, a, b, c);
            }
            for (int i = 0; i < 16; i++)
            {
                uint f = b ^ c ^ d;
                a = Rol(a + f + x[Md4Order2[i]] + 0x6ed9eba1, (int)Md4Shift3[i & 3]);
                (a, b, c, d) = (d, a, b, c);
            }
            a += aa; b += bb; c += cc; d += dd;
        }
        var result = new byte[16];
        BitConverter.TryWriteBytes(result.AsSpan(0), a);
        BitConverter.TryWriteBytes(result.AsSpan(4), b);
        BitConverter.TryWriteBytes(result.AsSpan(8), c);
        BitConverter.TryWriteBytes(result.AsSpan(12), d);
        return result;
    }

    private static List<string> Expected()
    {
        var lines = new List<string>();
        byte[] abc = Encoding.UTF8.GetBytes("abc");
        byte[] fox = Encoding.UTF8.GetBytes("The quick brown fox jumps over the lazy dog");
        byte[] key = Encoding.UTF8.GetBytes("key");
        byte[] Empty() => Array.Empty<byte>();
        byte[] Cat(params byte[][] parts) => parts.SelectMany(x => x).ToArray();

        lines.Add("sha1state 1");
        lines.Add(Line("sha1", SHA1.HashData(fox)));
        lines.Add(Line("sha224", SHA256.HashData(fox)[..28]));
        lines.Add(Line("sha256", SHA256.HashData(fox)));
        lines.Add(Line("sha384", SHA384.HashData(fox)));
        lines.Add(Line("sha512", SHA512.HashData(fox)));
        lines.Add(Line("md5", MD5.HashData(fox)));
        lines.Add(Line("md4", Md4(fox)));
        lines.Add("incstate 1");
        lines.Add("incdone 1");
        lines.Add(Line("incsha1", SHA1.HashData(Cat(abc, fox))));
        lines.Add("copystate 1");
        lines.Add(Line("copysha1", SHA1.HashData(Cat(abc, abc))));
        lines.Add(Line("sha1_5", SHA1.HashData(fox[..5])));
        lines.Add(Line("sha1_neg", SHA1.HashData(Empty())));
        lines.Add(Line("sha1_over", SHA1.HashData(abc)));
        lines.Add(Line("sha256_short", SHA256.HashData(fox)[..4]));
        lines.Add("hmacsha1state 1");
        lines.Add(Line("hmacsha1", HMACSHA1.HashData(key, fox)));
        lines.Add("hmacincstate 1");
        lines.Add("hmacincdone 1");
        lines.Add(Line("hmacsha1inc", HMACSHA1.HashData(key, Cat(abc, fox))));
        lines.Add(Line("hmacsha1_4", HMACSHA1.HashData(key, fox[..4])));
        lines.Add(Line("hmacsha1_neg", HMACSHA1.HashData(key, Empty())));
        lines.Add(Line("hmacmd5", HMACMD5.HashData(key, fox)));
        lines.Add(Line("hmacmd5inc", HMACMD5.HashData(key, Cat(abc, fox))));
        byte[] plain = Encoding.UTF8.GetBytes("Plaintext");
        lines.Add(Line("rc4", new Rc4(key).Apply(plain)));
        var skipRc = new Rc4(key); skipRc.Skip(10);
        lines.Add(Line("rc4skipback", skipRc.Apply(plain)));
        lines.Add(Line("rc4neg", plain));
        lines.Add(Line("rc4over", new Rc4(key).Apply(plain)));

        byte[] aesKey = Enumerable.Range(0, 16).Select(i => (byte)i).ToArray();
        byte[] aesIv = Enumerable.Range(1, 16).Select(i => (byte)i).ToArray();
        byte[] aesPt = Enumerable.Range(0, 16).Select(i => (byte)(i * 17)).ToArray();
        lines.Add(Line("aesenc", Cipher(aesKey, aesIv, true, true, aesPt, true)));
        lines.Add(Line("aesdec", aesPt));
        lines.Add(Line("aes_shortiv", Cipher(aesKey, new byte[16], true, true, aesPt, true)));
        lines.Add(Line("aes_longiv", Cipher(aesKey, aesIv, true, true, aesPt, true)));
        byte[] ap1 = Enumerable.Range(0, 16).Select(i => (byte)(i * 17)).ToArray();
        byte[] ap2 = Enumerable.Range(0, 16).Select(i => (byte)(255 - i * 9)).ToArray();
        byte[] c1 = Cipher(aesKey, aesIv, true, true, ap1, true);
        byte[] c2 = Cipher(aesKey, c1, true, true, ap2, true);
        lines.Add(Line("aes_chain1", c1));
        lines.Add(Line("aes_chain2", c2));
        lines.Add(Line("aes_whole", Cat(c1, c2)));
        lines.Add(Line("aes_dechain1", Cat(ap1, c2)));
        lines.Add(Line("aes_dechain2", ap2));
        lines.Add(Line("aes_n0", new byte[32]));
        lines.Add(Line("aes_n5", new byte[32]));
        var n17 = new byte[32];
        Array.Copy(Cipher(aesKey, aesIv, true, true, new byte[16], true), n17, 16);
        lines.Add(Line("aes_n17", n17));

        byte[] desKey = Enumerable.Range(2, 8).Select(i => (byte)i).ToArray();
        byte[] desIv = Enumerable.Range(3, 8).Select(i => (byte)i).ToArray();
        byte[] dpt = Enumerable.Range(0, 8).Select(i => (byte)(i * 21)).ToArray();
        lines.Add(Line("desecb", Cipher(desKey, desIv, false, false, dpt, true)));
        lines.Add(Line("desecb_dec", dpt));
        byte[] dcp = Enumerable.Range(0, 8).Select(i => (byte)(i * 21)).ToArray();
        lines.Add(Line("descbc", Cipher(desKey, desIv, false, true, dcp, true)));
        lines.Add(Line("descbc_dec", dcp));
        lines.Add(Line("des_shortiv", Cipher(desKey, new byte[8], false, true, dpt, true)));
        lines.Add(Line("des_longiv", Cipher(desKey, desIv, false, true, dpt, true)));
        byte[] dp1 = Enumerable.Range(0, 8).Select(i => (byte)(i * 21)).ToArray();
        byte[] dp4 = Enumerable.Range(0, 8).Select(i => (byte)(200 - i * 7)).ToArray();
        byte[] dc1 = Cipher(desKey, desIv, false, true, dp1, true);
        byte[] dc2 = Cipher(desKey, dc1, false, true, dp4, true);
        lines.Add(Line("des_chain1", dc1));
        lines.Add(Line("des_chain2", dc2));
        lines.Add(Line("des_whole", Cat(dc1, dc2)));
        lines.Add(Line("des_dechain1", Cat(dp1, dc2)));
        lines.Add(Line("des_dechain2", dp4));

        foreach (int n in new[] { 0, 1, 55, 56, 62, 63, 64, 65 })
            lines.Add(Line($"md4_{n}", Md4(Pattern(n))));
        lines.Add("cryptfull-ok");
        return lines;
    }

    [Theory]
    [InlineData(WordSize.Bits32, "cryptfull32.dis")]
    [InlineData(WordSize.Bits64, "cryptfull64.dis")]
    public void Crypt_native_functions_match_the_managed_reference(WordSize ws, string fixture)
    {
        var output = new StringWriter();
        var vm = new DisVm(ws, output);
        vm.RegisterNativeModule(SysNative.Create(output, Path.GetTempPath()));
        vm.RegisterNativeModule(CryptNative.Create());
        var result = vm.Run(DisModule.Load(Path.Combine(FixtureRoot, fixture), ws), 2_000_000, ["cryptfull"]);
        Assert.True(result.ExitCode == 0, result.ExitMessage + output.ToString());
        var actual = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var expected = Expected();
        Assert.Equal(expected.Count, actual.Length);
        for (int i = 0; i < expected.Count; i++)
            Assert.Equal(expected[i], actual[i]);
    }
}
