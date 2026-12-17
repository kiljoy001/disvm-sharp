using System.Globalization;
using System.Text;
using DisVM;

namespace DisVM.Tests;

public sealed class SysMemoryNativeExtraTests
{
    private static NativeInvoker New(WordSize ws = WordSize.Bits64, StringWriter? output = null,
        IEnumerable<KeyValuePair<string, byte[]>>? files = null)
    {
        var writer = output ?? new StringWriter();
        return new NativeInvoker(SysMemoryNative.Create(writer, files), ws, writer);
    }

    private static int Open(NativeInvoker n, string path, int mode)
    { n.String(0, path); n.Word(1, mode); n.Invoke("open"); return n.ResultHandle(); }
    private static int Create(NativeInvoker n, string path, int mode)
    { n.String(0, path); n.Word(1, mode); n.Invoke("create"); return n.ResultHandle(); }
    private static int WriteFd(NativeInvoker n, int fd, byte[] data, int count)
    { n.Handle(0, fd); n.ByteArray(1, data); n.Word(2, count); n.Invoke("write"); return n.ResultWord(); }

    [Fact]
    public void Clock_seed_content_and_fversion_fd2path_dial()
    {
        var n = New();
        long before = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        int h = Open(n, "/dev/time", 0);
        Assert.True(h >= 0);
        var arr = n.ByteArray(1, length: 40);
        n.Handle(0, h); n.Word(2, 40); n.Invoke("read");
        int got = n.ResultWord();
        Assert.True(got > 0);
        long stamp = long.Parse(Encoding.UTF8.GetString(arr.Data, 0, got), CultureInfo.InvariantCulture);
        long after = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Assert.InRange(stamp, (before - 1000) * 1000, (after + 1000) * 1000);
        Assert.True(stamp > 1_000_000_000_000L); // rejects microseconds / 1000 mutation

        var fd = (DisFd)n.Vm.Heap.Resolve(h)!;
        n.NilRef(0); n.Word(1, 123); n.Invoke("fversion");
        Assert.Equal(-1, n.ResultWord());
        Assert.Equal(-1, n.ResultHandle(n.Vm.Layout.WordBytes));
        n.Ref(0, fd); n.Word(1, 123); n.Invoke("fversion");
        Assert.Equal(123, n.ResultWord());
        Assert.Equal("9P2000", n.ResultString(n.Vm.Layout.WordBytes));
        n.Ref(0, fd); n.Word(1, -1); n.Invoke("fversion");
        Assert.Equal(8192, n.ResultWord());
    }

    [Fact]
    public void Create_modes_descriptor_flags_and_last_error()
    {
        var n = New();
        for (int mode = 0; mode < 3; mode++)
        {
            int h = Create(n, "/f" + mode, mode);
            Assert.True(h >= 0);
            Assert.Equal("", n.Vm.LastError);
            var fd = n.ResultFd();
            Assert.Equal(mode == 1 ? false : true, fd.Readable);
            Assert.Equal(mode == 0 ? false : true, fd.Writable);
        }
        int h2 = Create(n, "/f2", 4); // mode &3 == 0 behaves like OREAD
        Assert.True(n.ResultFd().Readable);
        Assert.False(n.ResultFd().Writable);
    }

    [Fact]
    public void Remove_nil_path_and_dup_fd_increment_and_root_normalization()
    {
        var n = New();
        int root = Create(n, "", 1);
        Assert.True(root >= 0);
        n.NilRef(0); n.Invoke("remove");
        Assert.Equal(0, n.ResultWord());
        Assert.Equal(-1, Open(n, "/", 0));
        Assert.Equal("/: does not exist", n.Vm.LastError);

        var n2 = New();
        int h = Create(n2, "/a/../b", 2);
        var fd = n2.ResultFd();
        Assert.Equal(3, fd.Fd);
        n2.Handle(0, h); n2.Invoke("dup");
        int dupFd = n2.ResultWord();
        Assert.Equal(4, dupFd);
        int next = Create(n2, "/next", 2);
        Assert.Equal(5, n2.ResultFd().Fd);
        Assert.True(n2.ResultHandle() >= 0);
        // Path with backslash and dots normalizes to the same node.
        Assert.True(Open(n2, "\\b", 0) >= 0);
    }

