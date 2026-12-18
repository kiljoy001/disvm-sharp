using DisVM;
using DisVM.Draw;

namespace DisVM.Tests;

public sealed class DisHeapExtraTests
{
    private static DisTypeDescriptor Type(int size, params byte[] map)
        => new() { Id = -1, Size = size, PointerMap = map, FileOffset = 0 };

    [Fact]
    public void Resolve_IsAlive_and_allocation_validation()
    {
        var heap = new DisHeap(WordSize.Bits64);
        Assert.Null(heap.Resolve(-1));
        Assert.Null(heap.Resolve(0));
        Assert.Throws<ArgumentNullException>(() => heap.AllocateAdt(null!));
        Assert.Equal("negative Dis type size",
            Assert.Throws<ArgumentOutOfRangeException>(() => heap.AllocateAdt(Type(-1))).Message.Split('\n')[0].Split(" (Parameter")[0]);
        Assert.NotNull(heap.AllocateAdt(Type(0)));
        Assert.Throws<ArgumentNullException>(() => heap.AllocateArray(null!, 1));
        Assert.Equal("length", Assert.Throws<ArgumentOutOfRangeException>(() => heap.AllocateArray(Type(1), -1)).ParamName);
        Assert.Equal(0, heap.AllocateArray(Type(1), 0).Length);
        Assert.Throws<OverflowException>(() => heap.AllocateArray(Type(1 << 30), 4));
        Assert.Throws<ArgumentNullException>(() => heap.AllocateSlice(null!, 0, 0));
        Assert.Equal("value", Assert.Throws<ArgumentNullException>(() => heap.NewString(null!)).ParamName);
        Assert.Throws<ArgumentNullException>(() => heap.NewStringBytes(null!));
        Assert.Throws<ArgumentNullException>(() => heap.ConsRaw(null!, null, null));
        Assert.Throws<ArgumentNullException>(() => heap.NewModuleRef(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => heap.NewChannel(Type(1), -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => heap.NewDisplay(-1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => heap.NewDisplay(0, -1));

        var a = heap.NewString("a");
        Assert.Same(a, heap.Resolve(a.Handle));
        Assert.True(heap.IsAlive(a));
        a.Handle = 1;
        Assert.False(heap.IsAlive(a));
        var oneSlot = new DisHeap(WordSize.Bits64);
        var only = oneSlot.NewString("only");
        only.Handle = 1; // one past the last slot
        Assert.False(oneSlot.IsAlive(only));
        // Restore handle for later unreachable object tests via new object.
        var b = heap.NewString("b");
        heap.Collect();
        Assert.False(heap.IsAlive(b));
        Assert.Equal(-1, b.Handle);
        Assert.Equal(0, heap.LiveCount);
        Assert.Equal(1, heap.CollectionCount);
    }

    [Fact]
    public void Pointer_slot_initialization_and_memory_accounting()
    {
        var heap = new DisHeap(WordSize.Bits64);
        // Array element has pointer at slot0 only: both elements initialize to -1.
        var arr = heap.AllocateArray(Type(16, 0x80), 2);
        Assert.Equal(-1, heap.Layout.ReadHandle(arr.Data, 0));
        Assert.Equal(-1, heap.Layout.ReadHandle(arr.Data, 16));
        Assert.Equal(32, arr.Data.Length);
        Assert.Equal(32, heap.BytesAllocated);

        // Pointer bit beyond declared element size must stay untouched.
        var weird = Type(16, 0x00, 0x80); // bit for slot 8 only (beyond Size=16 on 64-bit)
        var arr2 = heap.AllocateArray(weird, 5);
        var before = arr2.Data.ToArray();
        // Allocation runs InitPointerSlots; slot 8 must not be initialized because it is past Size.
        Assert.Equal(before, arr2.Data);

        var weird2 = Type(16, 0x00, 0x20); // bit for slot 2 only
        var arr3 = heap.AllocateArray(weird2, 5);
        Assert.All(arr3.Data, b => Assert.Equal(0, b));

        var list = heap.Cons(DisValue.FromInt(1));
        long bytes = heap.BytesAllocated;
        heap.Cons(DisValue.FromInt(2), list);
        Assert.Equal(bytes + 16, heap.BytesAllocated);
        var raw = heap.ConsRaw(new byte[] { 1, 2, 3 }, null, null);
        Assert.Equal(new byte[] { 1, 2, 3 }, raw.HeadData);
        Assert.Equal(bytes + 16 + 19, heap.BytesAllocated);

        var opaque0 = heap.NewOpaque(new object());
        Assert.Empty(opaque0.Data);
        Assert.Same(Array.Empty<byte>(), opaque0.Data);
        var opaque2 = heap.NewOpaque(new object(), 2);
        Assert.Equal(2, opaque2.Data.Length);

        var ch = heap.NewChannel(Type(8), 2);
        Assert.Equal(8, ch.ElementSize);
        var ch0 = heap.NewChannel(Type(8), 0);
        Assert.Equal(8, ch0.ElementSize);
        Assert.Equal(18, heap.BytesAllocated - (bytes + 16 + 19));
    }

    [Fact]
    public void Slice_offsets_root_and_out_of_bounds()
    {
        var heap = new DisHeap(WordSize.Bits64);
        var elem = Type(8);
        var arr = heap.AllocateArray(elem, 6);
        for (int i = 0; i < 4; i++) heap.SetArrayWord(arr, i, 0, 100 + i);
        var s1 = heap.AllocateSlice(arr, 2, 2);
        Assert.Equal(16, s1.Offset);
        Assert.Equal(102, heap.GetArrayWord(s1, 0, 0));
        Assert.Same(arr, s1.Root);
        var s2 = heap.AllocateSlice(s1, 1, 1);
        Assert.Equal(24, s2.Offset);
        Assert.Same(arr, s2.Root);
        Assert.Equal(103, heap.GetArrayWord(s2, 0, 0));
        var empty = heap.AllocateSlice(arr, 6, 0);
        Assert.Equal(0, empty.Length);
        Assert.Equal(48, empty.Offset);
        Assert.Equal("array slice out of bounds", Assert.Throws<DisRuntimeException>(() => heap.AllocateSlice(arr, -1, 1)).Message);
        Assert.Equal("array slice out of bounds", Assert.Throws<DisRuntimeException>(() => heap.AllocateSlice(arr, 0, -1)).Message);
        Assert.Equal("array slice out of bounds", Assert.Throws<DisRuntimeException>(() => heap.AllocateSlice(arr, 4, 3)).Message);
        Assert.Equal("array slice out of bounds", Assert.Throws<DisRuntimeException>(() => heap.AllocateSlice(arr, 6, 1)).Message);

        // Typed array accessors honor slices and offsets.
        var pstr = heap.NewString("p");
        heap.SetArrayPointer(arr, 2, 0, pstr);
        Assert.Equal(pstr.Handle, heap.GetArrayWord(arr, 2, 0));
        var ptr = heap.GetArrayPointer(arr, 2, 0);
        Assert.Same(pstr, ptr);
        heap.SetArrayByte(arr, 3, 0x7f);
        Assert.Equal(0x7f, heap.GetArrayByte(arr, 3));
    }

    [Fact]
    public void Display_image_bytes_and_grey_alpha()
    {
        var heap = new DisHeap(WordSize.Bits64);
        long before = heap.BytesAllocated;
        var d0 = heap.NewDisplay(0, 0);
        Assert.Equal(16, heap.BytesAllocated - before);
        long start = heap.BytesAllocated;
        var d = heap.NewDisplay(3, 4);
        Assert.Equal(48 + 4 * 4 + 48, heap.BytesAllocated - start); // screen + 4 one-pixel images + display
        Assert.Equal(DRect.Rect(0, 0, 3, 4), d.Image.R);
        var img = d.NewImage(DRect.Rect(0, 0, 2, 3), DrawChans.RGBA32, 0, unchecked((int)0x80123456u));
        Assert.Equal(0x56801234u, img.GetRgba(0, 0));
        long beforeImg = heap.BytesAllocated;
        var img2 = d.NewImage(DRect.Rect(0, 0, 2, 3), DrawChans.RGBA32, 0, 0);
        Assert.Equal(24, heap.BytesAllocated - beforeImg);
        Assert.Equal(6, img2.ToRgbaArray().Length);
        foreach (var chans in new[] { DrawChans.Grey1, DrawChans.Grey2, DrawChans.Grey4, DrawChans.Grey8 })
        {
            var g = d.NewImage(DRect.Rect(0, 0, 1, 1), chans, 0, unchecked((int)0x80123456u));
            Assert.Equal(0xff801234u, g.GetRgba(0, 0));
        }
        Assert.Throws<OverflowException>(() => d.NewImage(DRect.Rect(0, 0, 65536, 65536), DrawChans.RGBA32, 0, 0));
        Assert.Throws<OverflowException>(() => d.NewImage(DRect.Rect(0, 0, 32768, 16384), DrawChans.RGBA32, 0, 0));
        Assert.Throws<OverflowException>(() => heap.NewDisplay(65536, 65536));
    }

    [Fact]
    public void Live_count_handle_bounds_and_null_work_slots()
    {
        Assert.Equal(-1, new DisString(Array.Empty<byte>()).Handle);
        var heap = new DisHeap(WordSize.Bits64);
        Assert.Equal(0, heap.LiveCount);
        var a = heap.NewString("a");
        Assert.Equal(1, heap.LiveCount);
        _ = heap.NewString("b");
        Assert.Equal(2, heap.LiveCount);

        // A raw root handle equal to the slot count is rejected without indexing.
        var oneSlot = new DisHeap(WordSize.Bits64);
        int w = oneSlot.Layout.WordBytes;
        var kept = oneSlot.NewString("kept");
        var raw = new byte[w];
        oneSlot.Layout.WriteHandle(raw, 0, 1);
        oneSlot.CollectWithRawRoots(Array.Empty<DisHeapObject?>(), new[] { (raw, Type(w, 0x80)) });
        Assert.False(oneSlot.IsAlive(kept));

        // A stale handle pointing into a freed slot is skipped while draining the mark stack.
        heap.Collect();
        Assert.False(heap.IsAlive(a));
        a.Handle = 0;
        heap.Collect(a);
        Assert.Equal(0, heap.LiveCount);
    }

    [Fact]
    public void Reference_scans_use_declared_slot_counts_and_word_offsets()
    {
        var heap = new DisHeap(WordSize.Bits64);
        int w = heap.Layout.WordBytes;
        _ = heap.NewString("dummy"); // ensure target handles are non-zero
        var target = heap.NewString("target");
        Assert.NotEqual(0, target.Handle);

        // Extra pointer-map bit outside the declared two-word size must not be scanned.
        var edgeElem = Type(2 * w, 0x20); // marks slot2 only
        var edgeArray = heap.AllocateArray(edgeElem, 1);
        Assert.Empty(heap.References(edgeArray).ToArray());
        var edgeChan = heap.NewChannel(edgeElem, 1);
        edgeChan.Buffer.Add(new byte[2 * w]);
        var modBuilder = new TestModuleBuilder(WordSize.Bits64);
        int frame = modBuilder.AddFrameType(0);
        modBuilder.Ret();
        var module = DisModule.Load(modBuilder.Build(0, frame), WordSize.Bits64);
        var frameObj = new DisFrame(1, module.GetType(frame)!, new byte[64], module);
        var sender = new DisProcess(1, module, Array.Empty<byte>(), frameObj, 0)
        {
            PendingValue = new byte[2 * w],
        };
        edgeChan.SendQueue.Enqueue(sender);
        Assert.Empty(heap.References(edgeChan).ToArray());

        // Pointer slot1 values and offsets are distinct from slot0 in buffers, pending values and module data.
        var ptrElem = Type(2 * w, 0x40); // marks slot1 only
        var chan = heap.NewChannel(ptrElem, 1);
        var value = new byte[2 * w];
        heap.Layout.WriteHandle(value, w, target.Handle);
        chan.Buffer.Add(value);
        Assert.Equal(new[] { target.Handle }, heap.References(chan).ToArray());
        var senderChan = heap.NewChannel(ptrElem, 1);
        var sender2 = new DisProcess(2, module, Array.Empty<byte>(), frameObj, 0) { PendingValue = value };
        senderChan.SendQueue.Enqueue(sender2);
        Assert.Equal(new[] { target.Handle }, heap.References(senderChan).ToArray());

        var data = new TestModuleBuilder(WordSize.Bits64);
        data.AddType(2 * w, 0x40);
        int df = data.AddFrameType(0);
        data.Ret();
        var dataMod = DisModule.Load(data.Build(0, df), WordSize.Bits64);
        var mp = new byte[2 * w];
        heap.Layout.WriteHandle(mp, w, target.Handle);
        var mr = heap.NewModuleRef("M", new ModuleInstance(dataMod, mp, Array.Empty<ModuleLink>()));
        Assert.Equal(new[] { target.Handle }, heap.References(mr).ToArray());
    }

    [Fact]
    public void Array_accessors_honor_nonzero_element_and_slot_offsets()
    {
        var heap = new DisHeap(WordSize.Bits64);
        int w = heap.Layout.WordBytes;
        var arr = heap.AllocateArray(Type(4 * w, 0x40), 2); // pointer at slot1 of each element
        var target = heap.NewString("target");
        heap.SetArrayPointer(arr, 1, w, target);
        Assert.Same(target, heap.GetArrayPointer(arr, 1, w));
        heap.SetArrayWord(arr, 1, 2 * w, 12345);
        Assert.Equal(12345, heap.GetArrayWord(arr, 1, 2 * w));
        Assert.Equal(0, heap.GetArrayWord(arr, 0, 2 * w));
        Assert.Equal(0, heap.GetArrayWord(arr, 1, 0));
    }

    [Fact]
    public void Raw_root_scanning_and_mark_sweep_counts()
    {
        var heap = new DisHeap(WordSize.Bits64);
        int w = heap.Layout.WordBytes;
        var live = heap.NewString("keep");
        // Raw root type with pointer at slot1; record handle at offset w.
        var type = Type(2 * w, 0x40);
        var data = new byte[2 * w];
        heap.Layout.WriteHandle(data, w, live.Handle);
        heap.CollectWithRawRoots(Array.Empty<DisHeapObject?>(), new[] { (data, type) });
        Assert.True(heap.IsAlive(live));
        Assert.Equal(1, heap.LiveCount);
        Assert.Equal(1, heap.CollectionCount);

        // Pointer at slot0 is ignored when map only points at slot1.
        var dead = heap.NewString("dead");
        var data0 = new byte[2 * w];
        heap.Layout.WriteHandle(data0, 0, dead.Handle);
        heap.CollectWithRawRoots(Array.Empty<DisHeapObject?>(), new[] { (data0, type) });
        Assert.False(heap.IsAlive(dead));

        // Out-of-range handle equal to slot count in a raw root is ignored.
        var badType = Type(w, 0x80);
        var badData = new byte[w];
        heap.Layout.WriteHandle(badData, 0, 9999);
        heap.CollectWithRawRoots(Array.Empty<DisHeapObject?>(), new[] { (badData, badType) });
        // A raw scope shorter than descriptor size scans zero slots.
        var shortData = new byte[4];
        heap.CollectWithRawRoots(Array.Empty<DisHeapObject?>(), new[] { (shortData, Type(w, 0x80)) });
        // A pointer bit for a slot beyond the descriptor size must not be scanned.
        var s4 = heap.NewString("slot4");
        var extra = new byte[5 * w];
        heap.Layout.WriteHandle(extra, 4 * w, s4.Handle);
        heap.CollectWithRawRoots(Array.Empty<DisHeapObject?>(), new[] { (extra, Type(2 * w, 0x08)) });
        Assert.False(heap.IsAlive(s4));
    }

    [Fact]
    public void References_for_each_heap_object_kind_and_loop_bounds()
    {
        var heap = new DisHeap(WordSize.Bits64);
        int w = heap.Layout.WordBytes;
        var s1 = heap.NewString("one");
        var s2 = heap.NewString("two");
        var s3 = heap.NewString("three");

        // DisAdt pointer slots at slot1, with extra map bits beyond declared size.
        var adtType = Type(2 * w, 0x60); // slots 1 and 2; only slot1 is inside Size
        var adt = heap.AllocateAdt(adtType);
        heap.SetPointer(adt, w, s1);
        var refs = heap.References(adt).ToList();
        Assert.Contains(s1.Handle, refs);
        Assert.DoesNotContain(s2.Handle, refs);
        // A map bit beyond the size (slot8) is not read.
        var adtType2 = Type(2 * w, 0x40, 0x80);
        var adt2 = heap.AllocateAdt(adtType2);
        heap.SetPointer(adt2, w, s1);
        Assert.Equal(new[] { s1.Handle }, heap.References(adt2).ToArray());

        // DisArray: Root plus pointer elements across slices.
        var elemType = Type(2 * w, 0x80); // pointer at element slot0
        var arr = heap.AllocateArray(elemType, 3);
        var slice = heap.AllocateSlice(arr, 1, 1);
        heap.SetArrayPointer(arr, 1, 0, s2);
        var arrayRefs = heap.References(slice).ToList();
        Assert.Contains(arr.Handle, arrayRefs);
        Assert.Contains(s2.Handle, arrayRefs);

        // Extra pointer slots within element size map boundary.
        var elemExtra = Type(2 * w, 0x80, 0x80); // slot0 and slot8 (past element size)
        var arr2 = heap.AllocateArray(elemExtra, 1);
        heap.SetArrayPointer(arr2, 0, 0, s1);
        Assert.Equal(new[] { s1.Handle }, heap.References(arr2).ToArray());

        // DisList tail, head ref and raw head pointer.
        var list = heap.Cons(DisValue.FromString(s1), heap.Cons(DisValue.FromString(s2)));
        var listRefs = heap.References(list).ToList();
        Assert.Contains(s1.Handle, listRefs);
        Assert.Contains(list.Tail!.Handle, listRefs);
        // Normal Cons with ElementType non-null but HeadData null must not dereference raw data.
        var typedList = heap.Cons(DisValue.Nil, null, Type(8));
        Assert.Empty(heap.References(typedList));
        // Raw list with ElementType pointer at slot1.
        var rawType = Type(2 * w, 0x40);
        var raw = new byte[2 * w];
        heap.Layout.WriteHandle(raw, w, s3.Handle);
        var rawList = heap.ConsRaw(raw, rawType, null);
        Assert.Contains(s3.Handle, heap.References(rawList));
        // Raw list with null element type must not dereference the type.
        Assert.Empty(heap.References(heap.ConsRaw(raw, null, null)));
        // Raw list with data shorter than descriptor and pointer at slot0 only: no extra slot scan.
        var shortRaw = heap.ConsRaw(new byte[w], Type(2 * w, 0x40), null);
        Assert.Empty(heap.References(shortRaw));

        // Display, image, screen, font references keep all expected nodes alive.
        var d = heap.NewDisplay(2, 2);
        var drefs = heap.References(d).ToList();
        Assert.Contains(d.Image.Handle, drefs);
        Assert.Contains(d.White.Handle, drefs);
        Assert.Contains(d.Black.Handle, drefs);
        Assert.Contains(d.Opaque.Handle, drefs);
        Assert.Contains(d.Transparent.Handle, drefs);
        var standalone = new DisImage(null, DRect.Rect(0, 0, 1, 1), DrawChans.RGBA32, 0, new uint[1]);
        Assert.Empty(heap.References(standalone));
        var imgWithDisplay = d.NewImage(DRect.Rect(0, 0, 1, 1), DrawChans.RGBA32, 0, 0);
        Assert.Equal(new[] { d.Handle }, heap.References(imgWithDisplay).ToArray());
        var screen = heap.NewScreen(d, d.Image);
        var srefs = heap.References(screen).ToList();
        Assert.Contains(d.Handle, srefs);
        Assert.Contains(d.Image.Handle, srefs);
        Assert.Contains(d.White.Handle, srefs);
        var font = heap.NewFont("f", 10, 8, d);
        Assert.Equal(new[] { d.Handle }, heap.References(font).ToArray());
        Assert.Empty(heap.References(heap.NewFont("f", 10, 8, null)));

        // DisModuleRef references module data pointers.
        var builder = new TestModuleBuilder(WordSize.Bits64);
        builder.AddType(2 * w, 0x40); // module data type id0 with pointer slot1
        int frame = builder.AddFrameType(0);
        builder.Ret();
        var module = DisModule.Load(builder.Build(0, frame), WordSize.Bits64);
        var mp = new byte[2 * w];
        heap.Layout.WriteHandle(mp, w, s1.Handle);
        var inst = new ModuleInstance(module, mp, Array.Empty<ModuleLink>());
        var mr = heap.NewModuleRef("M", inst);
        Assert.Equal(new[] { s1.Handle }, heap.References(mr).ToArray());
        // Short module data and null instance.
        var shortInst = new ModuleInstance(module, new byte[w], Array.Empty<ModuleLink>());
        Assert.Empty(heap.References(heap.NewModuleRef("M", shortInst)));
        Assert.Empty(heap.References(heap.NewModuleRef("M")));

        // DisChannel buffer and blocked sender pending values.
        var chanType = Type(2 * w, 0x40);
        var chan = heap.NewChannel(chanType, 1);
        var val = new byte[2 * w];
        heap.Layout.WriteHandle(val, w, s1.Handle);
        chan.Buffer.Add(val);
        Assert.Equal(new[] { s1.Handle }, heap.References(chan).ToArray());
        // Sender pending value included; sender without pending value skipped.
        var sender = new DisProcess(1, module, mp, new DisFrame(1, frameDesc(module), new byte[64], module), 0);
        sender.PendingValue = val;
        chan.SendQueue.Enqueue(sender);
        chan.SendQueue.Enqueue(new DisProcess(2, module, mp, sender.Frame, 0));
        Assert.Equal(new[] { s1.Handle, s1.Handle }, heap.References(chan).ToArray());
        // Null element type has no pointer references.
        var rawChan = heap.NewChannel(null, 1);
        rawChan.Buffer.Add(val);
        Assert.Empty(heap.References(rawChan));

        // GC from top-level roots keeps the graph alive; stale refs skipped.
        heap.Collect(d, list, slice, mr, chan, font, screen, rawList);
        Assert.True(heap.IsAlive(d.Image));
        Assert.True(heap.IsAlive(list.Tail!));
        Assert.True(heap.IsAlive(s3));
        Assert.True(heap.IsAlive(s1));
    }

    private static DisTypeDescriptor frameDesc(DisModule m) => m.GetType(m.EntryType)!;
}
