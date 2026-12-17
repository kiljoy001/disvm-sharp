using System.Reflection;
using System.Text;
using DisVM;

namespace DisVM.Tests;

public sealed class SysMemoryNativeTests
{
    private static NativeInvoker New(WordSize ws = WordSize.Bits64, StringWriter? output = null,
        IEnumerable<KeyValuePair<string, byte[]>>? files = null)
    {
        var writer = output ?? new StringWriter();
        var module = SysMemoryNative.Create(writer, files);
        return new NativeInvoker(module, ws, writer);
    }

    private static int Open(NativeInvoker n, string path, int mode)
    {
        n.String(0, path);
        n.Word(1, mode);
        n.Invoke("open");
        return n.ResultHandle();
    }

    private static int Create(NativeInvoker n, string path, int mode)
    {
        n.String(0, path);
        n.Word(1, mode);
        n.Invoke("create");
        return n.ResultHandle();
    }

    private static int Stat(NativeInvoker n, string invocation, int? fdHandle, string? path, out DisFd? fd)
    {
        fd = null;
        if (fdHandle is int h) n.Handle(0, h);
        else n.String(0, path);
        n.Invoke(invocation);
        return n.ResultWord();
    }

    [Fact]
    public void Files_seed_and_clean_normalizes_paths()
    {
        var n = New(files: new Dictionary<string, byte[]>
        {
            ["/hello.txt"] = Encoding.UTF8.GetBytes("hello"),
            ["dir\\sub/../file"] = new byte[] { 1, 2, 3 },
        });
        int h = Open(n, "//hello.txt", 0);
        Assert.True(h >= 0);
        Assert.Equal("", n.Vm.LastError);
        n.Ref(0, n.Vm.Heap.Resolve(h)); n.ByteArray(1, length: 8); n.Word(2, 8); n.Invoke("read");
        Assert.Equal(5, n.ResultWord());
        var fdArr = (DisArray)n.Vm.Heap.Resolve(n.ResultHandle(0))!;
        // Return slot holds word count; the buffer lives in frame arg 1.
        var arg1 = (DisArray)n.Vm.ReadArgRef(n.Frame, 1)!;
        Assert.Equal("hello", Encoding.UTF8.GetString(arg1.Data, 0, 5));

        int missing = Open(n, "/nope", 0);
        Assert.Equal(-1, missing);
        Assert.Equal("/nope: does not exist", n.Vm.LastError);

        int h2 = Open(n, "/dir/./x/../file", 0);
        Assert.True(h2 >= 0);
        n.Handle(0, h2); n.Invoke("fstat");
        Assert.Equal(0, n.ResultWord());
        Assert.Equal("file", ParseDirName(n, n.Result, 64));
        Assert.Equal(3L, ParseDirLength(n, n.Result, 64));

        n.String(0, "/dir/file"); n.Invoke("remove");
        Assert.Equal(0, n.ResultWord());
        Assert.Equal(-1, Open(n, "/dir/file", 0));
        n.String(0, "/dir/file"); n.Invoke("remove");
        Assert.Equal(-1, n.ResultWord());

        // Empty path and dot components normalize to root.
        int rootH = Create(n, "", 1);
        Assert.True(rootH >= 0);
        n.Handle(0, rootH); n.Invoke("fstat");
        Assert.Equal(0, n.ResultWord());
        Assert.Equal("", ParseDirName(n, n.Result, 64));
        n.String(0, "////./../.."); n.Invoke("remove");
        Assert.Equal(0, n.ResultWord());

        var noFiles = New(files: null);
        Assert.Equal(-1, Open(noFiles, "/hello.txt", 0));
    }