    [Fact]
    public void Write_sequential_position_writer_and_errors()
    {
        var output = new StringWriter();
        var n = New(output: output);
        n.Word(0, 1); n.Invoke("fildes");
        var writer = n.ResultFd();
        n.Ref(0, writer); n.ByteArray(1, Encoding.UTF8.GetBytes("hello")); n.Word(2, 5); n.Invoke("write");
        Assert.Equal(5, n.ResultWord());
        Assert.Equal("hello", output.ToString());
        n.Ref(0, writer); n.ByteArray(1, Encoding.UTF8.GetBytes("zz")); n.Word(2, 0); n.Invoke("write");
        Assert.Equal(0, n.ResultWord());
        Assert.Equal("hello", output.ToString());
        n.NilRef(0); n.ByteArray(1, new byte[] { 1 }); n.Word(2, 1);
        Assert.Equal("Sys->write: bad fd", Assert.Throws<DisRuntimeException>(() => n.Invoke("write")).Message);
        n.Ref(0, writer); n.NilRef(1); n.Word(2, 1);
        Assert.Equal("Sys->write: bad buffer", Assert.Throws<DisRuntimeException>(() => n.Invoke("write")).Message);
        var orphan = n.Vm.Heap.NewFd(99, true, true);
        n.Ref(0, orphan); n.ByteArray(1, new byte[] { 1 }); n.Word(2, 1); n.Invoke("write");
        Assert.Equal(-1, n.ResultWord());

        int h = Create(n, "/seq", 2);
        Assert.Equal(2, WriteFd(n, h, Encoding.UTF8.GetBytes("ab"), 2));
        Assert.Equal(2, WriteFd(n, h, Encoding.UTF8.GetBytes("cd"), -1)); // negative writes full array
        n.Handle(0, h); n.Invoke("fstat");
        Assert.Equal(4L, n.Vm.Layout.ReadBig(n.Result, (8 + 80)));
        n.Handle(0, h); n.Big(1, 0); n.Word(2, 0); n.Invoke("seek");
        var buf = n.ByteArray(1, length: 4);
        n.Handle(0, h); n.Word(2, 4); n.Invoke("read");
        Assert.Equal(4, n.ResultWord());
        Assert.Equal("abcd", Encoding.UTF8.GetString(buf.Data));
    }

