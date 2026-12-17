using System.Text;
using Draw9.NineP;
using NinePSharp.Constants;

namespace Draw9.Tests;

public sealed class NinePNodeTests
{
    private sealed class ProbeNode : NinePNode
    {
        public ProbeNode() : base("probe", 77) { }
    }

    private sealed class DirNode : NinePNode
    {
        public DirNode() : base("dir", 78, directory: true) { }
    }

    private static async Task<byte[]> ReadAsync(NinePNode node, NinePFid fid,
        ulong offset, uint count)
    {
        var memory = await node.ReadAsync(fid, offset, count, CancellationToken.None);
        return memory.ToArray();
    }

    [Fact]
    public async Task Base_node_defaults_and_missing_walk()
    {
        var file = new ProbeNode();
        Assert.Equal("probe", file.Name);
        Assert.Equal((ulong)77, file.QidPath);
        Assert.False(file.IsDirectory);
        Assert.Equal(0x1B6u, file.Mode);
        Assert.Equal(QidType.QTFILE, file.QidTypeValue);
        Assert.Empty(file.Children);
        Assert.Null(file.Walk("missing"));

        var dir = new DirNode();
        Assert.True(dir.IsDirectory);
        Assert.Equal(0x1FFu, dir.Mode);
        Assert.Equal(QidType.QTDIR, dir.QidTypeValue);

        var called = false;
        var fid = new NinePFid(1, file);
        await file.OpenAsync(fid, 0, CancellationToken.None);
        file.Clunk(fid);
        Assert.Equal(0u, await file.WriteAsync(fid, 0, new byte[] { 1, 2 }, CancellationToken.None));
        var read = await file.ReadAsync(fid, 0, 8, CancellationToken.None);
        Assert.Empty(read.ToArray());
        Assert.False(called);
    }

    [Fact]
    public async Task Memory_file_reads_offsets_and_bounds()
    {
        byte[] data = Encoding.UTF8.GetBytes("hello");
        var file = new NinePMemoryFile("greeting", 5, data, 0x1A4u);
        Assert.Equal("greeting", file.Name);
        Assert.Equal((ulong)5, file.QidPath);
        Assert.Equal(0x1A4u, file.Mode);
        Assert.Equal(QidType.QTFILE, file.QidTypeValue);

        var fid = new NinePFid(3, file);
        Assert.Equal("hello", Encoding.UTF8.GetString(await ReadAsync(file, fid, 0, 8)));
        Assert.Equal("ello", Encoding.UTF8.GetString(await ReadAsync(file, fid, 1, 100)));
        Assert.Equal("ell", Encoding.UTF8.GetString(await ReadAsync(file, fid, 1, 3)));
        Assert.Equal(0, (await ReadAsync(file, fid, 5, 3)).Length);
        Assert.Equal(0, (await ReadAsync(file, fid, 6, 3)).Length);
        Assert.Equal("o", Encoding.UTF8.GetString(await ReadAsync(file, fid, 4, 1)));
        Assert.Equal(2, (await ReadAsync(file, fid, 0, 2)).Length);
    }

    [Fact]
    public async Task Writable_memory_file_sparse_write_read_and_open_modes()
    {
        var file = new NinePMemoryWritable("slot", 6, 0x180u);
        Assert.Equal(0x180u, file.Mode);
        var fid = new NinePFid(4, file);

        Assert.Equal(0, (await ReadAsync(file, fid, 0, 8)).Length);
        Assert.Equal((uint)3, await file.WriteAsync(fid, 0, Encoding.ASCII.GetBytes("abc"), CancellationToken.None));
        Assert.Equal("abc", Encoding.ASCII.GetString(await ReadAsync(file, fid, 0, 8)));
        Assert.Equal("bc", Encoding.ASCII.GetString(await ReadAsync(file, fid, 1, 100)));
        Assert.Equal("bc", Encoding.ASCII.GetString(await ReadAsync(file, fid, 1, 2)));
        Assert.Equal(0, (await ReadAsync(file, fid, 3, 4)).Length);
        Assert.Equal(0, (await ReadAsync(file, fid, 9, 4)).Length);

        // Writing past the end extends the backing array and the zero gap reads back as zeros.
        Assert.Equal((uint)2, await file.WriteAsync(fid, 5, Encoding.ASCII.GetBytes("XY"), CancellationToken.None));
        Assert.Equal(new byte[] { (byte)'a', (byte)'b', (byte)'c', 0, 0, (byte)'X', (byte)'Y' },
            await ReadAsync(file, fid, 0, 16));
        Assert.Equal(new byte[] { (byte)'b', (byte)'c', 0, 0, (byte)'X', (byte)'Y' },
            await ReadAsync(file, fid, 1, 100));

        // Opening read/write truncates; opening read-only keeps the contents.
        await file.OpenAsync(fid, 0, CancellationToken.None);
        Assert.Equal(new byte[] { (byte)'a', (byte)'b', (byte)'c', 0, 0, (byte)'X', (byte)'Y' },
            await ReadAsync(file, fid, 0, 16));
        await file.OpenAsync(fid, 1, CancellationToken.None);
        Assert.Equal(0, (await ReadAsync(file, fid, 0, 8)).Length);
        Assert.Equal((uint)1, await file.WriteAsync(fid, 0, new byte[] { 9 }, CancellationToken.None));
        await file.OpenAsync(fid, 2, CancellationToken.None);
        Assert.Equal(0, (await ReadAsync(file, fid, 0, 8)).Length);
    }

    [Fact]
    public async Task Directory_children_walk_and_modes()
    {
        var a = new NinePMemoryFile("a", 10, new byte[] { 1 });
        var b = new NinePMemoryFile("b", 11, new byte[] { 2 }, 0x100u);
        var dir = new NinePDirectory("root", 9, a, b);
        Assert.True(dir.IsDirectory);
        Assert.Equal("root", dir.Name);
        Assert.Equal((ulong)9, dir.QidPath);
        Assert.Equal(0x1FFu, dir.Mode);
        Assert.Equal(QidType.QTDIR, dir.QidTypeValue);
        Assert.Equal(new NinePNode[] { a, b }, dir.Children);
        Assert.Same(a, dir.Walk("a"));
        Assert.Same(b, dir.Walk("b"));
        Assert.Null(dir.Walk("c"));

        var fid = new NinePFid(8, dir);
        Assert.Equal(0, (await dir.ReadAsync(fid, 0, 10, CancellationToken.None)).Length);
        Assert.Equal(0u, await dir.WriteAsync(fid, 0, new byte[] { 1 }, CancellationToken.None));
    }
}
