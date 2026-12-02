namespace DisVM;

/// <summary>
/// A type descriptor from the module heap-type table. Parsed exactly as
/// libinterp/load.c parsemod() reads it: id, byte size, pointer-map byte
/// count, then the raw pointer map. Type sizes/maps come from the file; the
/// loader does not reinterpret them for a word size.
/// </summary>
public sealed class DisTypeDescriptor
{
    public required int Id { get; init; }
    public required int Size { get; init; }
    public required byte[] PointerMap { get; init; }
    public required int FileOffset { get; init; }
}

/// <summary>
/// A data-section initialiser record. The loader records the record kind,
/// destination offset and payload span without materialising Dis values yet.
/// Kinds are DEFB/DEFW/DEFS/DEFF/DEFA/DIND/DAPOP/DEFL from include/isa.h.
/// </summary>
public sealed class DisDataRecord
{
    public required int Kind { get; init; }
    public required int TargetOffset { get; init; }
    public required int Count { get; init; }
    public required int FileOffset { get; init; }
    public required int PayloadOffset { get; init; }
    public required int PayloadLength { get; init; }

    /// <summary>DEFA: element type index; DIND: array index; otherwise null.</summary>
    public int? TypeIndex { get; init; }
    public int? Index { get; init; }
}

/// <summary>
/// One external-link table entry as read by load.c parsemod()/mlink().
/// <c>Sig</c> is the 4-byte Dis word; <c>Name</c> is the imported symbol.
/// </summary>
/// <summary>One import in a HASLDT linkage descriptor group.</summary>
public sealed class DisImport
{
    public required int Signature { get; init; }
    public required string Name { get; init; }
}

/// <summary>
/// One HASLDT group: the functions imported from the module named by the
/// corresponding ILOAD instruction (load.c:410-444, link.c linkmod).
/// </summary>
public sealed class DisLinkageDescriptor
{
    public required IReadOnlyList<DisImport> Imports { get; init; }
}

public sealed class DisExternalLink
{
    public required int Pc { get; init; }
    public required int DescriptorIndex { get; init; }
    public required int Signature { get; init; }
    public required string Name { get; init; }
    public required int FileOffset { get; init; }
}
