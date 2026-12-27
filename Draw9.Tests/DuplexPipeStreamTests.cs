using System.Text;
using Draw9.NineP;

namespace Draw9.Tests;

public sealed class DuplexPipeStreamTests
{
    [Fact]
    public async Task Properties_and_sync_async_round_trip()
    {
        var (client, server) = DuplexPipeStream.CreatePair();
        Assert.True(client.CanRead);
        Assert.False(client.CanSeek);
        Assert.True(client.CanWrite);
        Assert.Throws<NotSupportedException>(() => _ = client.Length);
        Assert.Throws<NotSupportedException>(() => _ = client.Position);
        Assert.Throws<NotSupportedException>(() => client.Position = 0);
        Assert.Throws<NotSupportedException>(() => _ = client.Seek(0, SeekOrigin.Begin));
        Assert.Throws<NotSupportedException>(() => client.SetLength(0));

        Assert.Equal(0, await server.ReadAsync(Memory<byte>.Empty));

        var hello = new byte[16];
        var readTask = server.ReadAsync(hello).AsTask();
        await Task.Delay(20);
        Assert.False(readTask.IsCompleted);
        await client.WriteAsync(Encoding.UTF8.GetBytes("hello"));
        int helloCount = await readTask;
        Assert.Equal(5, helloCount);
        Assert.Equal("hello", Encoding.UTF8.GetString(hello, 0, helloCount));

        await server.WriteAsync(new byte[] { 1, 2, 3 });
        Assert.Equal(3, await client.ReadAsync(new byte[8]));

        client.Write(Encoding.UTF8.GetBytes("sync"), 0, 4);
        client.Flush();
        var syncBuffer = new byte[4];
        Assert.Equal(4, server.Read(syncBuffer, 0, 4));
        Assert.Equal("sync", Encoding.UTF8.GetString(syncBuffer));

        server.Write(new byte[] { 9, 8 }, 0, 2);
        await server.FlushAsync();
        var two = new byte[2];
        Assert.Equal(2, await client.ReadAsync(two));
        Assert.Equal(new byte[] { 9, 8 }, two);
    }

    [Fact]
    public async Task Writers_wait_their_turn_while_a_large_write_is_held_back()
    {
        var (client, server) = DuplexPipeStream.CreatePair();
        // More than a pipe holds before it makes its writer wait.
        var large = new byte[200_000];
        Array.Fill(large, (byte)1);
        var first = client.WriteAsync(large).AsTask();
        var second = client.WriteAsync(new byte[] { 2, 2, 2 }).AsTask();
        var flush = client.FlushAsync();
        Assert.False(first.IsCompleted);
        Assert.False(second.IsCompleted);
        Assert.False(flush.IsCompleted);

        var all = new byte[large.Length + 3];
        await server.ReadExactlyAsync(all).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        await Task.WhenAll(first, second, flush).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(large.Concat(new byte[] { 2, 2, 2 }), all);
    }

    [Fact]
    public async Task Dispose_and_dispose_async_end_the_peer_read()
    {
        var (client, server) = DuplexPipeStream.CreatePair();
        client.Dispose();
        Assert.Equal(0, await server.ReadAsync(new byte[4]).AsTask().WaitAsync(TimeSpan.FromSeconds(1)));
        Assert.Equal(0, await server.ReadAsync(new byte[4]).AsTask().WaitAsync(TimeSpan.FromSeconds(1)));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.ReadAsync(new byte[4]).AsTask().WaitAsync(TimeSpan.FromMilliseconds(500)));
        server.Dispose();

        var (client2, server2) = DuplexPipeStream.CreatePair();
        await client2.DisposeAsync();
        Assert.Equal(0, await server2.ReadAsync(new byte[4]).AsTask().WaitAsync(TimeSpan.FromSeconds(1)));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client2.ReadAsync(new byte[4]).AsTask().WaitAsync(TimeSpan.FromMilliseconds(500)));
        await server2.DisposeAsync();

        var (client3, _) = DuplexPipeStream.CreatePair();
        var dispose = typeof(DuplexPipeStream).GetMethod("Dispose",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        dispose.Invoke(client3, new object[] { false });
        dispose.Invoke(client3, new object[] { true });
    }
}
