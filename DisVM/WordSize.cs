namespace DisVM;

/// <summary>
/// Dis pointer/word size of the virtual machine instance.
/// The .dis file format itself does not record this (see FORMAT.md);
/// the loader and runtime are parameterised by it.
/// </summary>
public enum WordSize
{
    /// <summary>32-bit Dis ABI: 4-byte word/pointer slots.</summary>
    Bits32 = 32,

    /// <summary>64-bit Dis ABI: 8-byte word/pointer slots.</summary>
    Bits64 = 64,
}

/// <summary>Raised when a .dis image is truncated or structurally invalid.</summary>
public sealed class DisFormatException : Exception
{
    public DisFormatException(string message) : base(message) { }
    public DisFormatException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>Base class for Dis runtime faults.</summary>
public class DisRuntimeException : Exception
{
    public DisRuntimeException(string message) : base(message) { }
}

/// <summary>An unhandled Dis <c>raise</c>; Value is the Limbo string.</summary>
public sealed class DisRaiseException : DisRuntimeException
{
    public DisRaiseException(string value) : base(value) => Value = value;
    public string Value { get; }
}

/// <summary>
/// A fault in the instruction stream. Carries the instruction index and
/// opcode byte so a host can report exactly where execution stopped.
/// </summary>
public sealed class DisExecutionException : DisRuntimeException
{
    public DisExecutionException(int pc, int opcode, string message)
        : base($"pc {pc} opcode {opcode} ({(Opcode)opcode}): {message}")
    {
        Pc = pc;
        Opcode = opcode;
    }

    public int Pc { get; }
    public int Opcode { get; }
}
