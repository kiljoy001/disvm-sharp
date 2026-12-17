using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using DisVM;

namespace DisVM.Tests;

public sealed class NativeEdgeExtraTests
{
    private static BigInteger OpaqueValue(NativeInvoker n, int handle)
        => (BigInteger)((DisOpaque)n.Vm.Heap.Resolve(handle)!).Value;

    [Fact]
    public void Crypt_direct_output_handle_zero_short_hmac_copy_and_empty_rc4()
    {
        var n = new NativeInvoker(CryptNative.Create());
        var outArr = n.ByteArray(2, length: 20);
        Assert.Equal(0, outArr.Handle); // heap handle zero must still be treated as a digest output
        n.ByteArray(0, Encoding.UTF8.GetBytes("abc"));
        n.Word(1, 3);
        n.NilRef(3);
        n.Invoke("sha1");
        Assert.Equal(-1, n.ResultHandle());
        Assert.Equal(SHA1.HashData(Encoding.UTF8.GetBytes("abc")), outArr.Data);

        // HMAC output shorter and longer than the digest.
        var data = n.ByteArray(0, Encoding.UTF8.GetBytes("abc"));
        n.Word(1, 3);
        var key = n.ByteArray(2, Encoding.UTF8.GetBytes("K"));
        var shortOut = n.ByteArray(3, length: 4);
        n.NilRef(4);
        n.Invoke("hmac_sha1");
        Assert.Equal(-1, n.ResultHandle());
        Assert.Equal(HMACSHA1.HashData(Encoding.UTF8.GetBytes("K"), Encoding.UTF8.GetBytes("abc"))[..4], shortOut.Data);

        n.ByteArray(0, Encoding.UTF8.GetBytes("abc")); n.Word(1, 3);
        n.ByteArray(2, Encoding.UTF8.GetBytes("K"));
        var longOut = n.ByteArray(3, length: 32);
        n.NilRef(4);
        n.Invoke("hmac_sha1");
        Assert.Equal(-1, n.ResultHandle());
        Assert.Equal(HMACSHA1.HashData(Encoding.UTF8.GetBytes("K"), Encoding.UTF8.GetBytes("abc")),
            longOut.Data.AsSpan(0, 20).ToArray());

        // Hmac with nil output returns the state handle.
        n.ByteArray(0, Encoding.UTF8.GetBytes("abc")); n.Word(1, 3);
        n.ByteArray(2, Encoding.UTF8.GetBytes("K"));
        n.NilRef(3); n.NilRef(4);
        n.Invoke("hmac_sha1");
        int stateHandle = n.ResultHandle();
        Assert.True(stateHandle >= 0);
        Assert.IsType<DisOpaque>(n.Vm.Heap.Resolve(stateHandle));

        // CopyDigest with a non-state returns -1.
        n.NilRef(0); n.Invoke("DigestState.copy");
        Assert.Equal(-1, n.ResultHandle());
        n.String(0, "not state"); n.Invoke("DigestState.copy");
        Assert.Equal(-1, n.ResultHandle());

        // RC4 with empty seed must not divide by zero.
        n.ByteArray(0, Array.Empty<byte>()); n.Invoke("rc4setup");
        int rc4Handle = n.ResultHandle();
        Assert.True(rc4Handle >= 0);
        var buf = n.ByteArray(1, Encoding.UTF8.GetBytes("abc"));
        n.Handle(0, rc4Handle); n.Word(2, 3); n.Invoke("rc4");
        Assert.NotEqual("abc", Encoding.UTF8.GetString(buf.Data));
    }