    [Fact]
    public void Fildes_branches_create_expected_descriptors_and_nodes()
    {
        var output = new StringWriter();
        var n = New(output: output);
        for (int i = 0; i < 3; i++)
        {
            n.Word(0, i); n.Invoke("fildes");
            var fd = n.ResultFd();
            Assert.Equal(i, fd.Fd);
            if (i == 0)
            {
                Assert.True(fd.Readable);
                Assert.False(fd.Writable);
                Assert.Null(fd.Writer);
            }
            else
            {
                Assert.False(fd.Readable);
                Assert.True(fd.Writable);
                Assert.Same(output, fd.Writer);
            }
        }
        // fildes(0) is backed by /dev/stdin; other descriptors by /fd/n.
        n.Word(0, 0); n.ByteArray(1, new byte[] { 65, 66 }, 2); n.Word(2, 2); n.Invoke("write");
        Assert.Equal(2, n.ResultWord());
        n.String(0, "/dev/stdin"); n.Invoke("stat");
        Assert.Equal(0, n.ResultWord());
        Assert.Equal(2L, ParseDirLength(n, n.Result, 64));

        n.Word(0, 5); n.Invoke("fildes");
        var fd5 = n.ResultFd();
        Assert.True(fd5.Readable);
        Assert.True(fd5.Writable);
        n.Handle(0, fd5.Handle); n.ByteArray(1, new byte[] { 67, 68, 69 }, 3); n.Word(2, 3); n.Invoke("write");
        Assert.Equal(3, n.ResultWord());
        n.String(0, "/fd/5"); n.Invoke("stat");
        Assert.Equal(0, n.ResultWord());
        Assert.Equal(3L, ParseDirLength(n, n.Result, 64));

        // Fprint to fildes(1) uses the writer.
        n.Word(0, 1); n.Invoke("fildes");
        var fd1 = n.ResultFd();
        n.Handle(0, fd1.Handle); n.String(1, "writer-out"); n.Invoke("fprint");
        Assert.Equal(10, n.ResultWord());
        Assert.Equal("writer-out", output.ToString());
    }

