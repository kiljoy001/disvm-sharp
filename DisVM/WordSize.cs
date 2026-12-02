namespace DisVM;

/// <summary>
/// Dis pointer/word size of the virtual machine instance.
/// The .dis file format itself does not record this (see FORMAT.md);
/// the loader and runtime are parameterised by it.
/// </summary>
public enum WordSize
{
    Bits32 = 32,
    Bits64 = 64,
}

/// <summary>Raised when a .dis image is truncated or structurally invalid.</summary>
public sealed class DisFormatException : Exception
{
    public DisFormatException(string message) : base(message) { }
    public DisFormatException(string message, Exception inner) : base(message, inner) { }
}
