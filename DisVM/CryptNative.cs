using System.Security.Cryptography;

namespace DisVM;

/// <summary>
/// The digest, HMAC, RC4, AES and DES half of <c>$Crypt</c> (module/crypt.m).
/// The public-key half is not bound yet; those calls return nil.
/// </summary>
public static class CryptNative
{
    private const int DigestSig = 0x07656377;
    private const int HmacSig = unchecked((int)0xec9ac159);
    private const int Rc4SetupSig = 0x6fa90725;
    private const int Rc4Sig = unchecked((int)0xd051c505);
    private const int Rc4SkipSig = 0x3643caf7;
    private const int SetupSig = 0x44452583;
    private const int CbcSig = 0x0ac616ba;
    private const int CopySig = unchecked((int)0x491fbd11);

    public static DisNativeModule Create()
    {
        var crypt = new DisNativeModule("$Crypt");
        AddExports(crypt);
        return crypt;
    }

    public static void AddExports(DisNativeModule crypt)
    {
        Digest(crypt, "sha1", "SHA1");
        Digest(crypt, "sha224", "SHA224");
        Digest(crypt, "sha256", "SHA256");
        Digest(crypt, "sha384", "SHA384");
        Digest(crypt, "sha512", "SHA512");
        Digest(crypt, "md5", "MD5");
        Digest(crypt, "md4", "MD4");

        crypt.Export("hmac_sha1", HmacSig, (vm, f) => Hmac(vm, f, "SHA1"));
        crypt.Export("hmac_md5", HmacSig, (vm, f) => Hmac(vm, f, "MD5"));
        crypt.Export("DigestState.copy", CopySig, CopyDigest);
        crypt.Export("rc4setup", Rc4SetupSig, Rc4Setup);
        crypt.Export("rc4", Rc4Sig, Rc4);
        crypt.Export("rc4skip", Rc4SkipSig, Rc4Skip);
        crypt.Export("rc4back", Rc4SkipSig, Rc4Back);
        crypt.Export("aessetup", SetupSig, (vm, f) => Setup(vm, f, BlockCipher.Aes));
        crypt.Export("aescbc", CbcSig, (vm, f) => Cbc(vm, f, BlockCipher.Aes, cbc: true));
        crypt.Export("dessetup", SetupSig, (vm, f) => Setup(vm, f, BlockCipher.Des));
        crypt.Export("desecb", CbcSig, (vm, f) => Cbc(vm, f, BlockCipher.Des, cbc: false));
        crypt.Export("descbc", CbcSig, (vm, f) => Cbc(vm, f, BlockCipher.Des, cbc: true));
    }

    private static void Digest(DisNativeModule crypt, string name, string algorithm)
        => crypt.Export(name, DigestSig, (vm, f) =>
        {
            byte[] data = ArgBytes(vm, f, 0);
            int n = vm.ReadArgWord(f, 1);
            // Stryker disable once Equality : slicing at n == Length keeps the same bytes
            if (n < data.Length)
                data = data[..Math.Max(n, 0)];

            var state = vm.ReadArgRef(f, 3) is DisOpaque { Value: DigestState prior }
                ? prior
                : new DigestState(algorithm, []);

            state = state with { Buffer = [.. state.Buffer, .. data] };
            int digestHandle = vm.ReadArgRef(f, 2) is DisArray digestArray ? digestArray.Handle : -1;
            if (digestHandle < 0)
            {
                vm.SetReturnHandle(f, vm.Heap.NewOpaque(state).Handle);
                return;
            }

            byte[] result = state.Compute();
            if (vm.Heap.Resolve(digestHandle) is DisArray output)
                Array.Copy(result, 0, output.Data, output.Offset, Math.Min(result.Length, output.Length));
            vm.SetReturnHandle(f, -1);
        });

    private static void Hmac(DisVm vm, DisFrame f, string algorithm)
    {
        byte[] data = ArgBytes(vm, f, 0);
        int n = vm.ReadArgWord(f, 1);
        // Stryker disable once Equality : slicing at n == Length keeps the same bytes
        if (n < data.Length)
            data = data[..Math.Max(n, 0)];
        byte[] key = ArgBytes(vm, f, 2);

        var state = vm.ReadArgRef(f, 4) is DisOpaque { Value: DigestState prior }
            ? prior
            : new DigestState(algorithm, key) { Hmac = true };
        state = state with { Buffer = [.. state.Buffer, .. data] };

        if (vm.ReadArgRef(f, 3) is not DisArray output)
        {
            vm.SetReturnHandle(f, vm.Heap.NewOpaque(state).Handle);
            return;
        }

        byte[] result = state.Compute();
        Array.Copy(result, 0, output.Data, output.Offset, Math.Min(result.Length, output.Length));
        vm.SetReturnHandle(f, -1);
    }

