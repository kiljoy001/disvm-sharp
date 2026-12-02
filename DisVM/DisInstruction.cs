namespace DisVM;

/// <summary>
/// One decoded instruction of the code section. Operands are kept in their
/// encoded form; address resolution to MP/FP is a runtime concern.
/// Mirrors libinterp/load.c parsemod() instruction loop and include/isa.h
/// addressing-mode constants (AMP/AFP/AIMM/AIND, ARM/AXIMM/AXINF/AXINM).
/// </summary>
public sealed class DisInstruction
{
    public required int Index { get; init; }
    public required int FileOffset { get; init; }
    public required byte Op { get; init; }
    public required byte Add { get; init; }

    /// <summary>Middle operand (present for the AXIMM/AXINF/AXINM middle modes).</summary>
    public int? Middle { get; init; }

    /// <summary>Source operand(s). Two are present for AIND|AFP and AIND|AMP.</summary>
    public int? Source1 { get; init; }
    public int? Source2 { get; init; }

    /// <summary>Destination operand(s). Two are present for AIND|AFP and AIND|AMP.</summary>
    public int? Dest1 { get; init; }
    public int? Dest2 { get; init; }
}
