using DisVM.Draw;

namespace DisVM;

/// <summary>
/// Managed heap with a precise mark/sweep collector. Dis itself uses a
/// mark-and-sweep collector driven by the type pointer maps (libinterp/gc.c,
/// heap.c markheap/scanptrs); this model follows the same reachability rule:
/// only slots marked by a descriptor pointer map keep an object alive.
///
/// Collections are explicit (Collect with roots). The interpreter slice will
/// pass frames, MP and channel queues as roots. Objects are addressed by
/// pointer-sized handles so the same heap serves both word sizes; -1 is Dis H.
/// </summary>
public sealed class DisHeap
{
    private readonly List<DisHeapObject?> _slots = new();
    private readonly Stack<int> _free = new();

    public DisHeap(WordSize wordSize) => Layout = new WordLayout(wordSize);

    public WordLayout Layout { get; }
    public int LiveCount { get; private set; }
    public int CollectionCount { get; private set; }
    public long BytesAllocated { get; private set; }

    public DisHeapObject? Resolve(int handle)
    {
        if (handle < 0 || handle >= _slots.Count) return null;
        return _slots[handle];
    }

    public bool IsAlive(DisHeapObject obj)
        => obj.Handle >= 0 && obj.Handle < _slots.Count && ReferenceEquals(_slots[obj.Handle], obj);