    private static void CopyDigest(DisVm vm, DisFrame f)
    {
        if (vm.ReadArgRef(f, 0) is DisOpaque { Value: DigestState state })
            vm.SetReturnHandle(f, vm.Heap.NewOpaque(state).Handle);
        else
            vm.SetReturnHandle(f, -1);
    }

    private static void Rc4Setup(DisVm vm, DisFrame f)
    {
        byte[] seed = ArgBytes(vm, f, 0);
        var state = new Rc4State();
        state.Setup(seed);
        vm.SetReturnHandle(f, vm.Heap.NewOpaque(state).Handle);
    }

    private static void Rc4(DisVm vm, DisFrame f)
    {
        if (vm.ReadArgRef(f, 0) is not DisOpaque { Value: Rc4State state })
            return;
        if (vm.ReadArgRef(f, 1) is not DisArray buffer)
            return;
        int n = vm.ReadArgWord(f, 2);
        n = Math.Clamp(n, 0, buffer.Length);
        state.Apply(buffer.Data.AsSpan(buffer.Offset, n));
    }

    private static void Rc4Skip(DisVm vm, DisFrame f)
    {
        if (vm.ReadArgRef(f, 0) is DisOpaque { Value: Rc4State state })
            state.Skip(vm.ReadArgWord(f, 1));
    }

    private static void Rc4Back(DisVm vm, DisFrame f)
    {
        if (vm.ReadArgRef(f, 0) is DisOpaque { Value: Rc4State state })
            state.Back(vm.ReadArgWord(f, 1));
    }

    private enum BlockCipher
    {
        Aes,
        Des,
    }

    private static void Setup(DisVm vm, DisFrame f, BlockCipher which)
    {
        byte[] key = ArgBytes(vm, f, 0);
        byte[] ivec = ArgBytes(vm, f, 1);
        int block = which == BlockCipher.Aes ? 16 : 8;
        if (ivec.Length < block)
            ivec = new byte[block];
        else
            ivec = ivec[..block];

        var state = new CipherState { Which = which, Key = key, Iv = ivec };
        vm.SetReturnHandle(f, vm.Heap.NewOpaque(state).Handle);
    }

    private static void Cbc(DisVm vm, DisFrame f, BlockCipher which, bool cbc)
    {
        if (vm.ReadArgRef(f, 0) is not DisOpaque { Value: CipherState state })
            return;
        if (vm.ReadArgRef(f, 1) is not DisArray buffer)
            return;
        int n = vm.ReadArgWord(f, 2);
        int direction = vm.ReadArgWord(f, 3);
        int block = which == BlockCipher.Aes ? 16 : 8;
        n = Math.Clamp(n, 0, buffer.Length) & ~(block - 1);
        if (n == 0)
            return;

        byte[] input = buffer.Data.AsSpan(buffer.Offset, n).ToArray();
        using SymmetricAlgorithm alg = which == BlockCipher.Aes ? Aes.Create() : DES.Create();
        alg.Mode = cbc ? CipherMode.CBC : CipherMode.ECB;
        alg.Padding = PaddingMode.None;
        alg.Key = state.Key;
        if (cbc)
            alg.IV = state.Iv;
        using ICryptoTransform transform = direction == 0
            ? alg.CreateEncryptor()
            : alg.CreateDecryptor();
        byte[] output = transform.TransformFinalBlock(input, 0, n);
        Array.Copy(output, 0, buffer.Data, buffer.Offset, n);
        if (cbc && direction != 0)
        {
            // .NET keeps the IV fixed; 9front's CBC carries the last ciphertext
            // block forward.  Keep the caller's IV in step for the next call.
            Buffer.BlockCopy(input, n - block, state.Iv, 0, block);
        }
        else if (cbc)
        {
            Buffer.BlockCopy(output, n - block, state.Iv, 0, block);
        }
    }

    private static byte[] ArgBytes(DisVm vm, DisFrame f, int index)
        => vm.ReadArgRef(f, index) is DisArray a ? a.Data.AsSpan(a.Offset, a.Length).ToArray() : [];

    private sealed record DigestState(string Algorithm, byte[] Key)
    {
        public bool Hmac { get; init; }

        public byte[] Buffer { get; init; } = [];

        public byte[] Compute()
        {
            byte[] digest = Hmac
                ? HMAC(Algorithm, Key, Buffer)
                : HASH(Algorithm, Buffer);
            return digest;
        }

        private static byte[] HASH(string algorithm, byte[] data) => algorithm switch
        {
            "SHA1" => SHA1.HashData(data),
            "SHA224" => SHA256.HashData(data)[..28],
            "SHA256" => SHA256.HashData(data),
            "SHA384" => SHA384.HashData(data),
            "SHA512" => SHA512.HashData(data),
            "MD5" => MD5.HashData(data),
            "MD4" => Md4(data),
            _ => [],
        };

