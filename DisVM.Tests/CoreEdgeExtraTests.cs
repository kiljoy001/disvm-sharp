using System.Reflection;
using DisVM;
using DisVM.Draw;

namespace DisVM.Tests;

public sealed class CoreEdgeExtraTests
{
    [Fact]
    public void DisValue_kind_accessors_check_kind_and_report_it()
    {
        Assert.Equal((byte)7, DisValue.FromByte(7).AsByte);
        Assert.Equal(-3, DisValue.FromInt(-3).AsInt);
        Assert.Equal(long.MinValue + 1, DisValue.FromBig(long.MinValue + 1).AsBig);
        Assert.Equal(Math.PI, DisValue.FromReal(Math.PI).AsReal);

        var byteValue = DisValue.FromByte(1);
        var intValue = DisValue.FromInt(2);
        var bigValue = DisValue.FromBig(3);
        var realValue = DisValue.FromReal(4);
        var descriptor = new DisTypeDescriptor { Id = 0, Size = 1, PointerMap = Array.Empty<byte>(), FileOffset = 0 };
        var stringValue = DisValue.FromString(new DisString(new byte[] { (byte)'a' }));
        var arrayValue = DisValue.FromArray(new DisArray(descriptor, 0, Array.Empty<byte>()));
        var listValue = DisValue.FromList(new DisList(DisValue.Nil, null, null));
        var adtValue = DisValue.FromAdt(new DisAdt(descriptor, Array.Empty<byte>()));
        var moduleValue = DisValue.FromModule(new DisModuleRef("m"));

        Assert.Equal("value is Byte, not int", Assert.Throws<InvalidOperationException>(() => byteValue.AsInt).Message);
        Assert.Equal("value is Byte, not big", Assert.Throws<InvalidOperationException>(() => byteValue.AsBig).Message);
        Assert.Equal("value is Byte, not real", Assert.Throws<InvalidOperationException>(() => byteValue.AsReal).Message);
        Assert.Equal("value is Int, not byte", Assert.Throws<InvalidOperationException>(() => intValue.AsByte).Message);
        Assert.Equal("value is Int, not big", Assert.Throws<InvalidOperationException>(() => intValue.AsBig).Message);
        Assert.Equal("value is Int, not real", Assert.Throws<InvalidOperationException>(() => intValue.AsReal).Message);
        Assert.Equal("value is Big, not byte", Assert.Throws<InvalidOperationException>(() => bigValue.AsByte).Message);
        Assert.Equal("value is Big, not int", Assert.Throws<InvalidOperationException>(() => bigValue.AsInt).Message);
        Assert.Equal("value is Big, not real", Assert.Throws<InvalidOperationException>(() => bigValue.AsReal).Message);
        Assert.Equal("value is Real, not byte", Assert.Throws<InvalidOperationException>(() => realValue.AsByte).Message);
        Assert.Equal("value is Real, not int", Assert.Throws<InvalidOperationException>(() => realValue.AsInt).Message);
        Assert.Equal("value is Real, not big", Assert.Throws<InvalidOperationException>(() => realValue.AsBig).Message);

        Assert.Same(stringValue.Reference, stringValue.AsString);
        Assert.Same(arrayValue.Reference, arrayValue.AsArray);
        Assert.Same(listValue.Reference, listValue.AsList);
        Assert.Same(adtValue.Reference, adtValue.AsAdt);
        Assert.Same(moduleValue.Reference, moduleValue.AsModule);

        Assert.Equal("value is Byte, not string", Assert.Throws<InvalidOperationException>(() => byteValue.AsString).Message);
        Assert.Equal("value is Byte, not array", Assert.Throws<InvalidOperationException>(() => byteValue.AsArray).Message);
        Assert.Equal("value is Byte, not list", Assert.Throws<InvalidOperationException>(() => byteValue.AsList).Message);
        Assert.Equal("value is Byte, not adt", Assert.Throws<InvalidOperationException>(() => byteValue.AsAdt).Message);
        Assert.Equal("value is Byte, not module", Assert.Throws<InvalidOperationException>(() => byteValue.AsModule).Message);
    }

