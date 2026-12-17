using System.Text;
using DisVM;

namespace DisVM.Tests;

public sealed class SysNativePureTests
{
    private static NativeInvoker New(StringWriter? output = null, Stream? stdin = null, WordSize ws = WordSize.Bits64)
    {
        output ??= new StringWriter();
        var module = SysNative.Create(output, Path.GetTempPath(), stdin);
        return new NativeInvoker(module, ws, output);
    }

    [Fact]
    public void Print_fprint_sprint_aprint_null_formats_and_writers()
    {
        var output = new StringWriter();
        var stdin = new MemoryStream();
        var n = New(output, stdin);
        n.String(0, "hi %d %s"); n.Word(1, 42); n.String(2, "ok"); n.Invoke("print");
        Assert.Equal("hi 42 ok", output.ToString());
        output.GetStringBuilder().Clear();

        n.NilRef(0); n.Invoke("print");
        Assert.Equal("", output.ToString());

        n.String(0, "sp %s"); n.String(1, "x"); n.Invoke("sprint");
        Assert.Equal("sp x", n.ResultString());
        n.NilRef(0); n.Invoke("sprint");
        Assert.Equal("", n.ResultString());

        n.String(0, "ap %d"); n.Word(1, 7); n.Invoke("aprint");
        var arr = n.ResultArray();
        Assert.Equal("ap 7", Encoding.UTF8.GetString(arr.Data));
        n.NilRef(0); n.Invoke("aprint");
        Assert.Equal(0, n.ResultArray().Length);

        n.Word(0, 1); n.Invoke("fildes");
        int fd1 = n.ResultHandle();
        n.Handle(0, fd1); n.String(1, "fp %d"); n.Word(2, 3); n.Invoke("fprint");
        Assert.Equal(4, n.ResultWord());
        Assert.Equal("fp 3", output.ToString());

        n.Word(0, 0); n.Invoke("fildes");
        var fd0 = n.ResultFd();
        Assert.True(fd0.Readable);
        Assert.False(fd0.Writable);
        Assert.Same(stdin, fd0.Stream);
        n.Ref(0, fd0); n.String(1, "stream"); n.Invoke("fprint");
        Assert.Equal(6, n.ResultWord());
        Assert.Equal("stream", Encoding.UTF8.GetString(stdin.ToArray()));

        n.String(0, "bad");
        Assert.Equal("Sys->fprint: bad fd", Assert.Throws<DisRuntimeException>(() => n.Invoke("fprint")).Message);
    }

    [Fact]
    public void Fildes_modes_and_default_descriptor()
    {
        var output = new StringWriter();
        var stdin = new MemoryStream();
        var n = New(output, stdin);
        for (int i = 0; i < 4; i++)
        {
            n.Word(0, i); n.Invoke("fildes");
            var fd = n.ResultFd();
            Assert.Equal(i, fd.Fd);
            switch (i)
            {
                case 0:
                    Assert.True(fd.Readable); Assert.False(fd.Writable); Assert.Same(stdin, fd.Stream); Assert.Null(fd.Writer); break;
                case 1:
                case 2:
                    Assert.False(fd.Readable); Assert.True(fd.Writable); Assert.Null(fd.Stream); Assert.Same(output, fd.Writer); break;
                default:
                    Assert.True(fd.Readable); Assert.True(fd.Writable); Assert.Null(fd.Stream); Assert.Null(fd.Writer); break;
            }
        }
        // fildes(3) can be used as a stream? No stream, Write returns n; Read returns -1.
        n.Word(0, 3); n.Invoke("fildes");
        int fd3 = n.ResultHandle();
        n.Handle(0, fd3); n.ByteArray(1, new byte[] { 65 }); n.Word(2, 1); n.Invoke("read");
        Assert.Equal(-1, n.ResultWord());
    }

    private static List<string> ListStrings(NativeInvoker n, int handle)
    {
        var result = new List<string>();
        int h = handle;
        while (h >= 0)
        {
            var cell = (DisList)n.Vm.Heap.Resolve(h)!;
            result.Add((cell.Head.AsString).ToString());
            h = cell.Tail?.Handle ?? -1;
        }
        return result;
    }

