using DisVM;

namespace DisVM.Tests;

public sealed partial class SysNativeHostTests
{
    private sealed class Box : IDisposable
    {
        public string Root { get; }
        public StringWriter Output { get; } = new();
        public Stream Input { get; }
        public NativeInvoker N { get; }
        private readonly bool _owned;

        public Box(WordSize ws = WordSize.Bits64, Stream? input = null, string? root = null)
        {
            if (root is null)
            {
                Root = Directory.CreateTempSubdirectory("disvm-sys-").FullName;
                _owned = true;
            }
            else
            {
                Root = root;
                _owned = false;
            }
            Input = input ?? new MemoryStream();
            N = new NativeInvoker(SysNative.Create(Output, Root, Input), ws, Output);
        }

        public string P(string rel) => Path.Combine(Root, rel.TrimStart('/'));

        public void WriteFile(string rel, string text)
        {
            string p = P(rel);
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, text);
        }

        public string ReadFile(string rel) => File.ReadAllText(P(rel));

        public int Open(string path, int mode)
        {
            N.String(0, path); N.Word(1, mode); N.Invoke("open");
            return N.ResultHandle();
        }

        public int Create(string path, int mode, int perm = 0)
        {
            N.String(0, path); N.Word(1, mode); N.Word(2, perm); N.Invoke("create");
            return N.ResultHandle();
        }