    [Fact]
    public void FromReference_recognizes_heap_objects_and_defaults_to_adt()
    {
        var descriptor = new DisTypeDescriptor { Id = 0, Size = 1, PointerMap = Array.Empty<byte>(), FileOffset = 0 };
        var s = new DisString(new byte[] { (byte)'x' });
        var a = new DisArray(descriptor, 0, Array.Empty<byte>());
        var l = new DisList(DisValue.Nil, null, null);
        var d = new DisAdt(descriptor, Array.Empty<byte>());
        var m = new DisModuleRef("m");
        Assert.Equal(DisValueKind.String, DisValue.FromReference(s).Kind);
        Assert.Equal(DisValueKind.Array, DisValue.FromReference(a).Kind);
        Assert.Equal(DisValueKind.List, DisValue.FromReference(l).Kind);
        Assert.Equal(DisValueKind.Adt, DisValue.FromReference(d).Kind);
        Assert.Equal(DisValueKind.Module, DisValue.FromReference(m).Kind);
        var opaque = new DisOpaque("opaque");
        Assert.Equal(DisValueKind.Adt, DisValue.FromReference(opaque).Kind);
        Assert.Same(opaque, DisValue.FromReference(opaque).Reference);
    }

    [Fact]
    public void DisRecords_decodes_slot_count_boundaries_and_pointer_offsets()
    {
        var l32 = new WordLayout(WordSize.Bits32);
        var four = new DisTypeDescriptor { Id = 0, Size = 4, PointerMap = new byte[] { 0x40 }, FileOffset = 0 };
        var one = four.Decode(l32);
        Assert.Equal(1, one.SlotCount);
        Assert.Empty(one.PointerOffsets);

        var eight = new DisTypeDescriptor { Id = 1, Size = 8, PointerMap = new byte[] { 0xE0, 0, 0, 0, 0x80 }, FileOffset = 0 };
        var two = eight.Decode(l32);
        Assert.Equal(2, two.SlotCount);
        Assert.Equal(new[] { 0, 4 }, two.PointerOffsets);
    }

    [Fact]
    public void HeadlessDisplayHost_tracks_open_present_and_close()
    {
        var host = new HeadlessDisplayHost();
        var display = new DisDisplay(new DisHeap(WordSize.Bits32), DRect.Rect(0, 0, 1, 1));
        var image = new DisImage(display, DRect.Rect(0, 0, 1, 1), DrawChans.RGBA32, 0, new uint[1]);
        Assert.False(host.IsOpen);
        host.Open(display, "test");
        Assert.True(host.IsOpen);
        Assert.Same(display, host.Display);
        host.Present(display);
        Assert.Equal(1, host.PresentCount);
        host.Close();
        Assert.False(host.IsOpen);
    }

    [Fact]
    public void WordLayout_rejects_invalid_mode_and_bounds()
    {
        Assert.Equal("wordSize", Assert.Throws<ArgumentOutOfRangeException>(() => new WordLayout((WordSize)0)).ParamName);
        var l32 = new WordLayout(WordSize.Bits32);
        var l64 = new WordLayout(WordSize.Bits64);
        var type = new DisTypeDescriptor { Id = 0, Size = 16, PointerMap = new byte[] { 0xC0 }, FileOffset = 0 };
        Assert.False(l32.IsPointerSlot(type, -1));
        Assert.True(l32.IsPointerSlot(type, 0));
        Assert.True(l32.IsPointerSlot(type, 1));
        Assert.False(l32.IsPointerSlot(type, 2));
        Assert.False(l32.IsPointerSlot(type, 8));
        Assert.True(l32.IsPointerOffset(type, 0));
        Assert.True(l32.IsPointerOffset(type, 4));
        Assert.False(l32.IsPointerOffset(type, -4));
        Assert.False(l32.IsPointerOffset(type, 16));
        Assert.False(l32.IsPointerOffset(type, 8));
        Assert.Equal(2, l32.PointerSlotCount(type));

        var edge = new DisTypeDescriptor { Id = 1, Size = 4, PointerMap = new byte[] { 0x40 }, FileOffset = 0 };
        Assert.Equal(0, l32.PointerSlotCount(edge));
        var far = new DisTypeDescriptor { Id = 2, Size = 8, PointerMap = new byte[] { 0xC0, 0, 0, 0, 0x80 }, FileOffset = 0 };
        Assert.Equal(2, l32.PointerSlotCount(far));
        var l64type = new DisTypeDescriptor { Id = 3, Size = 16, PointerMap = new byte[] { 0x80 }, FileOffset = 0 };
        Assert.Equal(1, l64.PointerSlotCount(l64type));
    }