    [Fact]
    public void Print_and_fprint_paths_and_errors()
    {
        var output = new StringWriter();
        var n = New(output: output);
        n.String(0, "printed"); n.Invoke("print");
        Assert.Equal("printed", output.ToString());

        n.NilRef(0); n.Invoke("print");
        Assert.Equal("printed", output.ToString());

        n.String(0, "bad");
        Assert.Equal("Sys->fprint: bad fd", Assert.Throws<DisRuntimeException>(() => n.Invoke("fprint")).Message);

        n.Word(0, 1); n.Invoke("fildes");
        int fd1 = n.ResultHandle();
        n.Handle(0, fd1); n.String(1, "fp"); n.Invoke("fprint");
        Assert.Equal(2, n.ResultWord());
        n.Handle(0, fd1); n.NilRef(1); n.Invoke("fprint");
        Assert.Equal(0, n.ResultWord());
        Assert.Equal("printedfp", output.ToString());

        int h = Create(n, "/log", 2);
        n.Handle(0, h); n.String(1, "ab"); n.Invoke("fprint");
        Assert.Equal(2, n.ResultWord());
        n.Handle(0, h); n.String(1, "cd"); n.Invoke("fprint");
        n.Handle(0, h); n.Invoke("fstat");
        Assert.Equal(4L, ParseDirLength(n, n.Result, 64));

        // Fprint on an fd with no writer and no memory handle does nothing but returns length.
        var orphan = n.Vm.Heap.NewFd(99, false, true);
        n.Ref(0, orphan); n.String(1, "zz"); n.Invoke("fprint");
        Assert.Equal(2, n.ResultWord());
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Open_create_modes_truncation_and_descriptor_fds(WordSize ws)
    {
        var n = New(ws, files: new Dictionary<string, byte[]>
        {
            ["/f"] = Encoding.UTF8.GetBytes("abcdef"),
        });
        int read = Open(n, "/f", 0);
        var rfd = n.ResultFd();
        Assert.Equal(3, rfd.Fd);
        Assert.True(rfd.Readable);
        Assert.False(rfd.Writable);
        Assert.Equal("", n.Vm.LastError);

        int write = Open(n, "/f", SysMemoryNative.OWRITE);
        var wfd = n.ResultFd();
        Assert.Equal(4, wfd.Fd);
        Assert.False(wfd.Readable);
        Assert.True(wfd.Writable);

        int rdwr = Open(n, "/f", SysMemoryNative.ORDWR);
        var rwfd = n.ResultFd();
        Assert.Equal(5, rwfd.Fd);
        Assert.True(rwfd.Readable);
        Assert.True(rwfd.Writable);

        // OTRUNC without write access leaves data; OTRUNC with write clears it.
        int tRead = Open(n, "/f", SysMemoryNative.OTRUNC | SysMemoryNative.OREAD);
        Assert.Equal(6, n.ResultFd().Fd);
        Assert.Equal("abcdef", Encoding.UTF8.GetString(ReadAllFromStart(n, tRead)));
        Assert.Equal("abcdef", Encoding.UTF8.GetString(ReadAllFromStart(n, read)));

        int tWrite = Open(n, "/f", SysMemoryNative.OTRUNC | SysMemoryNative.OWRITE);
        Assert.Equal(7, n.ResultFd().Fd);
        n.Handle(0, tWrite); n.Invoke("fstat");
        Assert.Equal(0L, ParseDirLength(n, n.Result, ws == WordSize.Bits64 ? 64 : 32));

        // Ordinary ORDWR leaves content alone.
        int h = Create(n, "/g", SysMemoryNative.ORDWR);
        Assert.True(h >= 0);
        n.Handle(0, h); n.ByteArray(1, Encoding.UTF8.GetBytes("xy")); n.Word(2, 2); n.Invoke("write");
        Assert.Equal(2, n.ResultWord());
        n.Handle(0, h); n.Word(1, 0); // re-fill via open below checks non-OTRUNC
        int ord = Open(n, "/g", SysMemoryNative.ORDWR);
        Assert.True(ord >= 0);
        Assert.Equal("xy", Encoding.UTF8.GetString(ReadAllFromStart(n, ord)));
        Assert.Equal(-1, Open(n, "/missing", 0));
        Assert.Equal("/missing: does not exist", n.Vm.LastError);

        // Bad mode for create wrapper check argument nil errors.
        n.String(0, "bad"); n.Invoke("create"); // creates /bad, just checks dispatch
        Assert.True(n.ResultHandle() >= 0);
        n.String(0, null!); n.Word(1, 0);
        Assert.Equal("Sys->open: nil path", Assert.Throws<DisRuntimeException>(() => n.Invoke("open")).Message);
        Assert.Equal("Sys->create: nil path", Assert.Throws<DisRuntimeException>(() => n.Invoke("create")).Message);
    }

    private static byte[] ReadAllFromStart(NativeInvoker n, int fdHandle)
    {
        n.Handle(0, fdHandle);
        int w = n.Vm.Layout.WordBytes;
        n.Big(w == 4 ? 2 : 1, 0); n.Word(w == 4 ? 4 : 2, 0); n.Invoke("seek");
        Assert.Equal(0L, n.ResultBig());
        return ReadAll(n, fdHandle);
    }

    private static byte[] ReadAll(NativeInvoker n, int fdHandle)
    {
        var arr = n.ByteArray(1, length: 16);
        n.Handle(0, fdHandle); n.Word(2, 16); n.Invoke("read");
        int got = n.ResultWord();
        if (got <= 0) return Array.Empty<byte>();
        return arr.Data[..got];
    }

    [Fact]
    public void Read_write_pread_pwrite_readn_seek_and_clamping()
    {
        var n = New();
        int h = Create(n, "/data", SysMemoryNative.ORDWR);
        var data = Encoding.UTF8.GetBytes("abcdef");
        var buf = n.ByteArray(1, data);
        n.Handle(0, h); n.Word(2, data.Length); n.Invoke("write");
        Assert.Equal(6, n.ResultWord());

        // n == 0 writes/reads nothing; negative and overlong clamp to array length.
        n.Handle(0, h); n.Big(1, 0); n.Word(2, 0); n.Invoke("seek");
        n.Handle(0, h); n.ByteArray(1, length: 1); n.Word(2, 0); n.Invoke("pwrite");
        Assert.Equal(0, n.ResultWord());
        n.Handle(0, h); n.ByteArray(1, Encoding.UTF8.GetBytes("ZZ")); n.Word(2, -1); n.Invoke("write");
        Assert.Equal(2, n.ResultWord());
        n.Handle(0, h); n.ByteArray(1, length: 3); n.Word(2, 0); n.Invoke("read");
        Assert.Equal(0, n.ResultWord());
        n.Handle(0, h); n.Big(1, 0); n.Word(2, 0); n.Invoke("seek");
        var rarr = n.ByteArray(1, length: 6);
        n.Handle(0, h); n.Word(2, 1); n.Invoke("read");
        Assert.Equal(1, n.ResultWord());
        n.Handle(0, h); n.Word(2, -1); n.Invoke("read");
        Assert.Equal(5, n.ResultWord()); // positional read advanced 1 byte; negative ask clamps to array length 6 but only 5 remain

        // Reset content and test Readn, pread/pwrite with offsets and invalid offsets.
        int h2 = Create(n, "/d2", SysMemoryNative.ORDWR);
        n.Handle(0, h2); n.ByteArray(1, Encoding.UTF8.GetBytes("abcdef")); n.Word(2, 6); n.Invoke("write");
        n.Handle(0, h2); n.Big(1, 0); n.Word(2, 0); n.Invoke("seek");
        var full = n.ByteArray(1, length: 10);
        n.Handle(0, h2); n.Word(2, 10); n.Invoke("readn");
        Assert.Equal(6, n.ResultWord());
        n.Handle(0, h2); n.Word(2, -1); n.Invoke("readn");
        Assert.Equal(0, n.ResultWord());

        var pbuf = n.ByteArray(1, length: 10);
        n.Handle(0, h2); n.Word(2, 3); n.Big(3, 2); n.Invoke("pread");
        Assert.Equal(3, n.ResultWord());
        n.Handle(0, h2); n.Word(2, 3); n.Big(3, -1); n.Invoke("pread");
        Assert.Equal(-1, n.ResultWord());
        n.Handle(0, h2); n.Word(2, 3); n.Big(3, (long)int.MaxValue + 1); n.Invoke("pread");
        Assert.Equal(-1, n.ResultWord());
        n.Handle(0, h2); n.Word(2, 3); n.Big(3, 100); n.Invoke("pread");
        Assert.Equal(0, n.ResultWord());

        var wsrc = n.ByteArray(1, Encoding.UTF8.GetBytes("QQ"));
        n.Handle(0, h2); n.Word(2, 2); n.Big(3, 2); n.Invoke("pwrite");
        Assert.Equal(2, n.ResultWord());
        n.Handle(0, h2); n.Word(2, 2); n.Big(3, -1); n.Invoke("pwrite");
        Assert.Equal(-1, n.ResultWord());
        n.Handle(0, h2); n.Word(2, 2); n.Big(3, (long)int.MaxValue + 1); n.Invoke("pwrite");
        Assert.Equal(-1, n.ResultWord());
        // Extend file with a write far beyond current data.
        var wsrc2 = n.ByteArray(1, Encoding.UTF8.GetBytes("Z"));
        n.Handle(0, h2); n.Word(2, 1); n.Big(3, 70); n.Invoke("pwrite");
        Assert.Equal(1, n.ResultWord());
        n.Handle(0, h2); n.Invoke("fstat");
        Assert.Equal(71L, ParseDirLength(n, n.Result, 64));

        // Seek whence 0/1/2 and negative rejection.
        n.Handle(0, h2); n.Big(1, 2); n.Word(2, 0); n.Invoke("seek");
        Assert.Equal(2L, n.ResultBig());
        n.Handle(0, h2); n.Big(1, 3); n.Word(2, 1); n.Invoke("seek");
        Assert.Equal(5L, n.ResultBig());
        n.Handle(0, h2); n.Big(1, -5); n.Word(2, 2); n.Invoke("seek");
        Assert.Equal(66L, n.ResultBig());
        n.Handle(0, h2); n.Big(1, -100); n.Word(2, 0); n.Invoke("seek");
        Assert.Equal(-1L, n.ResultBig());
        Assert.Equal("Sys->write: bad fd", Assert.Throws<DisRuntimeException>(() =>
        {
            n.NilRef(0); n.ByteArray(1, new byte[] { 1 }); n.Word(2, 1); n.Invoke("write");
        }).Message);
        Assert.Equal("Sys->write: bad buffer", Assert.Throws<DisRuntimeException>(() =>
        {
            n.Handle(0, h2); n.NilRef(1); n.Word(2, 1); n.Invoke("write");
        }).Message);

        // Invalid handles and buffers return -1 for read/pread/pwrite/readn.
        foreach (string fn in new[] { "read", "pread", "pwrite", "readn" })
        {
            n.NilRef(0); n.ByteArray(1, length: 1); n.Word(2, 1); n.Big(3, 0); n.Invoke(fn);
            Assert.Equal(-1, n.ResultWord());
            n.Handle(0, h2); n.NilRef(1); n.Word(2, 1); n.Big(3, 0); n.Invoke(fn);
            Assert.Equal(-1, n.ResultWord());
            var orphan = n.Vm.Heap.NewFd(99, true, true);
            n.Ref(0, orphan); n.ByteArray(1, length: 1); n.Word(2, 1); n.Big(3, 0); n.Invoke(fn);
            Assert.Equal(-1, n.ResultWord());
        }
    }

    [Fact]
    public void Slice_offsets_are_respected_for_read_write_and_pwrite()
    {
        var n = New();
        int h = Create(n, "/slice", SysMemoryNative.ORDWR);
        var baseArr = n.ByteArray(1, Enumerable.Repeat((byte)0xAA, 8).ToArray());
        var slice = n.Vm.Heap.AllocateSlice(baseArr, 2, 3);
        // Write from slice: source starts at offset 2.
        for (int i = 0; i < 3; i++) baseArr.Data[2 + i] = (byte)('x' + i);
        n.Handle(0, h); n.Ref(1, slice); n.Word(2, 3); n.Invoke("write");
        Assert.Equal(3, n.ResultWord());

        n.Handle(0, h); n.Big(1, 0); n.Word(2, 0); n.Invoke("seek");
        var destBase = n.ByteArray(1, Enumerable.Repeat((byte)0x55, 8).ToArray());
        var destSlice = n.Vm.Heap.AllocateSlice(destBase, 2, 3);
        n.Handle(0, h); n.Ref(1, destSlice); n.Word(2, 3); n.Invoke("read");
        Assert.Equal(3, n.ResultWord());
        Assert.Equal("xyz", Encoding.UTF8.GetString(destBase.Data, 2, 3));
        Assert.Equal(0x55, destBase.Data[1]);
        Assert.Equal(0x55, destBase.Data[5]);

        // Pwrite source slice and Pread destination slice.
        var srcBase = n.ByteArray(1, new byte[] { 1, 2, 3, 4 });
        var srcSlice = n.Vm.Heap.AllocateSlice(srcBase, 1, 2);
        n.Handle(0, h); n.Ref(1, srcSlice); n.Word(2, 2); n.Big(3, 1); n.Invoke("pwrite");
        Assert.Equal(2, n.ResultWord());
        var outBase = n.ByteArray(1, new byte[4]);
        var outSlice = n.Vm.Heap.AllocateSlice(outBase, 1, 2);
        n.Handle(0, h); n.Ref(1, outSlice); n.Word(2, 2); n.Big(3, 1); n.Invoke("pread");
        Assert.Equal(2, n.ResultWord());
        Assert.Equal(new byte[] { 2, 3 }, outBase.Data[1..3]);
    }

    [Fact]
    public void Seek_dup_close_and_invalid_descriptors()
    {
        var n = New();
        int h = Create(n, "/f", SysMemoryNative.ORDWR);
        var fd = n.ResultFd();
        n.Handle(0, fd.Handle); n.ByteArray(1, Encoding.UTF8.GetBytes("abcdef")); n.Word(2, 6); n.Invoke("write");
        n.Handle(0, fd.Handle); n.Big(1, 2); n.Word(2, 0); n.Invoke("seek");
        n.Handle(0, fd.Handle); n.Invoke("dup");
        int dupFd = n.ResultWord();
        Assert.Equal(fd.Fd + 1, dupFd);

        var arr = n.ByteArray(1, length: 10);
        n.Word(0, dupFd); n.Word(2, 4); n.Invoke("read"); // wrong: dup returns int fd, Sys read takes FD handle; just check invalid path
        Assert.Equal(-1, n.ResultWord());

        // Find duplicated DisFd via heap? The native `dup` returns fd number, not handle; use fildes? Instead test via another open? Dup's result is number; callers wrap? Not used further.
        n.Handle(0, fd.Handle); n.Big(1, 10); n.Word(2, 0); n.Invoke("seek");
        n.Handle(0, fd.Handle); n.ByteArray(1, length: 1); n.Word(2, 1); n.Invoke("read");
        Assert.Equal(0, n.ResultWord());
        n.Handle(0, fd.Handle); n.Invoke("close");
        Assert.Equal(0, n.ResultWord());
        n.Handle(0, fd.Handle); n.Word(2, 1); n.Invoke("read");
        Assert.Equal(-1, n.ResultWord());

        n.NilRef(0); n.Invoke("dup");
        Assert.Equal(-1, n.ResultWord());
        n.NilRef(0); n.Invoke("close");
        Assert.Equal(0, n.ResultWord());
        var orphan = n.Vm.Heap.NewFd(77, true, true);
        n.Ref(0, orphan); n.Invoke("dup");
        Assert.Equal(-1, n.ResultWord());
        n.Ref(0, orphan); n.Big(1, 0); n.Word(2, 0); n.Invoke("seek");
        Assert.Equal(-1L, n.ResultBig());
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Stat_fstat_dirread_and_dir_layout(WordSize ws)
    {
        int w = ws == WordSize.Bits32 ? 4 : 8;
        var n = New(ws, files: new Dictionary<string, byte[]> { ["/hello.txt"] = new byte[] { 1, 2, 3, 4, 5 } });
        n.String(0, "/hello.txt"); n.Invoke("stat");
        Assert.Equal(0, n.ResultWord());
        AssertDirectory(n, n.Result, w, "hello.txt", 5);
        Assert.Equal("", n.Vm.LastError);

        n.String(0, "/missing"); n.Invoke("stat");
        Assert.Equal(-1, n.ResultWord());
        n.NilRef(0); n.Invoke("fstat");
        Assert.Equal(-1, n.ResultWord());

        int h = Open(n, "/hello.txt", 0);
        n.Handle(0, h); n.Invoke("fstat");
        Assert.Equal(0, n.ResultWord());
        AssertDirectory(n, n.Result, w, "hello.txt", 5);

        n.NilRef(0); n.Invoke("dirread");
        Assert.Equal(0, n.ResultWord());
        Assert.Equal(-1, n.ResultHandle(w));
    }

    private static void AssertDirectory(NativeInvoker n, byte[] result, int w, string name, long length)
    {
        int at = (0 + w + 7) & ~7;
        Assert.Equal(name, ((DisString)n.Vm.Heap.Resolve(n.Vm.Layout.ReadHandle(result, at))!).ToString());
        string uid1 = ((DisString)n.Vm.Heap.Resolve(n.Vm.Layout.ReadHandle(result, at + w))!).ToString();
        string uid2 = ((DisString)n.Vm.Heap.Resolve(n.Vm.Layout.ReadHandle(result, at + 2 * w))!).ToString();
        string uid3 = ((DisString)n.Vm.Heap.Resolve(n.Vm.Layout.ReadHandle(result, at + 3 * w))!).ToString();
        Assert.Equal("", uid1); Assert.Equal("", uid2); Assert.Equal("", uid3);
        if (w == 8)
        {
            Assert.Equal(0L, n.Vm.Layout.ReadBig(result, at + 32));
            Assert.Equal(0, n.Vm.Layout.ReadWord(result, at + 40));
            Assert.Equal(0, n.Vm.Layout.ReadWord(result, at + 48));
            Assert.Equal(0x1a4, n.Vm.Layout.ReadWord(result, at + 56));
            Assert.Equal(0, n.Vm.Layout.ReadWord(result, at + 64));
            Assert.Equal(0, n.Vm.Layout.ReadWord(result, at + 72));
            Assert.Equal(length, n.Vm.Layout.ReadBig(result, at + 80));
            Assert.Equal(0, n.Vm.Layout.ReadWord(result, at + 88));
            Assert.Equal(0, n.Vm.Layout.ReadWord(result, at + 96));
        }
        else
        {
            Assert.Equal(0L, n.Vm.Layout.ReadBig(result, at + 16));
            Assert.Equal(0, n.Vm.Layout.ReadWord(result, at + 24));
            Assert.Equal(0, n.Vm.Layout.ReadWord(result, at + 28));
            Assert.Equal(0x1a4, n.Vm.Layout.ReadWord(result, at + 32));
            Assert.Equal(0, n.Vm.Layout.ReadWord(result, at + 36));
            Assert.Equal(0, n.Vm.Layout.ReadWord(result, at + 40));
            Assert.Equal(length, n.Vm.Layout.ReadBig(result, at + 48));
            Assert.Equal(0, n.Vm.Layout.ReadWord(result, at + 56));
            Assert.Equal(0, n.Vm.Layout.ReadWord(result, at + 60));
        }
    }

    private static string ParseDirName(NativeInvoker n, byte[] result, int dirSize)
    {
        int w = n.Vm.Layout.WordBytes;
        int at = (w + 7) & ~7;
        return ((DisString)n.Vm.Heap.Resolve(n.Vm.Layout.ReadHandle(result, at))!).ToString();
    }

    private static long ParseDirLength(NativeInvoker n, byte[] result, int dirSize)
    {
        int w = n.Vm.Layout.WordBytes;
        int at = (w + 7) & ~7;
        return w == 8 ? n.Vm.Layout.ReadBig(result, at + 80) : n.Vm.Layout.ReadBig(result, at + 48);
    }

    [Fact]
    public void Simple_forwarded_calls_fd2path_iounit_fversion_and_errors()
    {
        var n = New();
        Assert.Equal(0, CallNoArgs(n, "bind"));
        Assert.Equal(0, CallNoArgs(n, "chdir"));
        Assert.Equal(0, CallNoArgs(n, "pctl"));
        Assert.Equal(-1, CallNoArgs(n, "pipe"));
        foreach (string fn in new[] { "mount", "export", "wstat", "fwstat", "stream" })
            Assert.Equal(-1, CallNoArgs(n, fn));
        Assert.Equal(0, CallNoArgs(n, "unmount"));

        var fd = n.Vm.Heap.NewFd(7, true, true);
        n.Ref(0, fd); n.Invoke("fd2path");
        Assert.Equal("/fd/7", n.ResultString());
        n.NilRef(0); n.Invoke("fd2path");
        Assert.Equal("/fd/-1", n.ResultString());
        n.Ref(0, fd); n.Invoke("iounit");
        Assert.Equal(8192, n.ResultWord());
        n.NilRef(0); n.Invoke("iounit");
        Assert.Equal(-1, n.ResultWord());

        n.NilRef(0); n.Word(1, 100); n.Invoke("fversion");
        Assert.Equal(-1, n.ResultWord());
        Assert.Equal(-1, n.ResultHandle(n.Vm.Layout.WordBytes));
        n.Ref(0, fd); n.Word(1, 1234); n.Invoke("fversion");
        Assert.Equal(1234, n.ResultWord());
        Assert.Equal("9P2000", n.ResultString(n.Vm.Layout.WordBytes));
        n.Ref(0, fd); n.Word(1, 0); n.Invoke("fversion");
        Assert.Equal(8192, n.ResultWord());
        Assert.Equal("9P2000", n.ResultString(n.Vm.Layout.WordBytes));
        n.Ref(0, fd); n.Word(1, -5); n.Invoke("fversion");
        Assert.Equal(8192, n.ResultWord());

        n.String(0, "boom"); n.Invoke("werrstr");
        Assert.Equal(0, n.ResultWord());
        Assert.Equal("boom", n.Vm.LastError);
        n.NilRef(0); n.Invoke("werrstr");
        Assert.Equal(0, n.ResultWord());
        Assert.Equal("", n.Vm.LastError);

        n.Invoke("dial");
        Assert.Equal(-1, n.ResultWord());
        Assert.Equal("dial: not supported in the in-memory Sys", n.Vm.LastError);
    }

    private static int CallNoArgs(NativeInvoker n, string name)
    {
        n.Invoke(name);
        return n.ResultWord();
    }

    [Theory]
    [InlineData("fail:bye", 1, "fail:bye", "fail:bye")]
    [InlineData("oops", 0, "oops", "oops")]
    [InlineData("", 0, "kept", "")]
    [InlineData(null, 0, "kept", null)]
    public void Exit_sets_vm_status_and_last_error(string? why, int code, string lastError, string? message)
    {
        var n = New();
        n.Vm.LastError = "kept";
        if (why is null) n.NilRef(0); else n.String(0, why);
        n.Invoke("exit");
        Assert.Equal(lastError, n.Vm.LastError);
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        Assert.Equal(code, (int)typeof(DisVm).GetField("_exitCode", flags)!.GetValue(n.Vm)!);
        Assert.Equal(message, (string?)typeof(DisVm).GetField("_exitMessage", flags)!.GetValue(n.Vm));
        Assert.True((bool)typeof(DisVm).GetField("_halted", flags)!.GetValue(n.Vm)!);
    }

    [Theory]
    [InlineData(WordSize.Bits32, "sleepmem32.dis")]
    [InlineData(WordSize.Bits64, "sleepmem64.dis")]
    public void Sleep_and_millisec_drive_virtual_time(WordSize ws, string fixture)
    {
        var output = new StringWriter();
        var vm = new DisVm(ws, output);
        vm.RegisterNativeModule(SysMemoryNative.Create(output));
        var module = DisModule.Load(Path.Combine(AppContext.BaseDirectory, "fixtures", "sys", fixture), ws);
        var result = vm.Run(module, 100_000, ["sleepmem"]);
        Assert.True(result.ExitCode == 0, result.ExitMessage + output.ToString());
        Assert.Equal("sleepret 0\ndelta 10\nnegret 0\nneg 0\n", output.ToString());
    }
}
