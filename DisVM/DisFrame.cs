namespace DisVM;

/// <summary>A runtime error raised by the Dis interpreter (Dis "error").</summary>
public sealed class DisRuntimeException : Exception
{
    public DisRuntimeException(string message) : base(message) { }
}

/// <summary>
/// One activation frame. Layout follows include/interp.h Frame plus the
/// REGLINK/REGFRAME/REGMOD/REGTYPE/REGRET slots (isa.h:219-224): the first
/// NREG words are the saved link/frame/module/type/return slots, locals follow.
/// </summary>
public sealed class DisFrame
{
    internal DisFrame(int handle, DisTypeDescriptor type, byte[] data, DisModule module)
    {
        Handle = handle;
        Type = type;
        Data = data;
        Module = module;
    }

    public int Handle { get; }
    public DisTypeDescriptor Type { get; }
    public byte[] Data { get; }
    public DisModule Module { get; }

    internal int SavedPc { get; set; }
    internal int SavedFp { get; set; } = -1;
    internal byte[]? SavedMp { get; set; }
    internal DisModule? SavedModule { get; set; }
    internal ModuleInstance? Instance { get; set; }
}

/// <summary>
/// Outcome of one <see cref="DisVm.Run"/>: exit code, instruction count and
/// the entry frame (whose data holds results written by the program).
/// </summary>
public sealed class DisExecutionResult
{
    internal DisExecutionResult(DisFrame entryFrame, int exitCode, long instructions,
        IReadOnlyDictionary<int, DisFrame> frames)
    {
        EntryFrame = entryFrame;
        ExitCode = exitCode;
        InstructionsExecuted = instructions;
        Frames = frames;
    }

    public DisFrame EntryFrame { get; }
    public int ExitCode { get; }
    public long InstructionsExecuted { get; }
    public IReadOnlyDictionary<int, DisFrame> Frames { get; }
}