    [Theory]
    [InlineData(WordSize.Bits32, 4)]
    [InlineData(WordSize.Bits64, 3)]
    public void Pread_pwrite_offsets_and_bitsize_alignment(WordSize ws, int offSlot)
    {
        var n = New(ws);
        int h = Create(n, "/rw", 2);
        Assert.Equal(3, n.ResultFd().Fd);
        Assert.Equal(6, WriteFd(n, h, Encoding.UTF8.GetBytes("abcdef"), 6));

        // Put a known byte at offset 2 using pwrite on the ABI big slot.
        n.Handle(0, h); n.ByteArray(1, Encoding.UTF8.GetBytes("XY")); n.Word(2, 2); n.Big(offSlot, 2); n.Invoke("pwrite");
        Assert.Equal(2, n.ResultWord());
        Assert.Equal("abXYef", Encoding.UTF8.GetString(ReadFile(n, h, 0, 6)));

        // Position after ReadFile is at EOF; rewind to 0, then pwrite must leave position at 0.
        n.Handle(0, h); n.Big(ws == WordSize.Bits32 ? 2 : 1, 0); n.Word(ws == WordSize.Bits32 ? 4 : 2, 0); n.Invoke("seek");
        var buf = n.ByteArray(1, length: 2);
        n.Handle(0, h); n.Word(2, 2); n.Invoke("read");
        Assert.Equal(2, n.ResultWord());
        Assert.Equal("ab", Encoding.UTF8.GetString(buf.Data));

        // Position now 2: pwrite at offset 4 must not move it.
        n.Handle(0, h); n.ByteArray(1, Encoding.UTF8.GetBytes("ZZ")); n.Word(2, 2); n.Big(offSlot, 4); n.Invoke("pwrite");
        Assert.Equal(2, n.ResultWord());
        var posBuf = n.ByteArray(1, length: 2);
        n.Handle(0, h); n.Word(2, 2); n.Invoke("read");
        Assert.Equal(2, n.ResultWord());
        Assert.Equal("XY", Encoding.UTF8.GetString(posBuf.Data));
        n.Handle(0, h); n.Big((ws == WordSize.Bits32 ? 2 : 1), 3); n.Word((ws == WordSize.Bits32 ? 4 : 2), 0); n.Invoke("seek");
        Assert.Equal(3L, n.ResultBig());
        var p = n.ByteArray(1, length: 2);
        n.Handle(0, h); n.Word(2, 2); n.Big(offSlot, 1); n.Invoke("pread");
        Assert.Equal(2, n.ResultWord());
        Assert.Equal("bX", Encoding.UTF8.GetString(p.Data));
        n.Handle(0, h); n.Big((ws == WordSize.Bits32 ? 2 : 1), 0); n.Word((ws == WordSize.Bits32 ? 4 : 2), 1); n.Invoke("seek");
        Assert.Equal(3L, n.ResultBig());

        // n == 0 and boundary offsets; int.MaxValue is rejected for both.
        n.Handle(0, h); n.ByteArray(1, length: 1); n.Word(2, 0); n.Big(offSlot, 0); n.Invoke("pread");
        Assert.Equal(0, n.ResultWord());
        n.Handle(0, h); n.ByteArray(1, length: 1); n.Word(2, 0); n.Big(offSlot, 0); n.Invoke("pwrite");
        Assert.Equal(0, n.ResultWord());
        n.Handle(0, h); n.ByteArray(1, length: 1); n.Word(2, 1); n.Big(offSlot, int.MaxValue); n.Invoke("pread");
        Assert.Equal(-1, n.ResultWord());
        n.Handle(0, h); n.ByteArray(1, length: 1); n.Word(2, 1); n.Big(offSlot, int.MaxValue); n.Invoke("pwrite");
        Assert.Equal(-1, n.ResultWord());
        n.Handle(0, h); n.ByteArray(1, length: 1); n.Word(2, 1); n.Big(offSlot, (long)int.MaxValue + 1); n.Invoke("pread");
        Assert.Equal(-1, n.ResultWord());
        n.Handle(0, h); n.ByteArray(1, length: 1); n.Word(2, 1); n.Big(offSlot, (long)int.MaxValue + 1); n.Invoke("pwrite");
        Assert.Equal(-1, n.ResultWord());
        n.Handle(0, h); n.ByteArray(1, length: 1); n.Word(2, 1); n.Big(offSlot, -1); n.Invoke("pread");
        Assert.Equal(-1, n.ResultWord());
        n.Handle(0, h); n.ByteArray(1, length: 1); n.Word(2, 1); n.Big(offSlot, -1); n.Invoke("pwrite");
        Assert.Equal(-1, n.ResultWord());

        // Invalid fd/buffer paths.
        foreach (string fn in new[] { "pread", "pwrite", "read", "readn" })
        {
            n.NilRef(0); n.ByteArray(1, length: 1); n.Word(2, 1); n.Big(offSlot, 0); n.Invoke(fn);
            Assert.Equal(-1, n.ResultWord());
            n.Handle(0, h); n.NilRef(1); n.Word(2, 1); n.Big(offSlot, 0); n.Invoke(fn);
            Assert.Equal(-1, n.ResultWord());
            var orphan = n.Vm.Heap.NewFd(999, true, true);
            n.Ref(0, orphan); n.ByteArray(1, length: 1); n.Word(2, 1); n.Big(offSlot, 0); n.Invoke(fn);
            Assert.Equal(-1, n.ResultWord());
        }

        // Pread at a different offset must not move the sequential position.
        n.Handle(0, h); n.Big(ws == WordSize.Bits32 ? 2 : 1, 5); n.Word(ws == WordSize.Bits32 ? 4 : 2, 0); n.Invoke("seek");
        Assert.Equal(5L, n.ResultBig());
        var check = n.ByteArray(1, length: 2);
        n.Handle(0, h); n.Word(2, 2); n.Big(offSlot, 1); n.Invoke("pread");
        Assert.Equal(2, n.ResultWord());
        Assert.Equal("bX", Encoding.UTF8.GetString(check.Data));
        var one = n.ByteArray(1, length: 1);
        n.Handle(0, h); n.Word(2, 1); n.Invoke("read");
        Assert.Equal(1, n.ResultWord());
        Assert.Equal("Z", Encoding.UTF8.GetString(one.Data));
    }

