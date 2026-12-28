using DisVM;

namespace DisVM.Tests;

public class HeapTests
{
    private static string FixtureRoot => Path.Combine(AppContext.BaseDirectory, "fixtures");

    private static DisModule Cat64()
        => DisModule.Load(Path.Combine(FixtureRoot, "purgatorio64", "cat.dis"), WordSize.Bits64);

    private static DisModule Cat32()
        => DisModule.Load(Path.Combine(FixtureRoot, "purgatorio32", "cat.dis"), WordSize.Bits32);

    [Fact]
    public void Adt_allocation_uses_descriptor_size_and_initialises_pointer_slots()
    {
        var m = Cat64();
        var type0 = m.Types[0]; // module data: size 96, map ff f0
        var heap = new DisHeap(WordSize.Bits64);
        var adt = heap.AllocateAdt(type0);

        Assert.Equal(96, adt.Data.Length);
        Assert.Equal(12, heap.Layout.PointerSlotCount(type0));
        for (int slot = 0; slot < 12; slot++)
            Assert.Equal(-1, heap.Layout.ReadHandle(adt.Data, slot * 8));
        // initmem() leaves non-pointer words zero; there are none in type 0.
        Assert.Equal(-1, heap.Layout.ReadHandle(adt.Data, 0));

        var child = heap.NewString("child");
        heap.SetPointer(adt, 0, child);
        Assert.Same(child, heap.GetPointer(adt, 0));
        heap.SetPointer(adt, 0, null);
        Assert.Null(heap.GetPointer(adt, 0));
    }

    [Fact]
    public void Gc_follows_only_descriptor_pointer_slots()
    {
        var type2 = Cat64().Types[2]; // size 80, map 00 c0 => slots 8 and 9 are pointers
        var heap = new DisHeap(WordSize.Bits64);
        var adt = heap.AllocateAdt(type2);
        var kept = heap.NewString("kept");
        var dropped = heap.NewString("dropped");

        heap.SetPointer(adt, 64, kept);  // pointer slot
        heap.SetPointer(adt, 0, dropped); // slot 0 is not a pointer per map

        heap.Collect(adt);

        Assert.True(heap.IsAlive(adt));
        Assert.True(heap.IsAlive(kept));
        Assert.False(heap.IsAlive(dropped));
    }

    [Fact]
    public void Array_allocation_and_element_access()
    {
        var m = Cat64();
        var byteType = m.Types[1]; // size 1, no pointers
        var heap = new DisHeap(WordSize.Bits64);
        var a = heap.AllocateArray(byteType, 10);

        Assert.Equal(10, a.Length);
        Assert.Equal(10, a.Data.Length);
        heap.SetArrayByte(a, 3, 0xab);
        Assert.Equal(0xab, heap.GetArrayByte(a, 3));
        Assert.Equal(0, heap.GetArrayByte(a, 4));
    }

    [Fact]
    public void Array_gc_scans_each_element_with_element_descriptor()
    {
        var type2 = Cat64().Types[2]; // element size 80, pointer slots 8,9
        var heap = new DisHeap(WordSize.Bits64);
        var a = heap.AllocateArray(type2, 2);
        var kept = heap.NewString("kept");
        var dropped = heap.NewString("dropped");

        heap.SetArrayPointer(a, 1, 64, kept);
        heap.SetArrayPointer(a, 0, 0, dropped);

        heap.Collect(a);

        Assert.True(heap.IsAlive(kept));
        Assert.False(heap.IsAlive(dropped));
    }

    [Fact]
    public void A_rune_with_no_utf8_of_its_own_is_written_as_the_error_rune()
    {
        var far = new DisString("a"u8).With(0, 0x110000);
        Assert.Equal(0x110000, far[0]);
        Assert.Equal(new byte[] { 0xEF, 0xBF, 0xBD }, far.Bytes);
        Assert.Equal("\uFFFD", far.ToString());
        // A negative int is no ASCII, and keeps its value in the string (insc).
        Assert.Equal(-77, new DisString("a"u8).With(0, -77)[0]);
    }