        public void Dispose()
        {
            if (_owned) try { Directory.Delete(Root, true); } catch { }
        }
    }

    private static void WriteFd(NativeInvoker n, int fdHandle, byte[] data, int count)
    {
        n.Handle(0, fdHandle); n.ByteArray(1, data); n.Word(2, count); n.Invoke("write");
    }

    private static byte[] ReadFd(NativeInvoker n, int fdHandle, int count)
    {
        var arr = n.ByteArray(1, length: Math.Max(count, 0));
        n.Handle(0, fdHandle); n.Word(2, count); n.Invoke("read");
        int got = n.ResultWord();
        return got <= 0 ? Array.Empty<byte>() : arr.Data[..got];
    }

    [Fact]
    public void Sandbox_paths_slashes_and_escape_errors()
    {
        using var b = new Box();
        b.WriteFile("data/hello.txt", "hello");
        int h = b.Open("//data\\hello.txt", 0);
        Assert.True(h >= 0);
        Assert.Equal("", b.N.Vm.LastError);
        Assert.Equal("hello", System.Text.Encoding.UTF8.GetString(ReadFd(b.N, h, 10)));

        int nested = b.Open("/data/./x/../hello.txt", 0);
        Assert.True(nested >= 0);
        Assert.Equal("hello", System.Text.Encoding.UTF8.GetString(ReadFd(b.N, nested, 10)));

        Assert.Equal(-1, b.Open("/../outside", 0));
        Assert.Equal("path escapes sandbox: /../outside", b.N.Vm.LastError);
        Assert.Equal(-1, b.Create("/../outside", 0));
        Assert.Equal("path escapes sandbox: /../outside", b.N.Vm.LastError);
        b.N.String(0, "/../outside"); b.N.Invoke("remove");
        Assert.Equal(-1, b.N.ResultWord());
        Assert.Equal("path escapes sandbox: /../outside", b.N.Vm.LastError);
        b.N.String(0, "/../outside"); b.N.Invoke("stat");
        Assert.Equal(-1, b.N.ResultWord());
        Assert.Equal("path escapes sandbox: /../outside", b.N.Vm.LastError);
    }

    [Fact]
    public void Open_create_modes_directories_truncation_and_errors()
    {
        using var b = new Box();
        b.WriteFile("f", "abcdef");
        Directory.CreateDirectory(b.P("dir"));
        var n = b.N;

        int read = b.Open("/f", 0);
        var rfd = n.ResultFd();
        Assert.Equal(3, rfd.Fd); Assert.True(rfd.Readable); Assert.False(rfd.Writable); Assert.NotNull(rfd.Stream);
        int write = b.Open("/f", SysNative.OWRITE);
        var wfd = n.ResultFd();
        Assert.Equal(4, wfd.Fd); Assert.False(wfd.Readable); Assert.True(wfd.Writable);
        int rdwr = b.Open("/f", SysNative.ORDWR);
        var rwfd = n.ResultFd();
        Assert.Equal(5, rwfd.Fd); Assert.True(rwfd.Readable); Assert.True(rwfd.Writable);

        // OTRUNC only truncates when the file stream is writable.
        int tRead = b.Open("/f", SysNative.OTRUNC | SysNative.OREAD);
        Assert.True(tRead >= 0);
        Assert.Equal("abcdef", b.ReadFile("f"));
        int tOrd = b.Open("/f", SysNative.ORDWR);
        Assert.True(tOrd >= 0);
        Assert.Equal("abcdef", b.ReadFile("f"));
        int tWrite = b.Open("/f", SysNative.OTRUNC | SysNative.OWRITE);
        Assert.True(tWrite >= 0);
        Assert.Equal("", b.ReadFile("f"));

        int dir = b.Open("/dir", 0);
        Assert.True(dir >= 0);
        var dfd = n.ResultFd();
        Assert.NotNull(dfd.Directory);
        Assert.True(dfd.Readable); Assert.False(dfd.Writable);
        Assert.Equal("", n.Vm.LastError);
        Assert.Equal(-1, b.Open("/dir", SysNative.OWRITE));
        Assert.Equal("/dir: is a directory", n.Vm.LastError);
        Assert.Equal(-1, b.Open("/dir", SysNative.ORDWR));
        Assert.Equal("/dir: is a directory", n.Vm.LastError);

        Assert.Equal(-1, b.Open("/missing", 0));
        Assert.Contains("missing", n.Vm.LastError);
        Assert.Equal(-1, b.Open("/dir/child/missing", 0));

        int created = b.Create("/new.bin", 2, 0x1a4);
        Assert.True(created >= 0);
        var cfd = n.ResultFd();
        Assert.True(cfd.Readable); Assert.True(cfd.Writable); Assert.NotNull(cfd.Stream);
        Assert.Equal(0L, new FileInfo(b.P("new.bin")).Length);
        WriteFd(n, created, System.Text.Encoding.UTF8.GetBytes("data"), 4);
        Assert.Equal(4, n.ResultWord());
        Assert.Equal("data", b.ReadFile("new.bin"));
        int recreated = b.Create("/new.bin", 0);
        Assert.True(recreated >= 0);
        Assert.Equal("", b.ReadFile("new.bin"));

        n.String(0, null!); n.Word(1, 0);
        Assert.Equal("Sys->open: nil path", Assert.Throws<DisRuntimeException>(() => n.Invoke("open")).Message);
        Assert.Equal("Sys->create: nil path", Assert.Throws<DisRuntimeException>(() => { n.String(0, null!); n.Word(1, 0); n.Word(2, 0); n.Invoke("create"); }).Message);

        // Bad parent path error is returned, not thrown.
        Assert.Equal(-1, b.Create("/no/such/dir/f", 0));
        Assert.NotEqual("", n.Vm.LastError);
    }

    [Fact]
    public void Read_write_seek_pread_pwrite_readn_and_close_on_host_files()
    {
        using var b = new Box();
        var n = b.N;
        int h = b.Create("/rw", 2);
        var fd = n.ResultFd();
        byte[] abcdef = System.Text.Encoding.UTF8.GetBytes("abcdef");
        WriteFd(n, h, abcdef, 6);
        Assert.Equal(6, n.ResultWord());

        // n == 0 is a no-op; negative and overlong values clamp to the array length.
        n.Handle(0, h); n.ByteArray(1, length: 1); n.Word(2, 0); n.Invoke("write");
        Assert.Equal(0, n.ResultWord());
        n.Handle(0, h); fd.Stream!.Seek(0, SeekOrigin.Begin);
        WriteFd(n, h, System.Text.Encoding.UTF8.GetBytes("ZZ"), -1);
        Assert.Equal(2, n.ResultWord());
        n.Handle(0, h); n.ByteArray(1, length: 3); n.Word(2, 0); n.Invoke("read");
        Assert.Equal(0, n.ResultWord());
        Assert.Equal("ZZcdef", b.ReadFile("rw"));

        // Reset content through Create and test seeks.
        int h2 = b.Create("/rw2", 2);
        WriteFd(n, h2, abcdef, 6);
        n.Handle(0, h2); n.Big(1, 2); n.Word(2, 0); n.Invoke("seek");
        Assert.Equal(2L, n.ResultBig());
        n.Handle(0, h2); n.Big(1, 3); n.Word(2, 1); n.Invoke("seek");
        Assert.Equal(5L, n.ResultBig());
        n.Handle(0, h2); n.Big(1, -2); n.Word(2, 2); n.Invoke("seek");
        Assert.Equal(4L, n.ResultBig());
        n.Handle(0, h2); n.Big(1, 100); n.Word(2, 2); n.Invoke("seek");
        Assert.Equal(106L, n.ResultBig());
        n.Handle(0, h2); n.Big(1, 0); n.Word(2, 0); n.Invoke("seek");
        Assert.Equal(0L, n.ResultBig());

        // Readn, pread and pwrite, including clamping and invalid arguments.
        var outArr = n.ByteArray(1, length: 10);
        n.Handle(0, h2); n.Word(2, 10); n.Invoke("readn");
        Assert.Equal(6, n.ResultWord());
        Assert.Equal("abcdef", System.Text.Encoding.UTF8.GetString(outArr.Data, 0, 6));
        n.Handle(0, h2); n.Word(2, 0); n.Invoke("readn");
        Assert.Equal(0, n.ResultWord());
        n.Handle(0, h2); n.Word(2, -1); n.Invoke("readn");
        Assert.Equal(0, n.ResultWord());

        n.Handle(0, h2); n.Big(1, 2); n.Word(2, 0); n.Invoke("seek");
        var p = n.ByteArray(1, length: 3);
        n.Handle(0, h2); n.Word(2, 3); n.Big(3, 0); n.Invoke("pread");
        Assert.Equal(3, n.ResultWord());
        Assert.Equal("abc", System.Text.Encoding.UTF8.GetString(p.Data));
        // Position is restored after pread.
        n.Handle(0, h2); n.Big(1, 0); n.Word(2, 1); n.Invoke("seek");
        Assert.Equal(2L, n.ResultBig());

        n.Handle(0, h2); n.ByteArray(1, System.Text.Encoding.UTF8.GetBytes("QQ")); n.Word(2, 2); n.Big(3, 1); n.Invoke("pwrite");
        Assert.Equal(2, n.ResultWord());
        Assert.Equal("aQQdef", b.ReadFile("rw2"));
        n.Handle(0, h2); n.Big(1, 0); n.Word(2, 1); n.Invoke("seek");
        Assert.Equal(2L, n.ResultBig());
        n.Handle(0, h2); n.ByteArray(1, length: 6); n.Word(2, -1); n.Big(3, 0); n.Invoke("pread");
        Assert.Equal(6, n.ResultWord());
        n.Handle(0, h2); n.ByteArray(1, System.Text.Encoding.UTF8.GetBytes("PP")); n.Word(2, -1); n.Big(3, 0); n.Invoke("pwrite");
        Assert.Equal(2, n.ResultWord());

        // Readn/pread/pwrite invalid fd or buffer.
        foreach (string fn in new[] { "readn", "pread", "pwrite" })
        {
            n.NilRef(0); n.ByteArray(1, length: 2); n.Word(2, 2); n.Big(3, 0); n.Invoke(fn);
            Assert.Equal(-1, n.ResultWord());
            n.Handle(0, h2); n.NilRef(1); n.Word(2, 2); n.Big(3, 0); n.Invoke(fn);
            Assert.Equal(-1, n.ResultWord());
        }
        n.NilRef(0); n.ByteArray(1, length: 2); n.Word(2, 2); n.Invoke("read");
        Assert.Equal(-1, n.ResultWord());
        n.Handle(0, h2); n.NilRef(1); n.Word(2, 2);
        Assert.Equal("Sys->read: bad buffer", Assert.Throws<DisRuntimeException>(() => n.Invoke("read")).Message);
        n.Handle(0, h2); n.NilRef(1); n.Word(2, 2);
        Assert.Equal("Sys->write: bad buffer", Assert.Throws<DisRuntimeException>(() => n.Invoke("write")).Message);
        n.NilRef(0); n.ByteArray(1, length: 2); n.Word(2, 2);
        Assert.Equal("Sys->write: bad fd", Assert.Throws<DisRuntimeException>(() => n.Invoke("write")).Message);

        // Directory descriptor Read returns -1; regular file Dirread returns empty.
        int dir = b.Open("/", 0);
        n.Handle(0, dir); n.ByteArray(1, length: 2); n.Word(2, 2); n.Invoke("read");
        Assert.Equal(-1, n.ResultWord());
        n.Handle(0, h2); n.Invoke("dirread");
        Assert.Equal(0, n.ResultWord());
        Assert.Equal(-1, n.ResultHandle(n.Vm.Layout.WordBytes));

        // Writer path (fildes 1) and streamless fildes 3.
        n.Word(0, 1); n.Invoke("fildes");
        int fd1 = n.ResultHandle();
        n.Handle(0, fd1); n.ByteArray(1, System.Text.Encoding.UTF8.GetBytes("out")); n.Word(2, 3); n.Invoke("write");
        Assert.Equal(3, n.ResultWord());
        Assert.Equal("out", b.Output.ToString());
        n.Word(0, 3); n.Invoke("fildes");
        int fd3 = n.ResultHandle();
        n.Handle(0, fd3); n.ByteArray(1, System.Text.Encoding.UTF8.GetBytes("zz")); n.Word(2, 2); n.Invoke("write");
        Assert.Equal(2, n.ResultWord());

        // Close valid fd disposes the stream; closing a nil descriptor fails.
        n.Handle(0, h); n.Invoke("close");
        Assert.Equal(0, n.ResultWord());
        Assert.Throws<ObjectDisposedException>(() => fd.Stream!.ReadByte());
        n.NilRef(0); n.Invoke("close");
        Assert.Equal(-1, n.ResultWord());
        n.Word(0, 1); n.Invoke("fildes");
        n.Handle(0, n.ResultHandle()); n.Invoke("close");
        Assert.Equal(0, n.ResultWord());
    }

    private sealed class NonSeekStream : Stream
    {
        private readonly MemoryStream _inner;
        public NonSeekStream(byte[] initial)
        {
            _inner = new MemoryStream();
            _inner.Write(initial, 0, initial.Length);
            _inner.Position = 0;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => _inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);
        public byte[] Bytes => _inner.ToArray();
        public void Rewind() => _inner.Position = 0;
    }

    private sealed class ChunkStream : Stream
    {
        private readonly byte[] _data;
        private int _pos;
        public ChunkStream(byte[] data) => _data = data;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => _data.Length;
        public override long Position { get => _pos; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_pos >= _data.Length || count <= 0) return 0;
            buffer[offset] = _data[_pos++];
            return 1;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public void Non_seekable_streams_seek_pread_pwrite_and_chunked_readn()
    {
        var input = new NonSeekStream(System.Text.Encoding.UTF8.GetBytes("abc"));
        using var b = new Box(input: input);
        var n = b.N;
        n.Word(0, 0); n.Invoke("fildes");
        int fd0 = n.ResultHandle();
        var fd = n.ResultFd();
        Assert.Same(input, fd.Stream);
        Assert.False(fd.Stream!.CanSeek);

        var arr = n.ByteArray(1, length: 3);
        n.Handle(0, fd0); n.Word(2, 3); n.Invoke("read");
        Assert.Equal(3, n.ResultWord());
        Assert.Equal("abc", System.Text.Encoding.UTF8.GetString(arr.Data));

        n.Handle(0, fd0); n.Big(1, 0); n.Word(2, 0); n.Invoke("seek");
        Assert.Equal(-1L, n.ResultBig());

        // Pread/Pwrite cannot seek; they use the current position.
        input.Rewind();
        var p = n.ByteArray(1, length: 3);
        n.Handle(0, fd0); n.Word(2, 3); n.Big(3, 0); n.Invoke("pread");
        Assert.Equal(3, n.ResultWord());
        Assert.Equal("abc", System.Text.Encoding.UTF8.GetString(p.Data));
        var w = n.ByteArray(1, System.Text.Encoding.UTF8.GetBytes("ZZ"));
        n.Handle(0, fd0); n.Word(2, 2); n.Big(3, 0); n.Invoke("pwrite");
        Assert.Equal(2, n.ResultWord());
        Assert.Equal("abcZZ", System.Text.Encoding.UTF8.GetString(input.Bytes));

        // Readn on a stream that returns one byte per Read.
        var chunk = new ChunkStream(new byte[] { 1, 2, 3, 4 });
        using var b2 = new Box(input: chunk);
        var n2 = b2.N;
        n2.Word(0, 0); n2.Invoke("fildes");
        var cfd = n2.ResultHandle();
        var dest = n2.ByteArray(1, new byte[] { 9, 9, 9, 9, 9, 9 });
        var slice = n2.Vm.Heap.AllocateSlice(dest, 1, 4);
        n2.Handle(0, cfd); n2.Ref(1, slice); n2.Word(2, 3); n2.Invoke("readn");
        Assert.Equal(3, n2.ResultWord());
        Assert.Equal(new byte[] { 9, 1, 2, 3, 9, 9 }, dest.Data);
    }

    [Fact]
    public void Seek_pread_pwrite_restore_seekable_positions_and_errors()
    {
        using var b = new Box();
        var n = b.N;
        int h = b.Create("/p", 2);
        WriteFd(n, h, System.Text.Encoding.UTF8.GetBytes("abcdef"), 6);
        n.Handle(0, h); n.Big(1, 2); n.Word(2, 0); n.Invoke("seek");
        var arr = n.ByteArray(1, length: 2);
        n.Handle(0, h); n.Word(2, 2); n.Big(3, 4); n.Invoke("pread");
        Assert.Equal(2, n.ResultWord());
        Assert.Equal("ef", System.Text.Encoding.UTF8.GetString(arr.Data));
        n.Handle(0, h); n.Big(1, 0); n.Word(2, 1); n.Invoke("seek");
        Assert.Equal(2L, n.ResultBig());

        n.Handle(0, h); n.ByteArray(1, System.Text.Encoding.UTF8.GetBytes("XY")); n.Word(2, 2); n.Big(3, 0); n.Invoke("pwrite");
        Assert.Equal(2, n.ResultWord());
        n.Handle(0, h); n.Big(1, 0); n.Word(2, 1); n.Invoke("seek");
        Assert.Equal(2L, n.ResultBig());
        Assert.Equal("XYcdef", b.ReadFile("p"));

        // Invalid seek/pre/pwrite requests.
        n.NilRef(0); n.Big(1, 0); n.Word(2, 0); n.Invoke("seek");
        Assert.Equal(-1L, n.ResultBig());
        n.Word(0, 1); n.Invoke("fildes");
        int fd1 = n.ResultHandle();
        n.Handle(0, fd1); n.Big(1, 0); n.Word(2, 0); n.Invoke("seek");
        Assert.Equal(-1L, n.ResultBig());
        n.Handle(0, fd1); n.Word(2, 2); n.Big(3, 0); n.Invoke("pread");
        Assert.Equal(-1, n.ResultWord());
        n.Handle(0, fd1); n.ByteArray(1, length: 1); n.Word(2, 1); n.Big(3, 0); n.Invoke("pwrite");
        Assert.Equal(-1, n.ResultWord());
        var orphan = n.Vm.Heap.NewFd(77, true, true);
        n.Ref(0, orphan); n.Big(1, 0); n.Word(2, 0); n.Invoke("seek");
        Assert.Equal(-1L, n.ResultBig());
    }
}