    private static byte[] ReadFile(NativeInvoker n, int fd, long off, int count)
    {
        int w = n.Vm.Layout.WordBytes;
        n.Handle(0, fd);
        n.Big(w == 4 ? 2 : 1, off);
        n.Word(w == 4 ? 4 : 2, 0);
        n.Invoke("seek");
        var arr = n.ByteArray(1, length: count);
        n.Handle(0, fd); n.Word(2, count); n.Invoke("read");
        int got = n.ResultWord();
        return arr.Data[..got];
    }

    [Fact]
    public void Seek_huge_write_rejection_and_seek_errors()
    {
        var n = New();
        int h = Create(n, "/h", 2);
        n.Handle(0, h); n.Big(1, int.MaxValue); n.Word(2, 0); n.Invoke("seek");
        Assert.Equal((long)int.MaxValue, n.ResultBig());
        n.Handle(0, h); n.ByteArray(1, new byte[] { 1 }); n.Word(2, 1); n.Invoke("write");
        Assert.Equal(-1, n.ResultWord());
        var orphan = n.Vm.Heap.NewFd(77, true, true);
        n.Ref(0, orphan); n.Big(1, 0); n.Word(2, 0); n.Invoke("seek");
        Assert.Equal(-1L, n.ResultBig());
        n.NilRef(0); n.Big(1, 0); n.Word(2, 0); n.Invoke("seek");
        Assert.Equal(-1L, n.ResultBig());
    }

    [Fact]
    public void Overlong_counts_clamp_to_array_length_for_all_io_calls()
    {
        var n = New();
        int h = Create(n, "/clamp", 2);
        n.Handle(0, h); n.ByteArray(1, Encoding.UTF8.GetBytes("ab")); n.Word(2, 99); n.Invoke("write");
        Assert.Equal(2, n.ResultWord());
        int w = n.Vm.Layout.WordBytes;
        void Seek0() { n.Handle(0, h); n.Big(w == 4 ? 2 : 1, 0); n.Word(w == 4 ? 4 : 2, 0); n.Invoke("seek"); }
        Seek0();
        var rb = n.ByteArray(1, length: 3);
        n.Handle(0, h); n.Word(2, 99); n.Invoke("read");
        Assert.Equal(2, n.ResultWord());
        Assert.Equal((byte)'a', rb.Data[0]);
        Assert.Equal((byte)'b', rb.Data[1]);
        Seek0();
        rb = n.ByteArray(1, length: 3);
        n.Handle(0, h); n.Word(2, 99); n.Invoke("readn");
        Assert.Equal(2, n.ResultWord());
        rb = n.ByteArray(1, length: 3);
        n.Handle(0, h); n.Word(2, 99); n.Big(w == 4 ? 4 : 3, 0); n.Invoke("pread");
        Assert.Equal(2, n.ResultWord());
        n.Handle(0, h); n.ByteArray(1, Encoding.UTF8.GetBytes("XY")); n.Word(2, 99); n.Big(w == 4 ? 4 : 3, 0); n.Invoke("pwrite");
        Assert.Equal(2, n.ResultWord());
        Assert.Equal("XY", Encoding.UTF8.GetString(ReadFile(n, h, 0, 2)));
    }
}