    [Fact]
    public void Tokenize_splits_default_and_custom_delimiters_and_empty_inputs()
    {
        var n = New();
        n.String(0, "a  b\tc"); n.String(1, " \t"); n.Invoke("tokenize");
        Assert.Equal(3, n.ResultWord());
        Assert.Equal(new[] { "a", "b", "c" }, ListStrings(n, n.ResultHandle(n.Vm.Layout.WordBytes)));

        n.String(0, "a b\nc"); n.NilRef(1); n.Invoke("tokenize");
        Assert.Equal(3, n.ResultWord());
        Assert.Equal(new[] { "a", "b", "c" }, ListStrings(n, n.ResultHandle(n.Vm.Layout.WordBytes)));

        n.NilRef(0); n.Invoke("tokenize");
        Assert.Equal(0, n.ResultWord());
        Assert.Equal(-1, n.ResultHandle(n.Vm.Layout.WordBytes));

        n.String(0, "   "); n.String(1, " "); n.Invoke("tokenize");
        Assert.Equal(0, n.ResultWord());
        Assert.Equal(-1, n.ResultHandle(n.Vm.Layout.WordBytes));

        n.String(0, "a,b,,c"); n.String(1, ","); n.Invoke("tokenize");
        Assert.Equal(3, n.ResultWord());
        Assert.Equal(new[] { "a", "b", "c" }, ListStrings(n, n.ResultHandle(n.Vm.Layout.WordBytes)));
    }

    [Fact]
    public void UtfBytes_counts_complete_sequences_and_clamps_bounds()
    {
        var n = New();
        n.NilRef(0); n.Word(1, 1); n.Invoke("utfbytes");
        Assert.Equal(-1, n.ResultWord());

        byte[] all = new byte[]
        {
            (byte)'a', 0xC2, 0xA9, 0xE2, 0x82, 0xAC, 0xF0, 0x9F, 0x98, 0x80
        }; // 1 + 2 + 3 + 4 = 10
        n.ByteArray(0, all); n.Word(1, 10); n.Invoke("utfbytes");
        Assert.Equal(10, n.ResultWord());
        n.ByteArray(0, all); n.Word(1, 100); n.Invoke("utfbytes");
        Assert.Equal(10, n.ResultWord());
        n.ByteArray(0, all); n.Word(1, -5); n.Invoke("utfbytes");
        Assert.Equal(10, n.ResultWord());
        n.ByteArray(0, all); n.Word(1, 0); n.Invoke("utfbytes");
        Assert.Equal(0, n.ResultWord());
        n.ByteArray(0, all); n.Word(1, 2); n.Invoke("utfbytes");
        Assert.Equal(1, n.ResultWord());
        n.ByteArray(0, all); n.Word(1, 3); n.Invoke("utfbytes");
        Assert.Equal(3, n.ResultWord());
        n.ByteArray(0, all); n.Word(1, 4); n.Invoke("utfbytes");
        Assert.Equal(3, n.ResultWord());

        // Invalid lead byte and truncated sequences stop at the current position.
        n.ByteArray(0, new byte[] { 0x80, (byte)'a' }); n.Word(1, 2); n.Invoke("utfbytes");
        Assert.Equal(0, n.ResultWord());
        n.ByteArray(0, new byte[] { 0x7f, 0x80 }); n.Word(1, 2); n.Invoke("utfbytes");
        Assert.Equal(1, n.ResultWord());
        n.ByteArray(0, new byte[] { 0xC2 }); n.Word(1, 1); n.Invoke("utfbytes");
        Assert.Equal(0, n.ResultWord());
        n.ByteArray(0, new byte[] { 0xE2, 0x82 }); n.Word(1, 2); n.Invoke("utfbytes");
        Assert.Equal(0, n.ResultWord());
        n.ByteArray(0, new byte[] { 0xF0, 0x9F, 0x98 }); n.Word(1, 3); n.Invoke("utfbytes");
        Assert.Equal(0, n.ResultWord());
        n.ByteArray(0, new byte[] { 0xF8, 0, 0, 0 }); n.Word(1, 4); n.Invoke("utfbytes");
        Assert.Equal(0, n.ResultWord());

        // A slice's offset is honored.
        var baseArr = n.ByteArray(0, new byte[] { 0x80, (byte)'a', 0xC2, 0xA9 });
        var slice = n.Vm.Heap.AllocateSlice(baseArr, 1, 3);
        n.Ref(0, slice); n.Word(1, 3); n.Invoke("utfbytes");
        Assert.Equal(3, n.ResultWord());
    }

