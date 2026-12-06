using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace DisVM;

/// <summary>
/// <c>$IPints</c> over System.Numerics.BigInteger.  Limbo's IPint is opaque apart
/// from the dummy C layout field, so a DisOpaque carries the value between calls.
/// </summary>
public static class IPintsNative
{
    public static DisNativeModule Create() => Create("$IPints", keyring: false);

    public static DisNativeModule Create(string name, bool keyring)
    {
        var ip = new DisNativeModule(name);
        AddExports(ip, keyring);
        return ip;
    }

    public static void AddExports(DisNativeModule ip, bool keyring)
    {
        const int Bin = unchecked((int)0xa47c1b24);
        const int Un = unchecked((int)0x491fbd11);
        const int IntArg = unchecked((int)0x95dc8b6d);
        const int IntRet = unchecked((int)0xeb4c9bad);
        const int StrRet = unchecked((int)0xc8e5162d);
        const int Cmp = 0x79774f9e;
        const int Shift = unchecked((int)0xc7b0bc01);
        const int ToStr = unchecked((int)0xf9fdc03d);
        const int FromB64 = unchecked((int)0xa803ee03);

        ip.Export("IPint.inttoip", IntArg, (vm, f) => vm.SetReturnHandle(f, Wrap(vm, new BigInteger(vm.ReadArgWord(f, 0)))));
        ip.Export("IPint.iptoint", IntRet, (vm, f) => vm.SetReturnWord(f, (int)Unwrap(vm, f)));
        ip.Export("IPint.iptob64", FromB64, (vm, f) => vm.SetReturnHandle(f, vm.Heap.NewString(Convert.ToBase64String(ToBytes(Unwrap(vm, f)))).Handle));
        ip.Export("IPint.iptob64z", FromB64, (vm, f) => vm.SetReturnHandle(f, vm.Heap.NewString(Convert.ToBase64String(ToBytes(Unwrap(vm, f)))).Handle));
        ip.Export("IPint.b64toip", FromB64, (vm, f) => vm.SetReturnHandle(f, Wrap(vm, FromBigEndian(Convert.FromBase64String(vm.ReadArgString(f, 0) ?? "")))));
        ip.Export("IPint.iptobytes", StrRet, (vm, f) => vm.SetReturnHandle(f, NewBytes(vm, ToBytes(Unwrap(vm, f)))));
        ip.Export("IPint.iptobebytes", StrRet, (vm, f) => vm.SetReturnHandle(f, NewBytes(vm, ToBytes(Unwrap(vm, f)))));
        ip.Export("IPint.bytestoip", StrRet, (vm, f) => vm.SetReturnHandle(f, Wrap(vm, FromBigEndian(ArrayOf(vm, f)))));
        ip.Export("IPint.bebytestoip", StrRet, (vm, f) => vm.SetReturnHandle(f, Wrap(vm, FromBigEndian(ArrayOf(vm, f)))));

        ip.Export("IPint.add", Bin, (vm, f) => vm.SetReturnHandle(f, Wrap(vm, Unwrap(vm, f, 0) + Unwrap(vm, f, 1))));
        ip.Export("IPint.sub", Bin, (vm, f) => vm.SetReturnHandle(f, Wrap(vm, Unwrap(vm, f, 0) - Unwrap(vm, f, 1))));
        ip.Export("IPint.mul", Bin, (vm, f) => vm.SetReturnHandle(f, Wrap(vm, Unwrap(vm, f, 0) * Unwrap(vm, f, 1))));
        ip.Export("IPint.div", Bin, (vm, f) =>
        {
            BigInteger a = Unwrap(vm, f, 0), b = Unwrap(vm, f, 1);
            vm.SetReturnTwoHandles(f, Wrap(vm, a / b), Wrap(vm, a % b));
        });
        ip.Export("IPint.mod", Bin, (vm, f) => vm.SetReturnHandle(f, Wrap(vm, Unwrap(vm, f, 0) % Unwrap(vm, f, 1))));
        ip.Export("IPint.invert", Bin, (vm, f) =>
        {
            try { vm.SetReturnHandle(f, Wrap(vm, ModInverse(Unwrap(vm, f, 0), Unwrap(vm, f, 1)))); }
            catch (ArithmeticException) { vm.SetReturnHandle(f, -1); }
        });
        ip.Export("IPint.neg", Un, (vm, f) => vm.SetReturnHandle(f, Wrap(vm, -Unwrap(vm, f))));
        ip.Export("IPint.copy", Un, (vm, f) => vm.SetReturnHandle(f, Wrap(vm, Unwrap(vm, f))));
        ip.Export("IPint.eq", Cmp, (vm, f) => vm.SetReturnWord(f, Unwrap(vm, f, 0) == Unwrap(vm, f, 1) ? 1 : 0));
        ip.Export("IPint.cmp", Cmp, (vm, f) => vm.SetReturnWord(f, Unwrap(vm, f, 0).CompareTo(Unwrap(vm, f, 1))));
        ip.Export("IPint.bits", IntRet, (vm, f) => vm.SetReturnWord(f, (int)Unwrap(vm, f).GetBitLength()));
        ip.Export("IPint.and", Bin, (vm, f) => vm.SetReturnHandle(f, Wrap(vm, Unwrap(vm, f, 0) & Unwrap(vm, f, 1))));
        ip.Export("IPint.ori", Bin, (vm, f) => vm.SetReturnHandle(f, Wrap(vm, Unwrap(vm, f, 0) | Unwrap(vm, f, 1))));
        ip.Export("IPint.xor", Bin, (vm, f) => vm.SetReturnHandle(f, Wrap(vm, Unwrap(vm, f, 0) ^ Unwrap(vm, f, 1))));
        ip.Export("IPint.not", Un, (vm, f) => vm.SetReturnHandle(f, Wrap(vm, -Unwrap(vm, f) - 1)));
        ip.Export("IPint.shl", Shift, (vm, f) => vm.SetReturnHandle(f, Wrap(vm, Unwrap(vm, f, 0) << vm.ReadArgWord(f, 1))));
        ip.Export("IPint.shr", Shift, (vm, f) => vm.SetReturnHandle(f, Wrap(vm, Unwrap(vm, f, 0) >> vm.ReadArgWord(f, 1))));
        ip.Export("IPint.expmod", unchecked((int)0xe6105024), (vm, f) => vm.SetReturnHandle(f, Wrap(vm, BigInteger.ModPow(Unwrap(vm, f, 0), Unwrap(vm, f, 1), Unwrap(vm, f, 2)))));
        ip.Export("IPint.iptostr", ToStr, (vm, f) => vm.SetReturnHandle(f, vm.Heap.NewString(ToString(Unwrap(vm, f), vm.ReadArgWord(f, 1))).Handle));
        ip.Export("IPint.strtoip", 0x12d7a943, (vm, f) => vm.SetReturnHandle(f, Wrap(vm, Parse(vm.ReadArgString(f, 0) ?? "0", vm.ReadArgWord(f, 1)))));
        if (keyring)
            ip.Export("IPint.random", 0x70bcd6f1, (vm, f) =>
                vm.SetReturnHandle(f, Wrap(vm, Random(vm.ReadArgWord(f, 0), vm.ReadArgWord(f, 1)))));
        else
            ip.Export("IPint.random", IntArg, (vm, f) => vm.SetReturnHandle(f, Wrap(vm, Random(vm.ReadArgWord(f, 0)))));
    }

