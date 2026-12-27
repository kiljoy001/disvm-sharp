using System.Buffers;
using System.IO.Pipelines;

namespace Draw9.NineP;

/// <summary>Two connected in-memory streams: one for the client, one for the server.</summary>
public sealed class DuplexPipeStream : Stream
{
    private readonly PipeReader _reader;
    private readonly PipeWriter _writer;

    // A pipe makes its writer wait once enough is unread, and refuses a second
    // writer meanwhile.  A 9P client's requests come from many processes, so
    // each waits for the one before it, as on a socket.
    private readonly SemaphoreSlim _turn = new(1, 1);

    private DuplexPipeStream(PipeReader reader, PipeWriter writer)
    {
        _reader = reader;
        _writer = writer;
    }

    public static (Stream Client, Stream Server) CreatePair()
    {
        var clientToServer = new Pipe();
        var serverToClient = new Pipe();
        return (
            new DuplexPipeStream(serverToClient.Reader, clientToServer.Writer),
            new DuplexPipeStream(clientToServer.Reader, serverToClient.Writer));
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) =>
        ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override void Write(byte[] buffer, int offset, int count) =>
        WriteAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer,
        CancellationToken cancellationToken = default)
    {
        if (buffer.Length == 0) return 0;
        while (true)
        {
            var result = await _reader.ReadAsync(cancellationToken);
            var available = result.Buffer;
            // Stryker disable once Equality : an empty available buffer is only returned at completion
            if (available.Length > 0)
            {
                int count = (int)Math.Min(available.Length, buffer.Length);
                available.Slice(0, count).ToArray().CopyTo(buffer);
                _reader.AdvanceTo(available.GetPosition(count));
                return count;
            }

            _reader.AdvanceTo(available.Start);
            if (result.IsCompleted) return 0;
        }
    }

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer,
        CancellationToken cancellationToken = default)
    {
        await _turn.WaitAsync(cancellationToken);
        try
        {
            await _writer.WriteAsync(buffer, cancellationToken);
        }
        finally
        {
            _turn.Release();
        }
    }

    public override async Task FlushAsync(CancellationToken cancellationToken)
    {
        await _turn.WaitAsync(cancellationToken);
        try
        {
            await _writer.FlushAsync(cancellationToken);
        }
        finally
        {
            _turn.Release();
        }
    }

    public override void Flush() =>
        FlushAsync(CancellationToken.None).GetAwaiter().GetResult();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _writer.Complete();
            _reader.Complete();
        }
        // Stryker disable once Statement : Stream.Dispose(bool) has no behaviour for this override
        base.Dispose(disposing);
    }

    public override ValueTask DisposeAsync() => base.DisposeAsync();
}
