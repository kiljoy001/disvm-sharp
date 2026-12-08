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

    /// <summary>Process id of the faulting Prog.</summary>
    public int ProgId { get; }

    /// <summary>Instruction index where the fault occurred.</summary>
    public int Pc { get; }

    /// <summary>Opcode byte at that instruction.</summary>
    public int Opcode { get; }

    /// <summary>Fault text (raise string or runtime message).</summary>
    public string Message { get; }
}

/// <summary>
/// Outcome of one <see cref="DisVm.Run"/>: exit code, instruction count and
/// the entry frame (whose data holds results written by the program).
/// </summary>
public sealed class DisExecutionResult
{
    internal DisExecutionResult(DisFrame entryFrame, int exitCode, string? exitMessage,
        long instructions, byte[] moduleData, IReadOnlyDictionary<int, DisFrame> frames, bool killed = false)
    {
        EntryFrame = entryFrame;
        ExitCode = exitCode;
        ExitMessage = exitMessage;
        InstructionsExecuted = instructions;
        ModuleData = moduleData;
        Frames = frames;
        Killed = killed;
    }

    /// <summary>The run was ended by <see cref="DisVm.Kill"/> (docs/HOSTING.md H1).</summary>
    public bool Killed { get; }

    /// <summary>
    /// The status as Inferno's sh reads it (docs/HOSTING.md H3): empty after a normal end, the
    /// reason of an uncaught "fail:reason", the text of any other uncaught exception or of
    /// Sys->exit, and the given status after a kill.
    /// </summary>
    public string Status => Killed ? ExitMessage!
        : ExitMessage is null ? ""
        : ExitMessage.StartsWith("fail:", StringComparison.Ordinal) ? ExitMessage[5..]
        : ExitMessage;

    /// <summary>Initial Prog's entry frame; its data holds results.</summary>
    public DisFrame EntryFrame { get; }

    /// <summary>0 for normal completion, 1 for an unhandled "fail:" raise/exit.</summary>
    public int ExitCode { get; }

    /// <summary>Status string supplied by raise or the optional Sys->exit extension.</summary>
    public string? ExitMessage { get; }

    /// <summary>Instructions executed across all Progs.</summary>
    public long InstructionsExecuted { get; }

    /// <summary>Final module data (MP) of the initial process.</summary>
    public byte[] ModuleData { get; }

    /// <summary>All frames allocated during the run, keyed by frame handle.</summary>
    public IReadOnlyDictionary<int, DisFrame> Frames { get; }
}