    [Fact]
    public void WordLayout_accessors_throw_the_documented_range_error()
    {
        var l32 = new WordLayout(WordSize.Bits32);
        var l64 = new WordLayout(WordSize.Bits64);
        foreach (var layout in new[] { l32, l64 })
        {
            var tiny = new byte[1];
            AssertRangeError(() => layout.WriteWord(tiny, 0, 1));
            AssertRangeError(() => layout.ReadWord(tiny, 0));
            AssertRangeError(() => layout.WriteBig(tiny, 0, 1));
            AssertRangeError(() => layout.ReadBig(tiny, 0));
            AssertRangeError(() => layout.WriteReal(tiny, 0, 1));
            AssertRangeError(() => layout.ReadReal(tiny, 0));
            AssertRangeError(() => layout.WriteByte(Array.Empty<byte>(), 0, 1));
            AssertRangeError(() => layout.ReadByte(Array.Empty<byte>(), 0));
            AssertRangeError(() => layout.WriteHandle(tiny, 0, 1));
            AssertRangeError(() => layout.ReadHandle(tiny, 0));
            AssertRangeError(() => layout.ReadByte(new byte[4], -1));
        }
        var b32 = new byte[4];
        l32.WriteWord(b32, 0, -2);
        Assert.Equal(-2, l32.ReadWord(b32, 0));
        l32.WriteHandle(b32, 0, 123);
        Assert.Equal(123, l32.ReadHandle(b32, 0));
        var b64 = new byte[8];
        l64.WriteWord(b64, 0, -2);
        Assert.Equal(-2, l64.ReadWord(b64, 0));
        l64.WriteHandle(b64, 0, 456);
        Assert.Equal(456, l64.ReadHandle(b64, 0));
    }

    private static void AssertRangeError(Action action)
    {
        var ex = Assert.Throws<ArgumentOutOfRangeException>(action);
        Assert.Equal("offset", ex.ParamName);
        Assert.StartsWith("access outside Dis object", ex.Message);
    }

    [Fact]
    public void DisReader_bounds_operands_strings_and_end_state()
    {
        var empty = new DisReader(Array.Empty<byte>(), "empty");
        Assert.True(empty.AtEnd);
        Assert.Equal(0, empty.Remaining);
        Assert.Equal(0, empty.Length);
        Assert.Equal("empty: unexpected end of file (offset 0)", Assert.Throws<DisFormatException>(() => empty.ReadByte()).Message);
        Assert.Equal("empty: unexpected end of file (offset 0)", Assert.Throws<DisFormatException>(() => empty.PeekByte()).Message);

        var r = new DisReader(new byte[] { 0xab, 0xcd }, "src");
        Assert.Equal(0xab, r.PeekByte());
        Assert.Equal(2, r.Remaining);
        Assert.Equal(0xab, r.ReadByte());
        Assert.False(r.AtEnd);
        Assert.Equal("src: negative byte count -1 (offset 1)", Assert.Throws<DisFormatException>(() => r.ReadBytes(-1)).Message);
        Assert.Equal("src: truncated section: need 2 bytes, have 1 (offset 1)", Assert.Throws<DisFormatException>(() => r.ReadBytes(2)).Message);
        Assert.Equal("src: truncated data: need -1 bytes, have 1 (offset 1)", Assert.Throws<DisFormatException>(() => r.Skip(-1)).Message);
        Assert.Equal("src: truncated data: need 2 bytes, have 1 (offset 1)", Assert.Throws<DisFormatException>(() => r.Skip(2)).Message);
        r.Skip(1);
        Assert.True(r.AtEnd);
    }