    private static int Wrap(DisVm vm, BigInteger value)
        => vm.Heap.NewOpaque(value).Handle;

    private static BigInteger Unwrap(DisVm vm, DisFrame frame, int arg = 0)
        => vm.ReadArgRef(frame, arg) is DisOpaque { Value: BigInteger value } ? value : BigInteger.Zero;

    private static byte[] ToBytes(BigInteger value)
    {
        byte[] bytes = value.ToByteArray(isUnsigned: true, isBigEndian: true);
        return bytes.Length == 0 ? [0] : bytes;
    }

    private static BigInteger FromBigEndian(byte[] bytes)
        => bytes.Length == 0 ? BigInteger.Zero : new BigInteger(bytes, isUnsigned: true, isBigEndian: true);

    private static byte[] ArrayOf(DisVm vm, DisFrame frame)
        => vm.ReadArgRef(frame, 0) is DisArray a ? a.Data.AsSpan(a.Offset, a.Length).ToArray() : [];

    private static int NewBytes(DisVm vm, byte[] bytes)
    {
        var t = new DisTypeDescriptor { Id = -1, Size = 1, PointerMap = Array.Empty<byte>(), FileOffset = 0 };
        var array = vm.Heap.AllocateArray(t, bytes.Length);
        Array.Copy(bytes, array.Data, bytes.Length);
        return array.Handle;
    }

    private static string ToString(BigInteger value, int radix)
    {
        if (radix is < 2 or > 36) radix = 10;
        return value.ToString(radix switch
        {
            2 => "b", 8 => "o", 10 => "d", 16 => "x", _ => "d",
        });
    }

    private static BigInteger Parse(string text, int radix)
    {
        if (radix is < 2 or > 36) radix = 10;
        return BigInteger.TryParse(text, System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out BigInteger value) ? value : BigInteger.Zero;
    }

    private static BigInteger ModInverse(BigInteger a, BigInteger m)
    {
        BigInteger t = 0, nextT = 1, r = m, nextR = a % m;
        if (nextR.Sign < 0) nextR += m;
        while (!nextR.IsZero)
        {
            BigInteger q = r / nextR;
            (t, nextT) = (nextT, t - q * nextT);
            (r, nextR) = (nextR, r - q * nextR);
        }
        if (r != BigInteger.One) throw new ArithmeticException("not invertible");
        return t.Sign < 0 ? t + m : t;
    }

    private static BigInteger Random(int bits) => Random(bits, bits);

    private static BigInteger Random(int minBits, int maxBits)
    {
        int bits = maxBits > minBits ? RandomNumberGenerator.GetInt32(minBits, maxBits + 1) : Math.Max(minBits, maxBits);
        if (bits <= 0) return BigInteger.Zero;
        var bytes = new byte[(bits + 7) / 8];
        System.Security.Cryptography.RandomNumberGenerator.Fill(bytes);
        int excess = bytes.Length * 8 - bits;
        bytes[0] &= (byte)(0xFF >> excess);
        return FromBigEndian(bytes);
    }
}
