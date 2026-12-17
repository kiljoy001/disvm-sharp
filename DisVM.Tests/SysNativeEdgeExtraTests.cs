using System.Text;
using DisVM;

namespace DisVM.Tests;

public sealed class SysNativeEdgeExtraTests
{
    private static NativeInvoker New(WordSize ws = WordSize.Bits64, StringWriter? output = null,
        string? root = null, Stream? stdin = null)
    {
        output ??= new StringWriter();
        root ??= Directory.CreateTempSubdirectory("disvm-sysedge-").FullName;
        return new NativeInvoker(SysNative.Create(output, root, stdin ?? new MemoryStream()), ws, output);
    }

    [Fact]
    public void Tokenize_default_delimiters_do_not_split_carriage_return()
    {
        var n = New();
        n.String(0, "a\rb c"); n.NilRef(1); n.Invoke("tokenize");
        Assert.Equal(2, n.ResultWord());
        var list = (DisList)n.Vm.Heap.Resolve(n.ResultHandle(n.Vm.Layout.WordBytes))!;
        Assert.Equal("a\rb", list.Head.AsString.ToString());
        Assert.Equal("c", list.Tail!.Head.AsString.ToString());
    }

    [Fact]
    public void Aprint_descriptor_id_and_dirread_descriptor_id_and_empty_resolution()
    {
        var n = New();
        n.String(0, "x"); n.Invoke("aprint");
        Assert.Equal(-1, n.ResultArray().ElementType.Id);
        var root = Directory.CreateTempSubdirectory("disvm-sysedge-dir-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, "a"), "1");
            var n2 = new NativeInvoker(SysNative.Create(TextWriter.Null, root, new MemoryStream()));
            n2.String(0, "/a"); n2.Word(1, 0); n2.Invoke("open");
            int fd = n2.ResultHandle();
            n2.Handle(0, fd); n2.Invoke("dirread");
            Assert.Equal(0, n2.ResultWord());
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void UtfBytes_char2byte_zero_and_slice_offsets()
    {
        var n = New();
        // ch 0 is ASCII NUL, not replacement.
        var buf = n.ByteArray(1, new byte[] { 0xAA, 0xAA, 0xAA });
        n.Word(0, 0); n.Ref(1, buf); n.Word(2, 1); n.Invoke("char2byte");
        Assert.Equal(1, n.ResultWord());
        Assert.Equal(0, buf.Data[1]);
        // ASCII at index 1 of a slice offset 1.
        var b2 = n.ByteArray(0, new byte[] { 0xAA, 0xAA, 0xAA, 0xAA });
        var s2 = n.Vm.Heap.AllocateSlice(b2, 1, 2);
        n.Word(0, (int)'Z'); n.Ref(1, s2); n.Word(2, 1); n.Invoke("char2byte");
        Assert.Equal(1, n.ResultWord());
        Assert.Equal(new byte[] { 0xAA, 0xAA, (byte)'Z', 0xAA }, b2.Data);
        // Two-byte UTF8 at slice index 1.
        var b3 = n.ByteArray(0, new byte[] { 0xAA, 0xAA, 0xAA, 0xAA, 0xAA });
        var s3 = n.Vm.Heap.AllocateSlice(b3, 1, 3);
        n.Word(0, 0x80); n.Ref(1, s3); n.Word(2, 1); n.Invoke("char2byte");
        Assert.Equal(2, n.ResultWord());
        Assert.Equal(new byte[] { 0xAA, 0xAA, 0xC2, 0x80, 0xAA }, b3.Data);
        // Four-byte UTF8 at slice index 1.
        var b4 = n.ByteArray(0, Enumerable.Repeat((byte)0xAA, 8).ToArray());
        var s4 = n.Vm.Heap.AllocateSlice(b4, 2, 5);
        n.Word(0, 0x1F600); n.Ref(1, s4); n.Word(2, 1); n.Invoke("char2byte");
        Assert.Equal(4, n.ResultWord());
        Assert.Equal(new byte[] { 0xAA, 0xAA, 0xAA, 0xF0, 0x9F, 0x98, 0x80, 0xAA }, b4.Data);

        // UtfBytes n == 0 and invalid lead / truncated boundaries.
        var u = n.ByteArray(0, Encoding.UTF8.GetBytes("abc"));
        n.Ref(0, u); n.Word(1, 0); n.Invoke("utfbytes"); Assert.Equal(0, n.ResultWord());
        n.Ref(0, u); n.Word(1, 3); n.Invoke("utfbytes"); Assert.Equal(3, n.ResultWord());
        n.Ref(0, u); n.Word(1, -1); n.Invoke("utfbytes"); Assert.Equal(3, n.ResultWord());
        n.Ref(0, u); n.Word(1, 99); n.Invoke("utfbytes"); Assert.Equal(3, n.ResultWord());
        // UtfBytes invalid array.
        n.NilRef(0); n.Word(1, 1); n.Invoke("utfbytes"); Assert.Equal(-1, n.ResultWord());
    }

    private sealed class FlushStream : MemoryStream
    {
        public int Flushes;
        public override void Flush() { Flushes++; base.Flush(); }
        public override bool CanSeek => false;
    }

    [Fact]
    public void Host_fd_sequence_strerror_flush_dir_fd_and_pipe_sequences()
    {
        string root = Directory.CreateTempSubdirectory("disvm-sysedge-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, "f"), "abc");
            Directory.CreateDirectory(Path.Combine(root, "d"));
            var output = new StringWriter();
            var stdin = new FlushStream();
            var n = new NativeInvoker(SysNative.Create(output, root, stdin));
            n.String(0, "/d"); n.Word(1, 0); n.Invoke("open");
            var d1 = n.ResultFd();
            Assert.Equal(3, d1.Fd);
            Assert.Equal("", n.Vm.LastError);
            n.String(0, "/d"); n.Word(1, 0); n.Invoke("open");
            Assert.Equal(4, n.ResultFd().Fd);
            n.String(0, "/c1"); n.Word(1, 2); n.Word(2, 0); n.Invoke("create");
            Assert.Equal(5, n.ResultFd().Fd);
            Assert.Equal("", n.Vm.LastError);
            n.String(0, "/c2"); n.Word(1, 2); n.Word(2, 0); n.Invoke("create");
            Assert.Equal(6, n.ResultFd().Fd);
            Assert.Equal("", n.Vm.LastError);

            // Write to stdin stream calls Flush.
            n.Word(0, 0); n.Invoke("fildes");
            int fd0 = n.ResultHandle();
            n.Handle(0, fd0); n.ByteArray(1, Encoding.UTF8.GetBytes("xy")); n.Word(2, 2); n.Invoke("write");
            Assert.Equal(2, n.ResultWord());
            Assert.Equal(1, stdin.Flushes);
            n.Ref(0, n.Vm.Heap.Resolve(fd0)!); n.Word(2, 2); n.Invoke("read");
            Assert.Equal(0, n.ResultWord());

            // Two pipe calls allocate strictly increasing fds.
            int w = n.Vm.Layout.WordBytes;
            var fds1 = n.TypedArray(0, w, 2); n.Invoke("pipe");
            var r1 = (DisFd)n.Vm.Heap.Resolve(n.Vm.Layout.ReadHandle(fds1.Data, 0))!;
            var wr1 = (DisFd)n.Vm.Heap.Resolve(n.Vm.Layout.ReadHandle(fds1.Data, w))!;
            Assert.True(wr1.Fd > r1.Fd);
            var fds2 = n.TypedArray(0, w, 2); n.Invoke("pipe");
            var r2 = (DisFd)n.Vm.Heap.Resolve(n.Vm.Layout.ReadHandle(fds2.Data, 0))!;
            Assert.True(r2.Fd > wr1.Fd);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Stat_orphan_descriptor_nil_and_error_sentinel()
    {
        string root = Directory.CreateTempSubdirectory("disvm-sysedge-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, "f"), "abcd");
            var n = new NativeInvoker(SysNative.Create(TextWriter.Null, root, new MemoryStream()));
            using var fs = File.OpenRead(Path.Combine(root, "f"));
            int rawFd = (int)fs.SafeFileHandle.DangerousGetHandle();
            var orphan = n.Vm.Heap.NewFd(rawFd, true, true);
            n.Ref(0, orphan); n.Invoke("fstat");
            Assert.Equal(0, n.ResultWord());
            int at = (0 + n.Vm.Layout.WordBytes + 7) & ~7;
            Assert.Equal($"/fd/{rawFd}", ((DisString)n.Vm.Heap.Resolve(n.Vm.Layout.ReadHandle(n.Result, at))!).ToString());
            Assert.Equal(new FileInfo($"/proc/{Environment.ProcessId}/fd/{rawFd}").Length,
                n.Vm.Layout.ReadBig(n.Result, at + 80));
            // Nil stat resolves the sandbox root directory.
            n.NilRef(0); n.Invoke("fstat");
            Assert.Equal(0, n.ResultWord());
            // Missing path returns -1 and error.
            n.String(0, "/missing"); n.Invoke("stat");
            Assert.Equal(-1, n.ResultWord());
            Assert.Equal("/missing: does not exist", n.Vm.LastError);
        }
        finally { Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData(WordSize.Bits32, 4)]
    [InlineData(WordSize.Bits64, 3)]
    public void Pread_pwrite_on_host_file_both_word_sizes(WordSize ws, int offSlot)
    {
        string root = Directory.CreateTempSubdirectory("disvm-sysedge-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, "f"), "abcdef");
            var n = new NativeInvoker(SysNative.Create(TextWriter.Null, root, new MemoryStream()), ws, TextWriter.Null);
            n.String(0, "/f"); n.Word(1, 2); n.Invoke("open");
            int h = n.ResultHandle();
            var arr = n.ByteArray(1, length: 2);
            n.Handle(0, h); n.Word(2, 2); n.Big(offSlot, 1); n.Invoke("pread");
            Assert.Equal(2, n.ResultWord());
            Assert.Equal("bc", Encoding.UTF8.GetString(arr.Data));
            n.Handle(0, h); n.ByteArray(1, Encoding.UTF8.GetBytes("XY")); n.Word(2, 2); n.Big(offSlot, 2); n.Invoke("pwrite");
            Assert.Equal(2, n.ResultWord());
            Assert.Equal("abXYef", File.ReadAllText(Path.Combine(root, "f")));
            n.Handle(0, h); n.ByteArray(1, length: 1); n.Word(2, 1); n.Big(offSlot, 0); n.Invoke("pread");
            Assert.Equal(1, n.ResultWord());
            n.Handle(0, h); n.ByteArray(1, length: 1); n.Word(2, 0); n.Big(offSlot, 0); n.Invoke("pwrite");
            Assert.Equal(0, n.ResultWord());
            // invalid requests
            n.NilRef(0); n.ByteArray(1, length: 1); n.Word(2, 1); n.Big(offSlot, 0); n.Invoke("pread");
            Assert.Equal(-1, n.ResultWord());
            n.NilRef(0); n.ByteArray(1, length: 1); n.Word(2, 1); n.Big(offSlot, 0); n.Invoke("pwrite");
            Assert.Equal(-1, n.ResultWord());
            n.Word(0, 1); n.Invoke("fildes");
            int fd1 = n.ResultHandle();
            n.Handle(0, fd1); n.Word(2, 1); n.Big(offSlot, 0); n.Invoke("pread");
            Assert.Equal(-1, n.ResultWord());
            n.Handle(0, fd1); n.ByteArray(1, length: 1); n.Word(2, 1); n.Big(offSlot, 0); n.Invoke("pwrite");
            Assert.Equal(-1, n.ResultWord());
        }
        finally { Directory.Delete(root, true); }
    }
}

public sealed class SysNativeClampCountTests
{
    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Sys_host_io_clamps_overlong_counts(WordSize ws)
    {
        string root = Directory.CreateTempSubdirectory("disvm-sysclamp-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, "f"), "abcd");
            var n = new NativeInvoker(SysNative.Create(TextWriter.Null, root, new MemoryStream()), ws, TextWriter.Null);
            n.String(0, "/f"); n.Word(1, 2); n.Invoke("open");
            int h = n.ResultHandle();
            int w = n.Vm.Layout.WordBytes;
            void Seek0() { n.Handle(0, h); n.Big(w == 4 ? 2 : 1, 0); n.Word(w == 4 ? 4 : 2, 0); n.Invoke("seek"); }
            var rb = n.ByteArray(1, length: 3);
            n.Handle(0, h); n.Word(2, 99); n.Invoke("read");
            Assert.Equal(3, n.ResultWord());
            Assert.Equal("abc", Encoding.UTF8.GetString(rb.Data));
            Seek0();
            rb = n.ByteArray(1, length: 3);
            n.Handle(0, h); n.Word(2, 99); n.Invoke("readn");
            Assert.Equal(3, n.ResultWord());
            rb = n.ByteArray(1, length: 3);
            n.Handle(0, h); n.Word(2, 99); n.Big(w == 4 ? 4 : 3, 0); n.Invoke("pread");
            Assert.Equal(3, n.ResultWord());
            n.Handle(0, h); n.ByteArray(1, Encoding.UTF8.GetBytes("XY")); n.Word(2, 99);
            n.Big(w == 4 ? 4 : 3, 0); n.Invoke("pwrite");
            Assert.Equal(2, n.ResultWord());
            Assert.Equal("XYcd", File.ReadAllText(Path.Combine(root, "f")));
            n.Handle(0, h); n.ByteArray(1, Encoding.UTF8.GetBytes("ZZ")); n.Word(2, 99); n.Invoke("write");
            Assert.Equal(2, n.ResultWord());
        }
        finally { Directory.Delete(root, true); }
    }
}

public sealed class SysNativeCoverageTests
{
    private sealed class CountingFlushStream : MemoryStream
    {
        public int Flushes;
        public override void Flush() { Flushes++; base.Flush(); }
    }

    [Fact]
    public void Fprint_nil_format_bind_unmount_nil_and_invalid_io_paths()
    {
        string root = Directory.CreateTempSubdirectory("disvm-syscov-").FullName;
        try
        {
            var output = new StringWriter();
            var n = new NativeInvoker(SysNative.Create(output, root, new MemoryStream()));
            // Fprint with nil format string prints nothing and returns 0.
            n.Word(0, 1); n.Invoke("fildes");
            int outFd = n.ResultHandle();
            n.Handle(0, outFd); n.NilRef(1); n.Invoke("fprint");
            Assert.Equal(0, n.ResultWord());
            Assert.Equal("", output.ToString());

            // Bind: only one nil side at a time.
            n.NilRef(0); n.String(1, "/x"); n.Word(2, 0); n.Invoke("bind");
            Assert.Equal(-1, n.ResultWord());
            Assert.Equal("bind: empty path", n.Vm.LastError);
            n.String(0, "/x"); n.NilRef(1); n.Word(2, 0); n.Invoke("bind");
            Assert.Equal(-1, n.ResultWord());
            Assert.Equal("bind: empty path", n.Vm.LastError);

            // Unmount: nil from or to acts as empty wildcard.
            n.String(0, "/a"); n.String(1, "/b"); n.Word(2, 2); n.Invoke("bind");
            Assert.Equal(0, n.ResultWord());
            n.NilRef(0); n.String(1, "/b"); n.Invoke("unmount");
            Assert.Equal(0, n.ResultWord());
            n.NilRef(0); n.String(1, "/b"); n.Invoke("unmount");
            Assert.Equal(-1, n.ResultWord());
            n.String(0, "/a"); n.String(1, "/b"); n.Word(2, 2); n.Invoke("bind");
            n.String(0, "/a"); n.NilRef(1); n.Invoke("unmount");
            Assert.Equal(0, n.ResultWord());
            n.String(0, "/a"); n.NilRef(1); n.Invoke("unmount");
            Assert.Equal(-1, n.ResultWord());
            // Unmount must respect the to target when several entries share a from path.
            n.String(0, "/a"); n.String(1, "/b"); n.Word(2, 2); n.Invoke("bind");
            n.String(0, "/a"); n.String(1, "/c"); n.Word(2, 2); n.Invoke("bind");
            n.String(0, "/a"); n.String(1, "/b"); n.Invoke("unmount");
            Assert.Equal(0, n.ResultWord());
            n.String(0, "/a"); n.String(1, "/c"); n.Invoke("unmount");
            Assert.Equal(0, n.ResultWord());
            // Remove with a nil path resolves to the sandbox root directory and fails safely.
            n.NilRef(0); n.Invoke("remove");
            Assert.Equal(-1, n.ResultWord());
            Assert.True(Directory.Exists(root));

            // Pwrite/readn on invalid handles, nil buffers, and stream-less descriptors.
            n.NilRef(0); n.ByteArray(1, length: 1); n.Word(2, 1); n.Big(3, 0); n.Invoke("pwrite");
            Assert.Equal(-1, n.ResultWord());
            var fd0 = n.Vm.Heap.NewFd(9, true, true);
            n.Ref(0, fd0); n.NilRef(1); n.Word(2, 1); n.Big(3, 0); n.Invoke("pwrite");
            Assert.Equal(-1, n.ResultWord());
            var noStream = n.Vm.Heap.NewFd(10, true, true);
            n.Ref(0, noStream); n.ByteArray(1, length: 1); n.Word(2, 1); n.Big(3, 0); n.Invoke("pwrite");
            Assert.Equal(-1, n.ResultWord());
            n.Ref(0, noStream); n.ByteArray(1, length: 1); n.Word(2, 1); n.Invoke("readn");
            Assert.Equal(-1, n.ResultWord());
            n.NilRef(0); n.ByteArray(1, length: 1); n.Word(2, 1); n.Invoke("readn");
            Assert.Equal(-1, n.ResultWord());

            // Pwrite flushes the stream and restores its seek position.
            var stream = new CountingFlushStream();
            var fd = n.Vm.Heap.NewFd(11, true, true, stream: stream);
            n.Ref(0, fd); n.ByteArray(1, Encoding.UTF8.GetBytes("ab")); n.Word(2, 2); n.Big(3, 0); n.Invoke("pwrite");
            Assert.Equal(2, n.ResultWord());
            Assert.True(stream.Flushes >= 1);
            Assert.Equal(0L, stream.Position);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Dirread_deleted_directory_catch_returns_empty_tuple()
    {
        string root = Directory.CreateTempSubdirectory("disvm-sysdel-").FullName;
        try
        {
            string dir = Path.Combine(root, "d");
            Directory.CreateDirectory(dir);
            var n = new NativeInvoker(SysNative.Create(TextWriter.Null, root, new MemoryStream()));
            n.String(0, "/d"); n.Word(1, 0); n.Invoke("open");
            int h = n.ResultHandle();
            Directory.Delete(dir);
            n.Handle(0, h); n.Invoke("dirread");
            Assert.Equal(0, n.ResultWord());
            Assert.Equal(-1, n.ResultHandle(n.Vm.Layout.WordBytes));
            Assert.False(string.IsNullOrEmpty(n.Vm.LastError));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Stat_orphan_qid_matches_fd_path_hash()
    {
        string root = Directory.CreateTempSubdirectory("disvm-sysqid-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, "f"), "x");
            var n = new NativeInvoker(SysNative.Create(TextWriter.Null, root, new MemoryStream()));
            using var fs = File.OpenRead(Path.Combine(root, "f"));
            int rawFd = (int)fs.SafeFileHandle.DangerousGetHandle();
            var orphan = n.Vm.Heap.NewFd(rawFd, true, true);
            n.Ref(0, orphan); n.Invoke("fstat");
            int w = n.Vm.Layout.WordBytes;
            int at = (w + 7) & ~7;
            ulong qid = 14695981039346656037UL;
            foreach (char c in $"/fd/{rawFd}") { qid ^= c; qid *= 1099511628211UL; }
            Assert.Equal((long)qid, n.Vm.Layout.ReadBig(n.Result, at + 32));
        }
        finally { Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData(WordSize.Bits32, "sleepmem32.dis")]
    [InlineData(WordSize.Bits64, "sleepmem64.dis")]
    public void SysNative_sleep_and_millisec_fixture(WordSize ws, string fixture)
    {
        var output = new StringWriter();
        string root = Directory.CreateTempSubdirectory("disvm-syssleep-").FullName;
        try
        {
            var vm = new DisVm(ws, output);
            vm.RegisterNativeModule(SysNative.Create(output, root, new MemoryStream()));
            var module = DisModule.Load(Path.Combine(AppContext.BaseDirectory, "fixtures", "sys", fixture), ws);
            var result = vm.Run(module, 100_000, ["sleepmem"]);
            Assert.True(result.ExitCode == 0, result.ExitMessage + output.ToString());
            Assert.Equal("sleepret 0\ndelta 10\nnegret 0\nneg 0\n", output.ToString());
        }
        finally { Directory.Delete(root, true); }
    }
}