    [Theory]
    [InlineData(new byte[] { 0x3f }, 63)]
    [InlineData(new byte[] { 0x7f }, -1)]
    [InlineData(new byte[] { 0x81, 0x23 }, 0x123)]
    [InlineData(new byte[] { 0xbe, 0xdd }, -0x123)]
    [InlineData(new byte[] { 0xc0, 0x01, 0x02, 0x03 }, 0x010203)]
    [InlineData(new byte[] { 0xff, 0xff, 0xff, 0x45 }, -187)]
    public void DisReader_decodes_operand_forms(byte[] bytes, int expected)
    {
        var r = new DisReader(bytes, "op");
        Assert.Equal(expected, r.ReadOperand());
        Assert.True(r.AtEnd);
    }

    [Fact]
    public void DisReader_reads_terminated_strings_and_rejects_missing_terminator()
    {
        var r = new DisReader(new byte[] { (byte)'a', (byte)'b', 0 }, "name");
        Assert.Equal("ab", r.ReadCString());
        Assert.Equal(0, r.Length - r.Position);
        var bad = new DisReader(new byte[] { (byte)'a' }, "name");
        Assert.Equal("name: unterminated string (offset 1)", Assert.Throws<DisFormatException>(() => bad.ReadCString()).Message);
    }
}

public sealed class CoreSmallBoundaryExtraTests
{
    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void WordLayout_checked_word_and_handle_overflow_and_pointer_boundaries(WordSize ws)
    {
        var layout = new WordLayout(ws);
        var overflow = new byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(overflow, 0x0000000100000005L);
        if (ws == WordSize.Bits64)
        {
            Assert.Throws<OverflowException>(() => layout.ReadWord(overflow, 0));
            Assert.Throws<OverflowException>(() => layout.ReadHandle(overflow, 0));
        }
        else
        {
            var w = new byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(w, 5);
            Assert.Equal(5, layout.ReadWord(w, 0));
            Assert.Equal(5, layout.ReadHandle(w, 0));
        }
        if (ws == WordSize.Bits32)
        {
            var extra = new DisTypeDescriptor { Id = 1, Size = 4, PointerMap = new byte[] { 0x40 }, FileOffset = 0 };
            Assert.False(layout.IsPointerOffset(extra, 4)); // byteOffset == Size with bit 1 set
            var farther = new DisTypeDescriptor { Id = 2, Size = 4, PointerMap = new byte[] { 0x60 }, FileOffset = 0 };
            Assert.False(layout.IsPointerOffset(farther, 8)); // byteOffset >= Size, slot 2 bit set
        }
    }

    [Fact]
    public void DisReader_four_byte_negative_operand_and_disword()
    {
        var op = new DisReader(new byte[] { 0xe0, 0x00, 0x00, 0x01 }, "op");
        Assert.Equal(unchecked((int)0xe0000001), op.ReadOperand());
        Assert.True(op.AtEnd);
        var dw = new DisReader(new byte[] { 0x12, 0x34, 0x56, 0x78 }, "w");
        Assert.Equal(0x12345678, dw.ReadDisWord());
        Assert.True(dw.AtEnd);
    }