        private static byte[] HMAC(string algorithm, byte[] key, byte[] data) => algorithm switch
        {
            "SHA1" => HMACSHA1.HashData(key, data),
            "MD5" => HMACMD5.HashData(key, data),
            _ => [],
        };
    }

    private sealed class Rc4State
    {
        private readonly byte[] _s = new byte[256];
        private int _i;
        private int _j;

        public void Setup(byte[] seed)
        {
            for (int i = 0; i < 256; i++)
                _s[i] = (byte)i;
            int j = 0;
            for (int i = 0; i < 256; i++)
            {
                j = (j + _s[i] + (seed.Length == 0 ? 0 : seed[i % seed.Length])) & 255;
                (_s[i], _s[j]) = (_s[j], _s[i]);
            }

            _i = 0;
            _j = 0;
        }

        public void Apply(Span<byte> data)
        {
            for (int k = 0; k < data.Length; k++)
            {
                _i = (_i + 1) & 255;
                byte t = _s[_i];
                _j = (_j + t) & 255;
                _s[_i] = _s[_j];
                _s[_j] = t;
                data[k] ^= _s[(_s[_i] + _s[_j]) & 255];
            }
        }

        public void Skip(int n)
        {
            for (int k = 0; k < n; k++)
            {
                _i = (_i + 1) & 255;
                byte t = _s[_i];
                _j = (_j + t) & 255;
                (_s[_i], _s[_j]) = (_s[_j], _s[_i]);
            }
        }

        public void Back(int n)
        {
            for (int k = 0; k < n; k++)
            {
                byte ty = _s[_i];
                byte tx = _s[_j];
                _s[_j] = ty;
                _s[_i] = tx;
                _j = (_j - tx) & 255;
                _i = (_i - 1) & 255;
            }
        }
    }

    private sealed class CipherState
    {
        public required BlockCipher Which { get; init; }
        public required byte[] Key { get; init; }
        public required byte[] Iv { get; init; }
    }

    // RFC 1320 MD4; .NET does not ship it.
    private static byte[] Md4(byte[] data)
    {
        uint a = 0x67452301, b = 0xefcdab89, c = 0x98badcfe, d = 0x10325476;
        int n = data.Length;
        int padded = ((n + 8) / 64 + 1) * 64;
        var block = new byte[padded];
        Array.Copy(data, block, n);
        block[n] = 0x80;
        ulong bits = (ulong)n * 8;
        for (int i = 0; i < 8; i++)
            // Stryker disable once Bitwise : bits is ulong, so >> is already a logical shift
            block[padded - 8 + i] = (byte)(bits >> (8 * i));

        uint[] x = new uint[16];
        for (int off = 0; off < padded; off += 64)
        {
            for (int i = 0; i < 16; i++)
                x[i] = BitConverter.ToUInt32(block, off + i * 4);
            uint aa = a, bb = b, cc = c, dd = d;
            int[] shift1 = [3, 7, 11, 19];
            for (int i = 0; i < 16; i++)
            {
                uint f = (b & c) | (~b & d);
                a = Rotate(a + f + x[i], shift1[i & 3]);
                (a, b, c, d) = (d, a, b, c);
            }

            int[] order1 = [0, 4, 8, 12, 1, 5, 9, 13, 2, 6, 10, 14, 3, 7, 11, 15];
            int[] shift2 = [3, 5, 9, 13];
            for (int i = 0; i < 16; i++)
            {
                uint f = (b & c) | (b & d) | (c & d);
                a = Rotate(a + f + x[order1[i]] + 0x5a827999, shift2[i & 3]);
                (a, b, c, d) = (d, a, b, c);
            }

            int[] order2 = [0, 8, 4, 12, 2, 10, 6, 14, 1, 9, 5, 13, 3, 11, 7, 15];
            int[] shift3 = [3, 9, 11, 15];
            for (int i = 0; i < 16; i++)
            {
                uint f = b ^ c ^ d;
                a = Rotate(a + f + x[order2[i]] + 0x6ed9eba1, shift3[i & 3]);
                (a, b, c, d) = (d, a, b, c);
            }

            a += aa;
            b += bb;
            c += cc;
            d += dd;
        }

        var result = new byte[16];
        BitConverter.TryWriteBytes(result.AsSpan(0), a);
        BitConverter.TryWriteBytes(result.AsSpan(4), b);
        BitConverter.TryWriteBytes(result.AsSpan(8), c);
        BitConverter.TryWriteBytes(result.AsSpan(12), d);
        return result;
    }

    // Stryker disable once Bitwise : value is uint, so >> is already a logical shift
    private static uint Rotate(uint value, int count) => (value << count) | (value >> (32 - count));
}