    [Fact]
    public void Strings_compare_by_the_rune_whatever_they_are_kept_as()
    {
        var plain = new DisString("ab"u8);
        var kept = new DisString("ab\u00e9"u8).Slice(0, 2);
        Assert.Equal(0, DisString.Compare(plain, kept));
        Assert.Equal(0, DisString.Compare(kept, plain));
        Assert.True(DisString.Compare(plain, new DisString("ab\u00e9"u8)) < 0);
        Assert.True(DisString.Compare(new DisString("\U0001F600"u8), new DisString("\uFFFD"u8)) > 0);
    }

    [Fact]
    public void String_value_and_length_in_runes()
    {
        var heap = new DisHeap(WordSize.Bits64);
        var s = heap.NewString("héllo"); // é is one rune and two UTF-8 bytes
        Assert.Equal(5, s.Length);
        Assert.Equal(6, s.Bytes.Length);
        Assert.Equal("héllo", s.ToString());

        var v = DisValue.FromString(s);
        Assert.Equal(DisValueKind.String, v.Kind);
        Assert.Same(s, v.AsString);
    }

    [Fact]
    public void List_value_and_tail_reachability()
    {
        var heap = new DisHeap(WordSize.Bits64);
        var tailValue = heap.NewString("tail");
        var tail = heap.Cons(DisValue.FromString(tailValue));
        var head = heap.Cons(DisValue.FromInt(42), tail);

        var v = DisValue.FromList(head);
        Assert.Equal(42, v.AsList.Head.AsInt);
        Assert.Same(tail, v.AsList.Tail);

        heap.Collect(head);
        Assert.True(heap.IsAlive(tail));
        Assert.True(heap.IsAlive(tailValue));
    }

    [Fact]
    public void Scalar_values_follow_dis_widths()
    {
        Assert.Equal(-1, DisValue.FromInt(-1).AsInt);
        Assert.Equal(1L << 40, DisValue.FromBig(1L << 40).AsBig);
        Assert.Equal(Math.PI, DisValue.FromReal(Math.PI).AsReal);
        Assert.Equal((byte)0xff, DisValue.FromByte(0xff).AsByte);
        Assert.Equal(DisValueKind.Nil, DisValue.Nil.Kind);
    }

    [Fact]
    public void Adt_and_module_reference_values()
    {
        var heap = new DisHeap(WordSize.Bits32);
        var adt = heap.AllocateAdt(Cat32().Types[2]);
        var mod = heap.NewModuleRef("Cat");

        Assert.Same(adt, DisValue.FromAdt(adt).AsAdt);
        Assert.Same(mod, DisValue.FromModule(mod).AsModule);
        Assert.Equal("Cat", mod.Name);
        Assert.Equal(40, adt.Data.Length); // 32-bit encoding of type 2
    }

    [Fact]
    public void Word_size_modes_use_different_slot_stride()
    {
        var m32 = Cat32();
        var m64 = Cat64();
        var t32 = m32.Types[2]; // size 40, map 00c0
        var t64 = m64.Types[2]; // size 80, same map

        var l32 = new WordLayout(WordSize.Bits32);
        var l64 = new WordLayout(WordSize.Bits64);

        Assert.True(l32.IsPointerOffset(t32, 32));
        Assert.False(l32.IsPointerOffset(t32, 64)); // beyond 32-bit object
        Assert.True(l64.IsPointerOffset(t64, 64));
        Assert.False(l64.IsPointerOffset(t64, 32)); // slot 4 is not a pointer

        // If the modes were conflated, one of these strides would be wrong.
        Assert.Equal(0, l32.ReadHandle(new byte[40], 32));
        var wide = new byte[80];
        l64.WriteWord(wide, 0, -1);
        Assert.Equal(-1, l64.ReadWord(wide, 0));
        Assert.Equal(new byte[] { 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff }, wide[..8]);
        Assert.NotEqual(t32.Size, t64.Size);
    }