    private static void Op(List<byte> b, int value)
    {
        if (value >= 0 && value <= 0x3f) b.Add((byte)value);
        else if (value >= -64 && value < 0) b.Add((byte)(value & 0x7f));
        else if (value >= -8192 && value <= 8191)
        {
            int hi = (value >> 8) & 0x3f;
            if (value < 0) hi |= 0x20;
            b.Add((byte)(0x80 | hi)); b.Add((byte)(value & 0xff));
        }
        else
        {
            int hi = (value >> 24) & 0x1f;
            if (value < 0) hi |= 0x20;
            b.Add((byte)(0xc0 | hi)); b.Add((byte)((value >> 16) & 0xff));
            b.Add((byte)((value >> 8) & 0xff)); b.Add((byte)value);
        }
    }

    private static byte[] MinimalForTests() 
    {
        var b = new List<byte>();
        Op(b, 819248);
        for (int i = 0; i < 8; i++) Op(b, 0);
        b.Add(0); b.Add((byte)'T'); b.Add(0);
        return b.ToArray();
    }

    [Fact]
    public void DisModule_signed_flag_zero_signature_type_boundaries_and_entry_fallback()
    {
        var normal = DisModule.Load(MinimalForTests(), WordSize.Bits32, "x");
        Assert.False(normal.IsSigned);
        // Signed image with zero-length signature is valid.
        var b = new List<byte>();
        Op(b, 923426);
        Op(b, 0);
        for (int i = 0; i < 8; i++) Op(b, 0);
        b.Add(0); b.Add((byte)'T'); b.Add(0);
        var signed = DisModule.Load(b.ToArray(), WordSize.Bits32, "s");
        Assert.True(signed.IsSigned);
        Assert.Equal("T", signed.Name);

        // Type id == hsize with zero size is accepted at the loader boundary.
        var tb = new List<byte>();
        Op(tb, 1); Op(tb, 0); Op(tb, 0);
        var header = new List<byte>(); Op(header, 819248);
        Op(header, 0); Op(header, 0); Op(header, 0); Op(header, 0);
        Op(header, 1); // hsize
        Op(header, 0); Op(header, 0); Op(header, 0);
        header.AddRange(tb);
        header.Add(0); header.Add((byte)'T'); header.Add(0);
        var tm = DisModule.Load(header.ToArray(), WordSize.Bits32, "t");
        var ty = Assert.Single(tm.Types);
        Assert.Equal(1, ty.Id);
        Assert.Equal(0, ty.Size);

        // Entry point falls back when pc or type is out of range.
        foreach (var ws in new[] { WordSize.Bits32, WordSize.Bits64 })
        {
            var mb = new TestModuleBuilder(ws);
            int frame = mb.AddFrameType(4);
            mb.Ret();
            var good = DisModule.Load(mb.Build(0, frame), ws);
            Assert.Equal(0, good.EntryPc);
            Assert.Equal(frame, good.EntryType);
            var badPc = DisModule.Load(mb.Build(1, frame), ws);
            Assert.Equal(0, badPc.EntryPc);
            Assert.Equal(-1, badPc.EntryType);
            var badType = DisModule.Load(mb.Build(0, -1), ws);
            Assert.Equal(0, badType.EntryPc);
            Assert.Equal(-1, badType.EntryType);
            var badHighType = DisModule.Load(mb.Build(0, 1), ws); // entryType == hsize
            Assert.Equal(0, badHighType.EntryPc);
            Assert.Equal(-1, badHighType.EntryType);
        }
    }

    [Fact]
    public void DisModule_rejects_huge_data_payload_with_exact_length_error()
    {
        var header = new List<byte>();
        Op(header, 819248);
        for (int i = 0; i < 8; i++) Op(header, 0);
        header.Add(0x80); // DEFL with count from operand
        Op(header, 0x10000000);
        Op(header, 0); // target
        var ex = Assert.Throws<DisFormatException>(() => DisModule.Load(header.ToArray(), WordSize.Bits32, "huge"));
        Assert.Contains("truncated data: need 2147483648 bytes", ex.Message);
    }

}
