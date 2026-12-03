namespace DisVM;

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

/// <summary>A fault reported by one Prog without stopping sibling Progs.</summary>
public sealed class DisProgFaultEventArgs : EventArgs
{
    internal DisProgFaultEventArgs(int progId, int pc, int opcode, string message)
    {
        ProgId = progId;
        Pc = pc;
        Opcode = opcode;
        Message = message;
    }

    public int ProgId { get; }
    public int Pc { get; }
    public int Opcode { get; }
    public string Message { get; }
}

/// <summary>
/// Outcome of one <see cref="DisVm.Run"/>: exit code, instruction count and
/// the entry frame (whose data holds results written by the program).
/// </summary>
public sealed class DisExecutionResult
{
    internal DisExecutionResult(DisFrame entryFrame, int exitCode, string? exitMessage,
        long instructions, byte[] moduleData, IReadOnlyDictionary<int, DisFrame> frames)
    {
        EntryFrame = entryFrame;
        ExitCode = exitCode;
        ExitMessage = exitMessage;
        InstructionsExecuted = instructions;
        ModuleData = moduleData;
        Frames = frames;
    }

    public DisFrame EntryFrame { get; }

    /// <summary>0 for normal completion, 1 for an unhandled "fail:" raise/exit.</summary>
    public int ExitCode { get; }

    /// <summary>Status string supplied by raise or the optional Sys->exit extension.</summary>
    public string? ExitMessage { get; }

    public long InstructionsExecuted { get; }

    /// <summary>Final module data (MP) of the initial process.</summary>
    public byte[] ModuleData { get; }

    public IReadOnlyDictionary<int, DisFrame> Frames { get; }
}