    [Fact]
    public void Descriptor_member_pointers_decode_per_word_size()
    {
        var t32 = Cat32().Types[0]; // module data: 48 bytes, map ff f0
        var t64 = Cat64().Types[0]; // module data: 96 bytes, same map
        var d32 = t32.Decode(new WordLayout(WordSize.Bits32));
        var d64 = t64.Decode(new WordLayout(WordSize.Bits64));

        Assert.Equal(48, d32.Size);
        Assert.Equal(96, d64.Size);
        Assert.Equal(12, d32.PointerOffsets.Count);
        Assert.Equal(12, d64.PointerOffsets.Count);
        Assert.Equal(0, d32.PointerOffsets[0]);
        Assert.Equal(44, d32.PointerOffsets[^1]);
        Assert.Equal(0, d64.PointerOffsets[0]);
        Assert.Equal(88, d64.PointerOffsets[^1]);
        Assert.NotEqual(d32.PointerOffsets[^1], d64.PointerOffsets[^1]);
    }

    [Fact]
    public void Module_data_initialises_strings_from_real_data_records()
    {
        var module = Cat64();
        var vm = new DisVm(WordSize.Bits64);
        var mp = vm.CreateModuleData(module);

        var strings = module.DataRecords.Where(r => r.Kind == 3).ToList();
        Assert.NotEmpty(strings);
        foreach (var rec in strings)
        {
            int handle = vm.Layout.ReadHandle(mp, rec.TargetOffset);
            var s = Assert.IsType<DisString>(vm.Heap.Resolve(handle));
            var expected = module.GetDataPayload(rec).ToArray();
            Assert.Equal(expected, s.Bytes);
        }
    }

    [Fact]
    public void Nested_adt_and_array_of_pointers_are_traced()
    {
        var heap = new DisHeap(WordSize.Bits64);
        var nested = new DisTypeDescriptor
        {
            Id = 0, Size = 16, PointerMap = new byte[] { 0xc0 }, FileOffset = 0, // slots 0,1
        };
        var parent = heap.AllocateAdt(nested);
        var child = heap.AllocateAdt(nested);
        var grand = heap.NewString("grandchild");
        var array = heap.AllocateArray(nested, 2);

        heap.SetPointer(child, 0, grand);
        heap.SetPointer(parent, 0, child);
        heap.SetArrayPointer(array, 1, 0, child);

        heap.Collect(parent, array);
        Assert.True(heap.IsAlive(child));
        Assert.True(heap.IsAlive(grand));

        heap.SetPointer(parent, 0, null);
        heap.SetArrayPointer(array, 1, 0, null);
        heap.Collect(parent, array);
        Assert.False(heap.IsAlive(child));
        Assert.False(heap.IsAlive(grand));
    }

    [Fact]
    public void Channel_buffer_values_are_gc_roots()
    {
        var heap = new DisHeap(WordSize.Bits64);
        var ptr = new DisTypeDescriptor
        {
            Id = 0, Size = 8, PointerMap = new byte[] { 0x80 }, FileOffset = 0,
        };
        var channel = heap.NewChannel(ptr, 1);
        var queued = heap.NewString("queued");
        var value = new byte[8];
        heap.Layout.WriteHandle(value, 0, queued.Handle);
        channel.Buffer.Add(value);

        heap.Collect(channel);

        Assert.True(heap.IsAlive(queued));
    }

    [Fact]
    public void Freeing_and_reusing_handles_keeps_live_objects_valid()
    {
        var heap = new DisHeap(WordSize.Bits64);
        var a = heap.NewString("a");
        var b = heap.NewString("b");
        int oldHandle = b.Handle;

        heap.Collect(a);

        Assert.False(heap.IsAlive(b));
        var c = heap.NewString("c");
        Assert.Equal(oldHandle, c.Handle); // free list reused
        Assert.True(heap.IsAlive(a));
        Assert.Same(c, heap.Resolve(c.Handle));
    }
}
