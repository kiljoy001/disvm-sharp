namespace DisVM;

/// <summary>Base class for all GC-managed Dis heap objects.</summary>
public abstract class DisHeapObject
{
    /// <summary>Heap handle; -1 means the object is not allocated/live.</summary>
    public int Handle { get; internal set; } = -1;
}

/// <summary>A Dis string; Limbo string indexing works on UTF-8 bytes.</summary>
public sealed class DisString : DisHeapObject
{
    internal DisString(byte[] bytes) => Bytes = bytes;
    public byte[] Bytes { get; }
    public int Length => Bytes.Length;
    public override string ToString() => System.Text.Encoding.UTF8.GetString(Bytes);
}

/// <summary>
/// A Dis array. The real runtime keeps an Array header (len/t/root/data) and
/// element storage; this object models the element storage plus element type,
/// which is what the interpreter and GC need.
/// </summary>
public sealed class DisArray : DisHeapObject
{
    internal DisArray(DisTypeDescriptor elementType, int length, byte[] data)
    {
        ElementType = elementType;
        Length = length;
        Data = data;
    }

    public DisTypeDescriptor ElementType { get; }
    public int Length { get; }
    public byte[] Data { get; }

    /// <summary>Byte offset into Data; non-zero for a slice (xec.c slicea).</summary>
    public int Offset { get; internal set; }

    /// <summary>Set when this array is a slice of another array (xec.c slicea).</summary>
    public DisArray? Root { get; internal set; }
}

/// <summary>
/// A Dis list cell: head value plus tail. The element type is tracked when the
/// cell was created by consm/consmp so the GC can scan pointer elements.
/// </summary>
public sealed class DisList : DisHeapObject
{
    internal DisList(DisValue head, DisList? tail, DisTypeDescriptor? elementType)
    {
        Head = head;
        Tail = tail;
        ElementType = elementType;
    }

    public DisValue Head { get; }
    public DisList? Tail { get; }
    public DisTypeDescriptor? ElementType { get; }

    /// <summary>Raw head bytes for consm/consmp; Head is Nil when this is set.</summary>
    public byte[]? HeadData { get; internal set; }
}

/// <summary>An allocated instance of a module heap type (ref adt / module data).</summary>
public sealed class DisAdt : DisHeapObject
{
    internal DisAdt(DisTypeDescriptor type, byte[] data)
    {
        Type = type;
        Data = data;
    }

    public DisTypeDescriptor Type { get; }
    public byte[] Data { get; }
}

/// <summary>Opaque native handle (Draw Display/Image/Font, future Tk widgets).</summary>
public sealed class DisOpaque : DisHeapObject
{
    internal DisOpaque(object value, byte[]? data = null)
    {
        Value = value;
        Data = data ?? Array.Empty<byte>();
    }

    public object Value { get; }
    /// <summary>Field storage for native objects whose Limbo ADT fields are read.</summary>
    public byte[] Data { get; }
}

/// <summary>A module reference (Dis Modlink) bound to a loaded module.</summary>
public sealed class DisModuleRef : DisHeapObject
{
    internal DisModuleRef(string name, ModuleInstance? instance = null)
    {
        Name = name;
        Instance = instance;
    }

    public string Name { get; }
    public ModuleInstance? Instance { get; }
}

/// <summary>A host file descriptor exposed to Limbo as ref Sys->FD.</summary>
public sealed class DisFd : DisHeapObject
{
    internal DisFd(int fd, bool readable, bool writable,
        Stream? stream = null, TextWriter? writer = null, P9File? p9 = null,
        DirectoryInfo? directory = null, string? hostPath = null)
    {
        Fd = fd;
        Readable = readable;
        Writable = writable;
        Stream = stream;
        Writer = writer;
        P9 = p9;
        Directory = directory;
        HostPath = hostPath;
        Data = new byte[8];
        BitConverter.TryWriteBytes(Data, (long)fd);
    }

    public int Fd { get; }
    public bool Readable { get; }
    public bool Writable { get; }
    public Stream? Stream { get; }
    public TextWriter? Writer { get; }
    public P9File? P9 { get; }

    /// <summary>Host directory for a descriptor opened with Sys->open on a directory.</summary>
    public DirectoryInfo? Directory { get; }

    /// <summary>Host path for a descriptor opened on a host file.</summary>
    public string? HostPath { get; }

    /// <summary>Next entry for host directory reads.</summary>
    public long DirectoryOffset { get; set; }

    /// <summary>Sys->FD field storage; fd is the only member.</summary>
    public byte[] Data { get; }
}
