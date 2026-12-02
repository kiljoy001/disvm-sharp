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

    /// <summary>Decode the raw pointer map into word-size-specific member offsets.</summary>
    public DisTypeLayout Decode(WordLayout layout) => new(this, layout);
}

/// <summary>
/// A descriptor interpreted for one word size: byte size, slot count and the
/// exact byte offsets of pointer members (heap.c:242-256, 336-360).
/// </summary>
public sealed class DisTypeLayout
{
    internal DisTypeLayout(DisTypeDescriptor type, WordLayout layout)
    {
        Type = type;
        WordSize = layout.WordSize;
        WordBytes = layout.WordBytes;
        Size = type.Size;
        SlotCount = type.Size / layout.WordBytes;
        var pointers = new List<int>();
        for (int slot = 0; slot < SlotCount; slot++)
            if (layout.IsPointerSlot(type, slot))
                pointers.Add(slot * layout.WordBytes);
        PointerOffsets = pointers;
    }

    public DisTypeDescriptor Type { get; }
    public WordSize WordSize { get; }
    public int WordBytes { get; }
    public int Size { get; }
    public int SlotCount { get; }
    public IReadOnlyList<int> PointerOffsets { get; }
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