    private static (int Rune, int Width, int Status) CallB2C(NativeInvoker n, DisArray? array, int i, bool nil = false)
    {
        if (nil) n.NilRef(0); else n.Ref(0, array!);
        n.Word(1, i);
        n.Invoke("byte2char");
        int w = n.Vm.Layout.WordBytes;
        return (n.ResultWord(0), n.ResultWord(w), n.ResultWord(2 * w));
    }

    private static DisArray ByteArr(NativeInvoker n, byte[] data)
    {
        return n.ByteArray(0, data);
    }

    [Fact]
    public void Byte2Char_decodes_ascii_and_utf8_and_reports_errors()
    {
        var n = New();
        Assert.Equal("Sys->byte2char: bad array", Assert.Throws<DisRuntimeException>(() =>
        {
            n.NilRef(0); n.Word(1, 0); n.Invoke("byte2char");
        }).Message);
        var a1 = ByteArr(n, new byte[] { 0x41 });
        var eNeg = Assert.Throws<DisRaiseException>(() => CallB2C(n, a1, -1));
        Assert.Equal("array bounds error", eNeg.Value);
        var eHigh = Assert.Throws<DisRaiseException>(() => CallB2C(n, a1, 1));
        Assert.Equal("array bounds error", eHigh.Value);

        Assert.Equal((0x41, 1, 1), CallB2C(n, ByteArr(n, new byte[] { 0x41 }), 0));
        Assert.Equal((0x7f, 1, 1), CallB2C(n, ByteArr(n, new byte[] { 0x7f }), 0));
        Assert.Equal((0xFFFD, 1, 0), CallB2C(n, ByteArr(n, new byte[] { 0x80 }), 0));
        Assert.Equal((0xFFFD, 1, 0), CallB2C(n, ByteArr(n, new byte[] { 0xF8, 0, 0, 0 }), 0));

        Assert.Equal((0x80, 2, 1), CallB2C(n, ByteArr(n, new byte[] { 0xC2, 0x80 }), 0));
        Assert.Equal((0xA9, 2, 1), CallB2C(n, ByteArr(n, new byte[] { 0xC2, 0xA9 }), 0));
        Assert.Equal((0x800, 3, 1), CallB2C(n, ByteArr(n, new byte[] { 0xE0, 0xA0, 0x80 }), 0));
        Assert.Equal((0x20AC, 3, 1), CallB2C(n, ByteArr(n, new byte[] { 0xE2, 0x82, 0xAC }), 0));
        Assert.Equal((0x10000, 4, 1), CallB2C(n, ByteArr(n, new byte[] { 0xF0, 0x90, 0x80, 0x80 }), 0));
        Assert.Equal((0x1F600, 4, 1), CallB2C(n, ByteArr(n, new byte[] { 0xF0, 0x9F, 0x98, 0x80 }), 0));
        Assert.Equal((0x10FFFF, 4, 1), CallB2C(n, ByteArr(n, new byte[] { 0xF4, 0x8F, 0xBF, 0xBF }), 0));

        // Overlong forms, invalid continuations, surrogate/out-of-range, and truncation.
        Assert.Equal((0xFFFD, 1, 0), CallB2C(n, ByteArr(n, new byte[] { 0xC0, 0x80 }), 0));
        Assert.Equal((0xFFFD, 1, 0), CallB2C(n, ByteArr(n, new byte[] { 0xE0, 0x84, 0x80 }), 0));
        Assert.Equal((0xFFFD, 1, 0), CallB2C(n, ByteArr(n, new byte[] { 0xF0, 0x84, 0x80, 0x80 }), 0));
        Assert.Equal((0xFFFD, 1, 0), CallB2C(n, ByteArr(n, new byte[] { 0xC2, 0x41 }), 0));
        Assert.Equal((0xFFFD, 1, 0), CallB2C(n, ByteArr(n, new byte[] { 0xF4, 0x90, 0x80, 0x80 }), 0));
        Assert.Equal((0xFFFD, 0, 0), CallB2C(n, ByteArr(n, new byte[] { 0xC2 }), 0));
        Assert.Equal((0xFFFD, 0, 0), CallB2C(n, ByteArr(n, new byte[] { 0xE2, 0x82 }), 0));
        Assert.Equal((0xFFFD, 0, 0), CallB2C(n, ByteArr(n, new byte[] { 0xF0, 0x9F, 0x98 }), 0));

        // Slice offset with non-zero index.
        var baseArr = ByteArr(n, new byte[] { 0xEE, 0x41, 0xC2, 0xA9 });
        var slice = n.Vm.Heap.AllocateSlice(baseArr, 1, 3);
        Assert.Equal((0xA9, 2, 1), CallB2C(n, slice, 1));
    }