    [Fact]
    public void Ipoints_direct_invert_negative_shift_bytes_descriptor_and_radix_edges()
    {
        var n = new NativeInvoker(IPintsNative.Create());
        int Ip(int value) { n.Word(0, value); n.Invoke("IPint.inttoip"); return n.ResultHandle(); }

        // Non-invertible returns -1 (not zero/plus one).
        int a = Ip(7), m = Ip(14);
        n.Handle(0, a); n.Handle(1, m); n.Invoke("IPint.invert");
        Assert.Equal(-1, n.ResultHandle());

        // Negative base and modulus 1.
        int neg = Ip(-42), eleven = Ip(11);
        n.Handle(0, neg); n.Handle(1, eleven); n.Invoke("IPint.invert");
        Assert.Equal(new BigInteger(6), OpaqueValue(n, n.ResultHandle()));
        int two = Ip(2), one = Ip(1);
        n.Handle(0, two); n.Handle(1, one); n.Invoke("IPint.invert");
        Assert.Equal(BigInteger.Zero, OpaqueValue(n, n.ResultHandle()));
        // Cover positive and negative t signs across mod-11 inverses.
        for (int v = 2; v <= 10; v++)
        {
            int av = Ip(v);
            n.Handle(0, av); n.Handle(1, eleven); n.Invoke("IPint.invert");
            Assert.Equal(ModInverse(v, 11), OpaqueValue(n, n.ResultHandle()));
        }

        // Negative right shift uses arithmetic shift.
        n.Handle(0, neg); n.Word(1, 1); n.Invoke("IPint.shr");
        Assert.Equal(new BigInteger(-21), OpaqueValue(n, n.ResultHandle()));

        // iptostr across decimal, non-decimal, zero, negative, and out-of-range radix.
        int hNeg255 = Ip(-255), hZero = Ip(0), hPos = Ip(255);
        foreach (var (handle, radix, text) in new[]
        {
            (hNeg255, 10, "-255"), (hNeg255, 16, "-ff"), (hNeg255, 2, "-11111111"),
            (hPos, 16, "ff"), (hPos, 36, "73"), (hZero, 16, "0"),
            (hPos, 1, "255"), (hPos, 37, "255"),
        })
        {
            n.Handle(0, handle); n.Word(1, radix); n.Invoke("IPint.iptostr");
            Assert.Equal(text, n.ResultString());
        }

        // strtoip empty, sign-only, nil and invalid strings.
        foreach (var (text, radix) in new (string?, int)[]
        {
            ("", 16), ("-", 16), ("+", 16), ("fg", 16), (null, 10), ("", 10),
        })
        {
            if (text is null) n.NilRef(0); else n.String(0, text);
            n.Word(1, radix); n.Invoke("IPint.strtoip");
            var h = n.ResultHandle();
            Assert.True(h >= 0);
            Assert.Equal(BigInteger.Zero, OpaqueValue(n, h));
        }

        // Bytes: high bits, zero, big-endian order, descriptor id, nil/empty arrays.
        int h128 = Ip(128);
        n.Handle(0, h128); n.Invoke("IPint.iptobytes");
        var b128 = n.ResultArray();
        Assert.Equal(new byte[] { 0x80 }, b128.Data);
        Assert.Equal(-1, b128.ElementType.Id);
        int h0 = Ip(0);
        n.Handle(0, h0); n.Invoke("IPint.iptobytes");
        Assert.Equal(new byte[] { 0 }, n.ResultArray().Data);

        foreach (var (bytes, expected) in new[]
        {
            (new byte[] { 0x80 }, new BigInteger(128)),
            (new byte[] { 0x01, 0x02 }, new BigInteger(258)),
            (Array.Empty<byte>(), BigInteger.Zero),
        })
        {
            n.ByteArray(0, bytes); n.Invoke("IPint.bytestoip");
            Assert.Equal(expected, OpaqueValue(n, n.ResultHandle()));
        }
        n.NilRef(0); n.Invoke("IPint.bytestoip");
        Assert.Equal(BigInteger.Zero, OpaqueValue(n, n.ResultHandle()));
        // b64 empty string.
        n.String(0, ""); n.Invoke("IPint.b64toip");
        Assert.Equal(BigInteger.Zero, OpaqueValue(n, n.ResultHandle()));

        // Random masks and nonzero output across widths.
        foreach (int bits in new[] { 1, 4, 8, 9, 17 })
        {
            bool anyNonzero = false;
            for (int i = 0; i < 60; i++)
            {
                n.Word(0, bits); n.Invoke("IPint.random");
                var v = OpaqueValue(n, n.ResultHandle());
                Assert.True(v >= 0 && v.GetBitLength() <= bits, $"bits {bits}: got {v}");
                if (!v.IsZero) anyNonzero = true;
            }
            Assert.True(anyNonzero, $"bits {bits} always zero");
        }
        n.Word(0, -5); n.Invoke("IPint.random");
        Assert.Equal(BigInteger.Zero, OpaqueValue(n, n.ResultHandle()));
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
        if (r != BigInteger.One) throw new ArithmeticException();
        return t.Sign < 0 ? t + m : t;
    }

    [Fact]
    public void Math_direct_dot_invalid_returns_zero_and_nan_nextafter()
    {
        var n = new NativeInvoker(MathNative.Create());
        n.NilRef(0); n.NilRef(1); n.Invoke("dot");
        Assert.Equal(0, n.ResultReal());
        n.NilRef(0); n.NilRef(1); n.Invoke("norm1");
        Assert.Equal(0, n.ResultReal());
        n.NilRef(0); n.NilRef(1); n.Invoke("norm2");
        Assert.Equal(0, n.ResultReal());
        n.NilRef(0); n.NilRef(1); n.Invoke("dot");
        Assert.Equal(0, n.ResultReal());

        // NextAfter NaN paths: preservation of NaN payload/sign.
        foreach (var bits in new[]
        {
            unchecked((long)0x7ff8000000000001L), unchecked((long)0xfff8000000000001L)
        })
        {
            foreach (var (x, y) in new[]
            {
                (BitConverter.Int64BitsToDouble(bits), 1.0),
                (1.0, BitConverter.Int64BitsToDouble(bits)),
            })
            {
                n.Real(0, x); n.Real(1, y); n.Invoke("nextafter");
                Assert.True(double.IsNaN(n.ResultReal()));
            }
        }
    }
}