public sealed partial class SysNativeHostTests
{
    private static ulong Fnv(string path)
    {
        ulong q = 14695981039346656037UL;
        foreach (char c in path) { q ^= c; q *= 1099511628211UL; }
        return q;
    }

    private static int DirAt(NativeInvoker n) => (0 + n.Vm.Layout.WordBytes + 7) & ~7;

    private static void AssertDir(NativeInvoker n, byte[] buf, int at, string name, long? length = null,
        bool? isDir = null, string? hostForQid = null)
    {
        int w = n.Vm.Layout.WordBytes;
        string Get(int off) => ((DisString)n.Vm.Heap.Resolve(n.Vm.Layout.ReadHandle(buf, at + off))!).ToString();
        Assert.Equal(name, Get(0));
        Assert.Equal(Environment.UserName, Get(w));
        Assert.Equal(Environment.UserName, Get(2 * w));
        Assert.Equal(Environment.UserName, Get(3 * w));
        if (length is long len) Assert.Equal(len, w == 8 ? n.Vm.Layout.ReadBig(buf, at + 80) : n.Vm.Layout.ReadBig(buf, at + 48));
        if (isDir is bool dir)
        {
            Assert.Equal(dir ? 0x80 : 0, w == 8 ? n.Vm.Layout.ReadWord(buf, at + 48) : n.Vm.Layout.ReadWord(buf, at + 28));
            Assert.Equal((uint)(dir ? 0x800001ffu : 0x1a4u), (uint)(w == 8 ? n.Vm.Layout.ReadWord(buf, at + 56) : n.Vm.Layout.ReadWord(buf, at + 32)));
        }
        if (hostForQid is not null)
        {
            ulong q = Fnv(hostForQid);
            Assert.Equal((long)q, w == 8 ? n.Vm.Layout.ReadBig(buf, at + 32) : n.Vm.Layout.ReadBig(buf, at + 16));
        }
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Stat_and_fstat_report_all_dir_fields_and_errors(WordSize ws)
    {
        using var b = new Box(ws);
        var n = b.N;
        var fixedTime = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        b.WriteFile("f.txt", "1234567");
        File.SetLastWriteTimeUtc(b.P("f.txt"), fixedTime);
        Directory.CreateDirectory(b.P("dir"));
        b.WriteFile("dir/b.txt", "bb");
        b.WriteFile("dir/a.txt", "a");
        Directory.CreateDirectory(b.P("dir/sub"));
        Directory.SetLastWriteTimeUtc(b.P("dir"), fixedTime);
        long seconds = new DateTimeOffset(fixedTime).ToUnixTimeSeconds();

        string hostFile = Path.GetFullPath(b.P("f.txt"));
        n.String(0, "/f.txt"); n.Invoke("stat");
        Assert.Equal(0, n.ResultWord());
        Assert.Equal("", n.Vm.LastError);
        int at = DirAt(n);
        AssertDir(n, n.Result, at, "f.txt", 7, false, hostFile);
        if (ws == WordSize.Bits64)
        {
            Assert.Equal((int)seconds, n.Vm.Layout.ReadWord(n.Result, at + 40));
            Assert.Equal((int)seconds, n.Vm.Layout.ReadWord(n.Result, at + 64));
            Assert.Equal((int)seconds, n.Vm.Layout.ReadWord(n.Result, at + 72));
            Assert.Equal(0, n.Vm.Layout.ReadWord(n.Result, at + 88));
            Assert.Equal(0, n.Vm.Layout.ReadWord(n.Result, at + 96));
        }
        else
        {
            Assert.Equal((int)seconds, n.Vm.Layout.ReadWord(n.Result, at + 24));
            Assert.Equal((int)seconds, n.Vm.Layout.ReadWord(n.Result, at + 36));
            Assert.Equal((int)seconds, n.Vm.Layout.ReadWord(n.Result, at + 40));
            Assert.Equal(0, n.Vm.Layout.ReadWord(n.Result, at + 56));
            Assert.Equal(0, n.Vm.Layout.ReadWord(n.Result, at + 60));
        }

        string hostDir = Path.GetFullPath(b.P("dir"));
        n.String(0, "/dir"); n.Invoke("stat");
        Assert.Equal(0, n.ResultWord());
        AssertDir(n, n.Result, at, "dir", 0, true, hostDir);

        int h = b.Open("/f.txt", 0);
        n.Handle(0, h); n.Invoke("fstat");
        Assert.Equal(0, n.ResultWord());
        AssertDir(n, n.Result, at, "f.txt", 7, false, hostFile);

        int dh = b.Open("/dir", 0);
        n.Handle(0, dh); n.Invoke("fstat");
        Assert.Equal(0, n.ResultWord());
        AssertDir(n, n.Result, at, ".", 0, true, hostDir);

        n.String(0, "/missing"); n.Invoke("stat");
        Assert.Equal(-1, n.ResultWord());
        Assert.Equal("/missing: does not exist", n.Vm.LastError);

        // Orphan descriptor without host path uses /proc/self/fd fallback or reports error.
        var orphan = n.Vm.Heap.NewFd(0, true, true);
        n.Ref(0, orphan); n.Invoke("fstat");
        if (n.ResultWord() == 0)
            AssertDir(n, n.Result, at, "/fd/0", null, false);
        else
            Assert.False(string.IsNullOrEmpty(n.Vm.LastError));
        var missingFd = n.Vm.Heap.NewFd(99999, true, true);
        n.Ref(0, missingFd); n.Invoke("fstat");
        Assert.Equal(-1, n.ResultWord());
        Assert.False(string.IsNullOrEmpty(n.Vm.LastError));
    }

    private static void OpenDirread(NativeInvoker n, int fdHandle)
    {
        n.Handle(0, fdHandle); n.Invoke("dirread");
    }

    private static List<(string Name, bool Dir, long Length)> DirEntries(NativeInvoker n, out int count, out int handle)
    {
        count = n.ResultWord();
        int w = n.Vm.Layout.WordBytes;
        handle = n.ResultHandle(w);
        var list = new List<(string, bool, long)>();
        if (count == 0) return list;
        var arr = (DisArray)n.Vm.Heap.Resolve(handle)!;
        Assert.Equal(-1, arr.ElementType.Id);
        int stride = w == 8 ? 104 : 64;
        for (int i = 0; i < count; i++)
        {
            int at = i * stride;
            string name = ((DisString)n.Vm.Heap.Resolve(n.Vm.Layout.ReadHandle(arr.Data, at))!).ToString();
            uint mode = (uint)n.Vm.Layout.ReadWord(arr.Data, at + (w == 8 ? 56 : 32));
            bool dir = (mode & 0x80000000u) != 0;
            long len = n.Vm.Layout.ReadBig(arr.Data, at + (w == 8 ? 80 : 48));
            list.Add((name, dir, len));
        }
        return list;
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Dirread_lists_dot_dotdot_sorted_children_and_advances(WordSize ws)
    {
        using var b = new Box(ws);
        var n = b.N;
        Directory.CreateDirectory(b.P("dir/sub"));
        b.WriteFile("dir/b.txt", "bb");
        b.WriteFile("dir/a.txt", "a");
        int h = b.Open("/dir", 0);
        OpenDirread(n, h);
        var entries = DirEntries(n, out int count, out int arrHandle);
        Assert.True(count >= 5);
        Assert.Equal(new[] { ".", "..", "a.txt", "b.txt", "sub" }, entries.Take(5).Select(e => e.Name).ToArray());
        Assert.True(entries[0].Dir);
        Assert.True(entries[1].Dir);
        Assert.False(entries[2].Dir);
        Assert.Equal(1L, entries[2].Length);
        Assert.Equal(2L, entries[3].Length);
        Assert.True(entries[4].Dir);

        OpenDirread(n, h);
        Assert.Equal(0, n.ResultWord());
        Assert.Equal(-1, n.ResultHandle(n.Vm.Layout.WordBytes));

        // Non-directory descriptors and invalid handles return empty.
        int fh = b.Open("/dir/a.txt", 0);
        OpenDirread(n, fh);
        Assert.Equal(0, n.ResultWord());
        n.NilRef(0); n.Invoke("dirread");
        Assert.Equal(0, n.ResultWord());
        Assert.Equal(-1, n.ResultHandle(n.Vm.Layout.WordBytes));
    }

    [Fact]
    public void Root_directory_dirread_and_stat_handle_null_parent_and_root_name()
    {
        using var b = new Box(root: "/");
        var n = b.N;
        int h = b.Open("/", 0);
        Assert.True(h >= 0);
        OpenDirread(n, h);
        var entries = DirEntries(n, out int count, out _);
        Assert.True(count >= 2);
        Assert.Equal(".", entries[0].Name);
        Assert.Equal(".", entries[1].Name);

        n.String(0, "/"); n.Invoke("stat");
        Assert.Equal(0, n.ResultWord());
        AssertDir(n, n.Result, DirAt(n), "/", 0, true);
    }

    [Fact]
    public void Bind_resolves_paths_flags_order_and_unmount_filters()
    {
        using var b = new Box();
        var n = b.N;
        b.WriteFile("real/a.txt", "realA");
        b.WriteFile("aliasx/file", "aliasx");
        b.WriteFile("one/x", "one");
        b.WriteFile("two/x", "two");
        b.WriteFile("three/x", "three");
        b.WriteFile("subfoo", "sf");
        b.WriteFile("sub/foo", "nested");
        Directory.CreateDirectory(b.P("sub"));

        void Bind(string from, string to, int flags)
        {
            n.String(0, from); n.String(1, to); n.Word(2, flags); n.Invoke("bind");
        }
        int BindRet(string from, string to, int flags) { Bind(from, to, flags); return n.ResultWord(); }
        int Unmount(string from, string to)
        {
            n.String(0, from); n.String(1, to); n.Invoke("unmount"); return n.ResultWord();
        }
        string ReadPath(string path)
        {
            int h = b.Open(path, 0);
            Assert.True(h >= 0, $"open {path} failed: {n.Vm.LastError}");
            return System.Text.Encoding.UTF8.GetString(ReadFd(n, h, 64));
        }

        Assert.Equal(0, BindRet("/real", "/alias", 0));
        Assert.Equal("", n.Vm.LastError);
        Assert.Equal("realA", ReadPath("/alias/a.txt"));
        int aliasDir = b.Open("/alias", 0);
        Assert.True(aliasDir >= 0);
        Assert.NotNull(n.ResultFd().Directory);
        Assert.Equal("aliasx", ReadPath("/aliasx/file"));

        Assert.Equal(0, BindRet("/sub", "/", 0));
        Assert.Equal("sf", ReadPath("/foo"));
        int rootDir = b.Open("/", 0);
        Assert.True(rootDir >= 0); // maps to /sub directory
        Assert.NotNull(n.ResultFd().Directory);
        Assert.Equal(0, Unmount("/sub", "/"));

        // flags 2 appends after existing binds; flags 0 replaces all binds to the same target.
        Assert.Equal(0, BindRet("/one", "/mix", 2));
        Assert.Equal(0, BindRet("/two", "/mix", 2));
        Assert.Equal("one", ReadPath("/mix/x"));
        Assert.Equal(0, BindRet("/three", "/mix", 0));
        Assert.Equal("three", ReadPath("/mix/x"));
        Assert.Equal(-1, Unmount("/one", "/mix"));
        Assert.Equal(0, Unmount("", "/mix"));
        Assert.Equal(-1, Unmount("", "/mix"));

        // Bind replacement clears older entries with the same target.
        Assert.Equal(0, BindRet("/one", "/dup", 2));
        Assert.Equal(0, BindRet("/two", "/dup", 2));
        Assert.Equal(0, BindRet("/three", "/dup", 0));
        Assert.Equal(-1, Unmount("/one", "/dup"));
        Assert.Equal(0, Unmount("", "/dup"));

        // Unmount matching by from-only and to-only and no-match result.
        Assert.Equal(0, BindRet("/one", "/u1", 0));
        Assert.Equal(0, BindRet("/two", "/u2", 0));
        Assert.Equal(0, Unmount("/one", ""));
        Assert.Equal(-1, Unmount("/one", ""));
        Assert.Equal(0, Unmount("", "/u2"));
        Assert.Equal(-1, Unmount("", "/u2"));

        // Empty paths and empty argument strings.
        Assert.Equal(-1, BindRet("", "/x", 0));
        Assert.Equal("bind: empty path", n.Vm.LastError);
        Assert.Equal(-1, BindRet("/x", "", 0));
        Assert.Equal("bind: empty path", n.Vm.LastError);
        n.NilRef(0); n.NilRef(1); n.Word(2, 0); n.Invoke("bind");
        Assert.Equal(-1, n.ResultWord());
        Assert.Equal("bind: empty path", n.Vm.LastError);
        n.String(0, ""); n.String(1, "/u2"); n.Invoke("unmount");
        Assert.Equal(-1, n.ResultWord());
    }

    [Fact]
    public void Remove_namespace_pctl_dup_dial_werrstr_fd2path_iounit_fversion_and_exit()
    {
        using var b = new Box();
        var n = b.N;
        b.WriteFile("gone.txt", "x");
        n.String(0, "/gone.txt"); n.Invoke("remove");
        Assert.Equal(0, n.ResultWord());
        Assert.False(File.Exists(b.P("gone.txt")));
        // File.Delete on a missing file still succeeds.
        n.String(0, "/gone.txt"); n.Invoke("remove");
        Assert.Equal(0, n.ResultWord());
        Directory.CreateDirectory(b.P("d"));
        n.String(0, "/d"); n.Invoke("remove");
        Assert.Equal(-1, n.ResultWord());
        Assert.False(string.IsNullOrEmpty(n.Vm.LastError));

        Assert.Equal(0, Call(n, "pctl"));
        Assert.Equal(0, Call(n, "chdir"));
        Assert.Equal(0, Call(n, "bind")); // empty paths handled above
        Assert.Equal(-1, Call(n, "mount"));
        Assert.Equal(-1, Call(n, "export"));
        Assert.Equal(-1, Call(n, "wstat"));
        Assert.Equal(-1, Call(n, "fwstat"));
        Assert.Equal(-1, Call(n, "stream"));
        Assert.Equal(-1, Call(n, "pipe"));

        var fd = n.Vm.Heap.NewFd(7, true, true);
        n.Ref(0, fd); n.Invoke("dup");
        Assert.Equal(7, n.ResultWord());
        n.NilRef(0); n.Invoke("dup");
        Assert.Equal(-1, n.ResultWord());

        n.Invoke("dial");
        Assert.Equal(-1, n.ResultWord());
        Assert.Equal("dial: not supported in DisVM", n.Vm.LastError);
        n.String(0, "err"); n.Invoke("werrstr");
        Assert.Equal(0, n.ResultWord());
        Assert.Equal("err", n.Vm.LastError);
        n.NilRef(0); n.Invoke("werrstr");
        Assert.Equal(0, n.ResultWord());
        Assert.Equal("", n.Vm.LastError);

        n.Ref(0, fd); n.Invoke("fd2path");
        Assert.Equal("/fd/7", n.ResultString());
        n.NilRef(0); n.Invoke("fd2path");
        Assert.Equal("/fd/-1", n.ResultString());
        n.Ref(0, fd); n.Invoke("iounit");
        Assert.Equal(8192, n.ResultWord());
        n.NilRef(0); n.Invoke("iounit");
        Assert.Equal(-1, n.ResultWord());

        foreach (var ws in new[] { WordSize.Bits32, WordSize.Bits64 })
        {
            using var fv = new Box(ws);
            var f = fv.N;
            var d = f.Vm.Heap.NewFd(4, true, true);
            f.NilRef(0); f.Word(1, 100); f.Invoke("fversion");
            Assert.Equal(-1, f.ResultWord());
            Assert.Equal(-1, f.ResultHandle(f.Vm.Layout.WordBytes));
            f.Ref(0, d); f.Word(1, 1234); f.Invoke("fversion");
            Assert.Equal(1234, f.ResultWord());
            Assert.Equal("9P2000", f.ResultString(f.Vm.Layout.WordBytes));
            f.Ref(0, d); f.Word(1, 0); f.Invoke("fversion");
            Assert.Equal(8192, f.ResultWord());
            f.Ref(0, d); f.Word(1, -2); f.Invoke("fversion");
            Assert.Equal(8192, f.ResultWord());
        }

        foreach (var (why, code, last, msg) in new[]
        {
            ("fail:bye", 1, "fail:bye", "fail:bye"),
            ("oops", 0, "oops", "oops"),
            ("", 0, "kept", ""),
            ((string?)null, 0, "kept", null),
        })
        {
            using var eb = new Box();
            var en = eb.N;
            en.Vm.LastError = "kept";
            if (why is null) en.NilRef(0); else en.String(0, why);
            en.Invoke("exit");
            Assert.Equal(last, en.Vm.LastError);
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            Assert.Equal(code, (int)typeof(DisVm).GetField("_exitCode", flags)!.GetValue(en.Vm)!);
            Assert.Equal(msg, (string?)typeof(DisVm).GetField("_exitMessage", flags)!.GetValue(en.Vm));
        }
    }

    private static int Call(NativeInvoker n, string name)
    {
        n.Invoke(name);
        return n.ResultWord();
    }

    [Fact]
    public void Pipe_connects_reader_and_writer_descriptors_and_validates_array()
    {
        using var b = new Box();
        var n = b.N;
        int w = n.Vm.Layout.WordBytes;
        var fds = n.TypedArray(0, w, 2);
        n.Invoke("pipe");
        Assert.Equal(0, n.ResultWord());
        int rh = n.Vm.Layout.ReadHandle(fds.Data, 0);
        int wh = n.Vm.Layout.ReadHandle(fds.Data, w);
        var reader = (DisFd)n.Vm.Heap.Resolve(rh)!;
        var writer = (DisFd)n.Vm.Heap.Resolve(wh)!;
        Assert.Equal(3, reader.Fd);
        Assert.Equal(4, writer.Fd);
        Assert.True(reader.Readable); Assert.False(reader.Writable); Assert.NotNull(reader.Stream);
        Assert.False(writer.Readable); Assert.True(writer.Writable); Assert.NotNull(writer.Stream);

        var data = System.Text.Encoding.UTF8.GetBytes("pipe");
        WriteFd(n, wh, data, data.Length);
        Assert.Equal(4, n.ResultWord());
        Assert.Equal("pipe", System.Text.Encoding.UTF8.GetString(ReadFd(n, rh, 4)));

        n.NilRef(0); n.Invoke("pipe");
        Assert.Equal(-1, n.ResultWord());
        var one = n.TypedArray(0, w, 1);
        n.Invoke("pipe");
        Assert.Equal(-1, n.ResultWord());
        var three = n.TypedArray(0, w, 3);
        n.Invoke("pipe");
        Assert.Equal(0, n.ResultWord());
    }
}
