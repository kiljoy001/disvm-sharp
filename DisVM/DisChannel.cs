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

    private ProcessState _state = ProcessState.Ready;

    public int Id { get; }
    public DisModule Module { get; set; }
    public byte[] Mp { get; set; }
    public DisFrame Frame { get; set; }
    public int Pc { get; set; }

    // The Prog's state; the first change to Done tells Ended (docs/HOSTING.md H11.3).
    public ProcessState State
    {
        get => _state;
        set
        {
            bool ending = value == ProcessState.Done && _state != ProcessState.Done;
            _state = value;
            if (ending) Ended?.Invoke(this);
        }
    }

    // What the host keeps for this Prog, and its error string (docs/HOSTING.md H11).
    public object? Host { get; set; }
    public string Error { get; set; } = "";
    public Action<DisProcess>? Ended { get; set; }

    // Why the Prog ended, as progexit's estr gives it: "" for a return or exit, the exception's
    // text, or "killed" (docs/HOSTING.md H11.3, H14).
    public string ExitStatus { get; set; } = "";

    // The Prog group a group kill ends: its spawner's, or its own id once it makes a new one.
    public int Group { get; set; }

    // Blocked channel operation state.
    public DisChannel? Channel { get; set; }
    public byte[]? PendingValue { get; set; }
    public byte[]? RecvBuffer { get; set; }
    public int RecvOffset { get; set; }

    // Blocked alt state: the cases, their result slot, and whether it was non-blocking.
    public object? Alt { get; set; }

    // Sleep queue.
    public long WakeAtMs { get; set; }

    // When it is to wake by the host's clock, for a sleep beside pending host I/O.
    public long WakeAtTicks { get; set; }
}
