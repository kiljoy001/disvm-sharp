using System.Buffers.Binary;

namespace DisVM;

/// <summary>
/// The interpretation of pointer-sized storage for one VM mode.
/// isa.h:226 <c>IBY2WD = sizeof(void*)</c> — 4 on 32-bit, 8 on 64-bit.
/// Type descriptors are read verbatim from the .dis file
/// (libinterp/load.c:254-279); the file's sizes/maps are already in the
/// selected ABI's units, so the same descriptor bytes are walked with a
/// 4- or 8-byte stride. The two real trees confirm this: purgatorio/dis
/// (IBY2WD=4) and purgatorio-64/dis encode cat's module type as 48 vs 96
/// bytes with the same pointer map 0xff 0xf0.
/// </summary>
public sealed class WordLayout
{
    public WordLayout(WordSize wordSize)
    {
        if (wordSize != WordSize.Bits32 && wordSize != WordSize.Bits64)
            throw new ArgumentOutOfRangeException(nameof(wordSize));
        WordSize = wordSize;
    }

    public WordSize WordSize { get; }
    public int WordBytes => (int)WordSize / 8;

    /// <summary>Slot index of a descriptor byte offset (offsets are word-aligned).</summary>
    public int SlotIndex(int byteOffset) => byteOffset / WordBytes;

    /// <summary>
    /// heap.c:336-360 initmem()/markheap(): each map byte covers eight WORD
    /// slots, most-significant bit first.
    /// </summary>
    public bool IsPointerSlot(DisTypeDescriptor type, int slotIndex)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (slotIndex < 0) return false;
        // Stryker disable once Bitwise : slotIndex is non-negative here, so >> is a logical shift
        int mapByte = slotIndex >> 3;
        if (mapByte >= type.PointerMap.Length) return false;
        // Stryker disable once Bitwise : 0x80 is non-negative, so >> and >>> agree for 0..7
        int bit = 0x80 >> (slotIndex & 7);
        return (type.PointerMap[mapByte] & bit) != 0;
    }

    public bool IsPointerOffset(DisTypeDescriptor type, int byteOffset)
        => byteOffset >= 0 && byteOffset < type.Size
           && IsPointerSlot(type, SlotIndex(byteOffset));

    /// <summary>Number of pointer slots within the object's actual size.</summary>
    public int PointerSlotCount(DisTypeDescriptor type)
    {
        int slots = type.Size / WordBytes;
        int n = 0;
        for (int i = 0; i < slots; i++)
            if (IsPointerSlot(type, i)) n++;
        return n;
    }

    /// <summary>
    /// Dis <c>int</c>/<c>w</c> is 32-bit but lives in a word slot. xec.c:30-35
    /// CW() sign-extends every w-typed result into the pointer-sized slot.
    /// </summary>
    public void WriteWord(Span<byte> data, int offset, int value)
    {
        CheckRange(data, offset, WordBytes);
        if (WordBytes == 4)
            BinaryPrimitives.WriteInt32LittleEndian(data[offset..], value);
        else
            BinaryPrimitives.WriteInt64LittleEndian(data[offset..], value);
    }

    public int ReadWord(ReadOnlySpan<byte> data, int offset)
    {
        CheckRange(data, offset, WordBytes);
        return WordBytes == 4
            ? BinaryPrimitives.ReadInt32LittleEndian(data[offset..])
            : checked((int)BinaryPrimitives.ReadInt64LittleEndian(data[offset..]));
    }

    public void WriteBig(Span<byte> data, int offset, long value)
    {
        CheckRange(data, offset, 8);
        BinaryPrimitives.WriteInt64LittleEndian(data[offset..], value);
    }

    public long ReadBig(ReadOnlySpan<byte> data, int offset)
    {
        CheckRange(data, offset, 8);
        return BinaryPrimitives.ReadInt64LittleEndian(data[offset..]);
    }

    public void WriteReal(Span<byte> data, int offset, double value)
    {
        CheckRange(data, offset, 8);
        BinaryPrimitives.WriteDoubleLittleEndian(data[offset..], value);
    }

    public double ReadReal(ReadOnlySpan<byte> data, int offset)
    {
        CheckRange(data, offset, 8);
        return BinaryPrimitives.ReadDoubleLittleEndian(data[offset..]);
    }

    public void WriteByte(Span<byte> data, int offset, byte value)
    {
        CheckRange(data, offset, 1);
        data[offset] = value;
    }

    public byte ReadByte(ReadOnlySpan<byte> data, int offset)
    {
        CheckRange(data, offset, 1);
        return data[offset];
    }

    /// <summary>Heap references are pointer-sized handles; -1 is Dis nil (H).</summary>
    public void WriteHandle(Span<byte> data, int offset, int handle)
    {
        CheckRange(data, offset, WordBytes);
        if (WordBytes == 4)
            BinaryPrimitives.WriteInt32LittleEndian(data[offset..], handle);
        else
            BinaryPrimitives.WriteInt64LittleEndian(data[offset..], handle);
    }

    public int ReadHandle(ReadOnlySpan<byte> data, int offset)
    {
        CheckRange(data, offset, WordBytes);
        return WordBytes == 4
            ? BinaryPrimitives.ReadInt32LittleEndian(data[offset..])
            : checked((int)BinaryPrimitives.ReadInt64LittleEndian(data[offset..]));
    }

    private static void CheckRange(ReadOnlySpan<byte> data, int offset, int size)
    {
        if (offset < 0 || size < 0 || offset > data.Length - size)
            throw new ArgumentOutOfRangeException(nameof(offset), "access outside Dis object");
    }
}