    private static (int Ret, byte[] Bytes) CallC2B(NativeInvoker n, int ch, DisArray? array, int i, bool nil = false)
    {
        n.Word(0, ch);
        if (nil) n.NilRef(1); else n.Ref(1, array!);
        n.Word(2, i);
        n.Invoke("char2byte");
        return (n.ResultWord(), array?.Data.ToArray() ?? Array.Empty<byte>());
    }

    [Fact]
    public void Char2Byte_encodes_utf8_bounds_errors_and_offsets()
    {
        var n = New();
        Assert.Equal("Sys->char2byte: bad array", Assert.Throws<DisRuntimeException>(() =>
        {
            n.Word(0, 65); n.NilRef(1); n.Word(2, 0); n.Invoke("char2byte");
        }).Message);
        var one = n.ByteArray(0, length: 1);
        Assert.Equal("array bounds error", Assert.Throws<DisRaiseException>(() => CallC2B(n, 65, one, -1)).Value);
        Assert.Equal("array bounds error", Assert.Throws<DisRaiseException>(() => CallC2B(n, 65, one, 1)).Value);

        var b = n.ByteArray(0, length: 8);
        Assert.Equal(1, CallC2B(n, 0x41, b, 0).Ret);
        Assert.Equal(new byte[] { 0x41 }, b.Data[..1]);
        Assert.Equal(1, CallC2B(n, 0x7f, b, 0).Ret);
        Assert.Equal(new byte[] { 0x7f }, b.Data[..1]);
        Assert.Equal(2, CallC2B(n, 0x80, b, 0).Ret);
        Assert.Equal(new byte[] { 0xC2, 0x80 }, b.Data[..2]);
        Assert.Equal(3, CallC2B(n, 0x800, b, 0).Ret);
        Assert.Equal(new byte[] { 0xE0, 0xA0, 0x80 }, b.Data[..3]);
        Assert.Equal(3, CallC2B(n, 0xFFFF, b, 0).Ret);
        Assert.Equal(new byte[] { 0xEF, 0xBF, 0xBF }, b.Data[..3]);
        Assert.Equal(4, CallC2B(n, 0x10000, b, 0).Ret);
        Assert.Equal(new byte[] { 0xF0, 0x90, 0x80, 0x80 }, b.Data[..4]);
        Assert.Equal(4, CallC2B(n, 0x10FFFF, b, 0).Ret);
        Assert.Equal(new byte[] { 0xF4, 0x8F, 0xBF, 0xBF }, b.Data[..4]);
        Assert.Equal(3, CallC2B(n, -1, b, 0).Ret);
        Assert.Equal(new byte[] { 0xEF, 0xBF, 0xBD }, b.Data[..3]);
        Assert.Equal(3, CallC2B(n, 0x110000, b, 0).Ret);
        Assert.Equal(new byte[] { 0xEF, 0xBF, 0xBD }, b.Data[..3]);

        var tight = n.ByteArray(0, length: 2);
        Assert.Equal(0, CallC2B(n, 0x800, tight, 0).Ret);
        Assert.Equal(new byte[] { 0, 0 }, tight.Data);
        Assert.Equal(2, CallC2B(n, 0x800 - 0x400, n.ByteArray(0, length: 2), 0).Ret);

        var baseArr = n.ByteArray(0, new byte[] { 0xAA, 0xAA, 0xAA, 0xAA, 0xAA, 0xAA });
        var slice = n.Vm.Heap.AllocateSlice(baseArr, 2, 4);
        Assert.Equal(3, CallC2B(n, 0x20AC, slice, 1).Ret);
        Assert.Equal(0xAA, baseArr.Data[0]);
        Assert.Equal(new byte[] { 0xAA, 0xAA, 0xAA, 0xE2, 0x82, 0xAC }, baseArr.Data);
    }
}