    public DisAdt AllocateAdt(DisTypeDescriptor type)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (type.Size < 0) throw new ArgumentOutOfRangeException(nameof(type), "negative Dis type size");
        var data = new byte[type.Size];
        InitPointerSlots(data, type, 0, 1);
        return Add(new DisAdt(type, data), type.Size);
    }

    public DisArray AllocateArray(DisTypeDescriptor elementType, int length)
    {
        ArgumentNullException.ThrowIfNull(elementType);
        if (length < 0) throw new ArgumentOutOfRangeException(nameof(length));
        int size = checked(elementType.Size * length);
        var data = new byte[size];
        InitPointerSlots(data, elementType, 0, length);
        return Add(new DisArray(elementType, length, data), size);
    }

    public DisArray AllocateSlice(DisArray source, int start, int length)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (start < 0 || length < 0 || start + length > source.Length)
            throw new DisRuntimeException("array slice out of bounds");
        int size = source.ElementType.Size;
        var slice = new DisArray(source.ElementType, length, source.Data)
        {
            Offset = source.Offset + start * size,
            Root = source.Root ?? source,
        };
        return Add(slice, 0);
    }

    public DisString NewString(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return NewStringBytes(System.Text.Encoding.UTF8.GetBytes(value));
    }

    public DisString NewStringBytes(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        return Add(new DisString((byte[])bytes.Clone()), bytes.Length);
    }

    public DisList Cons(DisValue head, DisList? tail = null, DisTypeDescriptor? elementType = null)
        => Add(new DisList(head, tail, elementType), Layout.WordBytes * 2);

    /// <summary>A list cell whose head is raw bytes (CONSM/CONSMP).</summary>
    public DisList ConsRaw(byte[] head, DisTypeDescriptor? elementType, DisList? tail)
    {
        ArgumentNullException.ThrowIfNull(head);
        var cell = new DisList(default, tail, elementType) { HeadData = head };
        return Add(cell, Layout.WordBytes * 2 + head.Length);
    }

    public DisOpaque NewOpaque(object value, int dataSize = 0)
        => Add(new DisOpaque(value, dataSize > 0 ? new byte[dataSize] : null), dataSize);

    public DisModuleRef NewModuleRef(string name, ModuleInstance? instance = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Add(new DisModuleRef(name, instance), 0);
    }

    public DisFd NewFd(int fd, bool readable, bool writable,
        Stream? stream = null, TextWriter? writer = null, P9File? p9 = null,
        DirectoryInfo? directory = null)
        => Add(new DisFd(fd, readable, writable, stream, writer, p9, directory), 0);

    /// <summary>Allocate a typed channel. Capacity is in values, not bytes.</summary>
    public DisChannel NewChannel(DisTypeDescriptor? elementType, int capacity)
    {
        if (capacity < 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        int size = elementType?.Size ?? 0;
        return Add(new DisChannel(elementType, size, capacity), Math.Max(size, 0));
    }

    /// <summary>Mark from the given roots and free every unreachable object.</summary>
    public void Collect(params DisHeapObject?[] roots)
        => CollectWithRawRoots(roots, Array.Empty<(byte[], DisTypeDescriptor)>());

    /// <summary>
    /// Mark from heap objects plus raw frame/module-data scopes. Raw scopes are
    /// scanned with their type's pointer map, which is how live Progs' blocked
    /// frames and module data keep heap values alive.
    /// </summary>
    public void CollectWithRawRoots(
        IEnumerable<DisHeapObject?> roots,
        IEnumerable<(byte[] Data, DisTypeDescriptor Type)> rawRoots)
    {
        CollectionCount++;
        var marked = new bool[_slots.Count];
        var work = new Stack<int>();

        void MarkHandle(int handle)
        {
            if (handle < 0 || handle >= _slots.Count || marked[handle]) return;
            marked[handle] = true;
            work.Push(handle);
        }

        foreach (var root in roots)
            if (root is not null)
                MarkHandle(root.Handle);

        foreach (var (data, type) in rawRoots)
        {
            int slots = Math.Min(type.Size, data.Length) / Layout.WordBytes;
            for (int slot = 0; slot < slots; slot++)
                if (Layout.IsPointerSlot(type, slot))
                    MarkHandle(Layout.ReadHandle(data, slot * Layout.WordBytes));
        }

        while (work.Count > 0)
        {
            var obj = Resolve(work.Pop());
            if (obj is null) continue;
            foreach (int handle in References(obj))
                MarkHandle(handle);
        }

        int live = 0;
        for (int i = 0; i < _slots.Count; i++)
        {
            var obj = _slots[i];
            if (obj is null) continue;
            if (marked[i])
            {
                live++;
            }
            else
            {
                obj.Handle = -1;
                _slots[i] = null;
                _free.Push(i);
            }
        }
        LiveCount = live;
    }

    /// <summary>All handles reachable from an object, in descriptor order.</summary>
    public IEnumerable<int> References(DisHeapObject obj)
    {
        switch (obj)
        {
            case DisAdt a:
            {
                int slots = a.Type.Size / Layout.WordBytes;
                for (int slot = 0; slot < slots; slot++)
                    if (Layout.IsPointerSlot(a.Type, slot))
                        yield return Layout.ReadHandle(a.Data, slot * Layout.WordBytes);
                break;
            }
            case DisArray a:
            {
                if (a.Root is not null) yield return a.Root.Handle;
                int elemSlots = a.ElementType.Size / Layout.WordBytes;
                for (int i = 0; i < a.Length; i++)
                {
                    int baseOffset = a.Offset + i * a.ElementType.Size;
                    for (int slot = 0; slot < elemSlots; slot++)
                        if (Layout.IsPointerSlot(a.ElementType, slot))
                            yield return Layout.ReadHandle(a.Data, baseOffset + slot * Layout.WordBytes);
                }
                break;
            }
            case DisList l:
                if (l.Tail is not null)
                    yield return l.Tail.Handle;
                if (l.Head.Reference is not null)
                    yield return l.Head.Reference.Handle;
                if (l.HeadData is not null && l.ElementType is not null)
                {
                    int slots = Math.Min(l.ElementType.Size, l.HeadData.Length) / Layout.WordBytes;
                    for (int slot = 0; slot < slots; slot++)
                        if (Layout.IsPointerSlot(l.ElementType, slot))
                            yield return Layout.ReadHandle(l.HeadData, slot * Layout.WordBytes);
                }
                break;
            case DisModuleRef mr when mr.Instance is { Mp.Length: > 0 } inst &&
                inst.Module.GetType(0) is { } mt:
            {
                int slots = Math.Min(mt.Size, inst.Mp.Length) / Layout.WordBytes;
                for (int slot = 0; slot < slots; slot++)
                    if (Layout.IsPointerSlot(mt, slot))
                        yield return Layout.ReadHandle(inst.Mp, slot * Layout.WordBytes);
                break;
            }
            case DisImage i when i.Display is not null:
                yield return i.Display.Handle;
                break;
            case DisDisplay d:
                yield return d.Image.Handle;
                yield return d.White.Handle;
                yield return d.Black.Handle;
                yield return d.Opaque.Handle;
                yield return d.Transparent.Handle;
                break;
            case DisScreen s:
                yield return s.Display.Handle;
                yield return s.Image.Handle;
                yield return s.Fill.Handle;
                break;
            case DisFont f when f.Display is not null:
                yield return f.Display.Handle;
                break;
            case DisChannel c when c.ElementType is not null:
            {
                int elemSlots = c.ElementType.Size / Layout.WordBytes;
                foreach (var value in c.Buffer)
                {
                    for (int slot = 0; slot < elemSlots; slot++)
                        if (Layout.IsPointerSlot(c.ElementType, slot))
                            yield return Layout.ReadHandle(value, slot * Layout.WordBytes);
                }
                // A blocked sender owns its value outside the buffer.
                foreach (var sender in c.SendQueue)
                {
                    if (sender.PendingValue is null) continue;
                    for (int slot = 0; slot < elemSlots; slot++)
                        if (Layout.IsPointerSlot(c.ElementType, slot))
                            yield return Layout.ReadHandle(sender.PendingValue, slot * Layout.WordBytes);
                }
                break;
            }
        }
    }

    /// <summary>
    /// Adds every word of every allocated object's Dis storage that falls in the
    /// address-token range. Called after marking, so only live objects remain;
    /// the scan is conservative and can only over-retain a token
    /// (docs/ADDRESSES.md A2).
    /// </summary>
    internal void GatherTokenWords(HashSet<int> live)
    {
        ArgumentNullException.ThrowIfNull(live);
        foreach (var obj in _slots)
        {
            switch (obj)
            {
                case DisArray a:
                    // An element narrower than a word cannot hold a word store.
                    if (a.ElementType.Size >= Layout.WordBytes)
                        Gather(a.Data, a.Offset, a.Length * a.ElementType.Size, live);
                    break;
                case DisAdt a:
                    Gather(a.Data, 0, a.Data.Length, live);
                    break;
                case DisList l when l.HeadData is { } head:
                    Gather(head, 0, head.Length, live);
                    break;
                case DisOpaque o:
                    Gather(o.Data, 0, o.Data.Length, live);
                    break;
                case DisFd fd:
                    Gather(fd.Data, 0, fd.Data.Length, live);
                    break;
                case DisModuleRef { Instance: { Mp.Length: > 0 } inst }:
                    Gather(inst.Mp, 0, inst.Mp.Length, live);
                    break;
                case DisChannel c when c.ElementSize >= Layout.WordBytes:
                    foreach (var value in c.Buffer)
                        Gather(value, 0, value.Length, live);
                    foreach (var sender in c.SendQueue)
                        if (sender.PendingValue is { } pending)
                            Gather(pending, 0, pending.Length, live);
                    break;
            }
        }
    }

    private void Gather(byte[] data, int offset, int length, HashSet<int> live)
        => AddressTable.GatherWords(data, offset, length, Layout.WordBytes, live);

    // --- typed accessors used by tests and the interpreter slice ----------

    public DisHeapObject? GetPointer(DisAdt adt, int byteOffset)
        => Resolve(Layout.ReadHandle(adt.Data, byteOffset));

    public void SetPointer(DisAdt adt, int byteOffset, DisHeapObject? value)
        => Layout.WriteHandle(adt.Data, byteOffset, value?.Handle ?? -1);

    public int GetWord(DisAdt adt, int byteOffset) => Layout.ReadWord(adt.Data, byteOffset);
    public void SetWord(DisAdt adt, int byteOffset, int value) => Layout.WriteWord(adt.Data, byteOffset, value);

    public long GetBig(DisAdt adt, int byteOffset) => Layout.ReadBig(adt.Data, byteOffset);
    public void SetBig(DisAdt adt, int byteOffset, long value) => Layout.WriteBig(adt.Data, byteOffset, value);

    public double GetReal(DisAdt adt, int byteOffset) => Layout.ReadReal(adt.Data, byteOffset);
    public void SetReal(DisAdt adt, int byteOffset, double value) => Layout.WriteReal(adt.Data, byteOffset, value);

    public DisHeapObject? GetArrayPointer(DisArray array, int index, int slotOffset)
        => Resolve(Layout.ReadHandle(array.Data, array.Offset + index * array.ElementType.Size + slotOffset));

    public void SetArrayPointer(DisArray array, int index, int slotOffset, DisHeapObject? value)
        => Layout.WriteHandle(array.Data, array.Offset + index * array.ElementType.Size + slotOffset, value?.Handle ?? -1);

    public int GetArrayWord(DisArray array, int index, int slotOffset)
        => Layout.ReadWord(array.Data, array.Offset + index * array.ElementType.Size + slotOffset);

    public void SetArrayWord(DisArray array, int index, int slotOffset, int value)
        => Layout.WriteWord(array.Data, array.Offset + index * array.ElementType.Size + slotOffset, value);

    public byte GetArrayByte(DisArray array, int index)
        => Layout.ReadByte(array.Data, array.Offset + index * array.ElementType.Size);

    public void SetArrayByte(DisArray array, int index, byte value)
        => Layout.WriteByte(array.Data, array.Offset + index * array.ElementType.Size, value);

    private T Add<T>(T obj, int bytes) where T : DisHeapObject
    {
        int handle;
        if (_free.Count > 0)
        {
            handle = _free.Pop();
            _slots[handle] = obj;
        }
        else
        {
            handle = _slots.Count;
            _slots.Add(obj);
        }
        obj.Handle = handle;
        LiveCount++;
        BytesAllocated += bytes;
        return obj;
    }

    /// <summary>Create a headless memory Display and its standard colors.</summary>
    public DisDisplay NewDisplay(int width, int height)
    {
        if (width < 0 || height < 0) throw new ArgumentOutOfRangeException(nameof(width));
        var d = Add(new DisDisplay(this, DRect.Rect(0, 0, width, height)), checked(width * height * 4));
        return d;
    }

    /// <summary>Allocate a Draw.Image with a canonical RGBA pixel buffer.</summary>
    public DisImage NewImage(DisDisplay display, DRect r, DrawChans chans, int repl, int color)
    {
        r = r.Canon();
        int n = checked(r.Dx * r.Dy);
        var pixels = new uint[n];
        uint argb = DisImage.ColorToRgba(color);
        if (chans == DrawChans.Grey1 || chans == DrawChans.Grey2 || chans == DrawChans.Grey4 || chans == DrawChans.Grey8)
            argb = 0xff000000u | (argb & 0x00ffffffu);
        Array.Fill(pixels, argb);
        return Add(new DisImage(display, r, chans, repl, pixels), checked(n * 4));
    }

    public DisFont NewFont(string name, int height, int ascent, DisDisplay? display)
        => Add(new DisFont(name, height, ascent, display), 0);

    public DisScreen NewScreen(DisDisplay display, DisImage image)
        => Add(new DisScreen(display, image), 0);

    /// <summary>heapz()/heap(): zero the object, then set pointer slots to H.</summary>
    private void InitPointerSlots(byte[] data, DisTypeDescriptor type, int baseOffset, int count)
    {
        if (type.PointerMap.Length == 0) return;
        int slots = type.Size / Layout.WordBytes;
        for (int n = 0; n < count; n++)
        {
            int objBase = baseOffset + n * type.Size;
            for (int slot = 0; slot < slots; slot++)
                if (Layout.IsPointerSlot(type, slot))
                    Layout.WriteHandle(data, objBase + slot * Layout.WordBytes, -1);
        }
    }
}
