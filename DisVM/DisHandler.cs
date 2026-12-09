namespace DisVM;

/// <summary>One exception handler table entry (include/interp.h Handler).</summary>
public sealed class DisHandler
{
    public required int Pc1 { get; init; }

    public required int Pc2 { get; init; }

    public required int DefaultPc { get; init; }

    /// <summary>Byte offset in the frame of the exception variable (load.c handler eoff).</summary>
    public required int Eoff { get; init; }

    public required IReadOnlyList<DisExceptionCase> Cases { get; init; }
}

/// <summary>An exception name and the handler pc that catches it.</summary>
public sealed class DisExceptionCase
{
    public required string Name { get; init; }

    public required int Pc { get; init; }
}
