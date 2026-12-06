namespace DisVM;

/// <summary>
/// A typed Dis channel (include/interp.h Channel). Capacity 0 is an
/// unbuffered rendezvous; capacity n buffers n values of ElementSize bytes.
/// Queues hold runnable processes, which are scheduler state rather than heap
/// edges, so they are not part of the GC graph.
/// </summary>
public sealed class DisChannel : DisHeapObject
{
    internal DisChannel(DisTypeDescriptor? elementType, int elementSize, int capacity)
    {
        ElementType = elementType;
        ElementSize = elementSize;
        Capacity = capacity;
    }

    public DisTypeDescriptor? ElementType { get; }
    public int ElementSize { get; }
    public int Capacity { get; }
    public List<byte[]> Buffer { get; } = new();

    internal Queue<DisProcess> SendQueue { get; } = new();
    internal Queue<DisProcess> RecvQueue { get; } = new();
}

internal enum ProcessState
{
    Ready,
    Running,
    Send,
    Recv,
    Sleeping,
    Io,
    Alt,
    Done,
}

/// <summary>A cooperative Dis process (Prog) with its own PC/frame/MP.</summary>
internal sealed class DisProcess
{
    public DisProcess(int id, DisModule module, byte[] mp, DisFrame frame, int pc)
    {
        Id = id;
        Module = module;
        Mp = mp;
        Frame = frame;
        Pc = pc;
    }

    public int Id { get; }
    public DisModule Module { get; set; }
    public byte[] Mp { get; set; }
    public DisFrame Frame { get; set; }
    public int Pc { get; set; }
    public ProcessState State { get; set; } = ProcessState.Ready;

    // Blocked channel operation state.
    public DisChannel? Channel { get; set; }
    public byte[]? PendingValue { get; set; }
    public byte[]? RecvBuffer { get; set; }
    public int RecvOffset { get; set; }

    // Blocked alt state: the cases, their result slot, and whether it was non-blocking.
    public object? Alt { get; set; }

    // Sleep queue.
    public long WakeAtMs { get; set; }
}
