using DisVM;

namespace DisVM.Tests;

/// <summary>
/// Tiny in-test .dis assembler. It emits the real container format parsed by
/// DisModule.Load: header, code bytes with load.c operand encoding, type
/// descriptors, an empty data section (or a single module-data word type),
/// and the module name. No data initialisers are emitted.
/// </summary>
public sealed class TestModuleBuilder
{
    // isa.h addressing constants.
    private const int AMP = 0, AFP = 1, AIMM = 2;
    private const int AXNON = 0x00, AXIMM = 0x40, AXINF = 0x80;

    private readonly WordSize _wordSize;
    private readonly int _w;
    private readonly List<byte> _code = new();
    private readonly List<(int Size, byte[] Map)> _types = new();
    private int _instructionCount;

    public TestModuleBuilder(WordSize wordSize)
    {
        _wordSize = wordSize;
        _w = (int)wordSize / 8;
    }

    public int Word => _w;
    public int InstructionCount => _instructionCount;

    public int AddType(int size, params byte[] map)
    {
        _types.Add((size, map));
        return _types.Count - 1;
    }

    /// <summary>Frame with NREG saved slots plus <paramref name="localWords"/> locals.</summary>
    public int AddFrameType(int localWords, params int[] pointerLocalSlots)
    {
        int slots = 5 + localWords;
        int size = slots * _w;
        var map = new byte[(slots + 7) / 8];
        foreach (int slot in pointerLocalSlots)
        {
            if (slot < 0 || slot >= slots) throw new ArgumentOutOfRangeException(nameof(pointerLocalSlots));
            map[slot / 8] |= (byte)(0x80 >> (slot % 8));
        }
        return AddType(size, map);
    }

    public int AddWordType() => AddType(_w);

    public int LocalOffset(int localIndex) => (5 + localIndex) * _w;

    private static int Add(int middle, int src, int dst) => middle | (src << 3) | dst;

    public void Emit(Opcode op, int add, params int[] operands)
    {
        _code.Add((byte)op);
        _code.Add((byte)add);
        foreach (int operand in operands)
            EmitOperand(operand);
        _instructionCount++;
    }

    private void EmitOperand(int value)
    {
        if (value >= 0 && value <= 0x3f)
        {
            _code.Add((byte)value);
        }
        else if (value >= -64 && value < 0)
        {
            _code.Add((byte)(value & 0x7f));
        }
        else if (value >= -8192 && value <= 8191)
        {
            int hi = (value >> 8) & 0x3f;
            if (value < 0) hi |= 0x20;
            _code.Add((byte)(0x80 | hi));
            _code.Add((byte)(value & 0xff));
        }
        else
        {
            int hi = (value >> 24) & 0x1f;
            if (value < 0) hi |= 0x20;
            _code.Add((byte)(0xc0 | hi));
            _code.Add((byte)((value >> 16) & 0xff));
            _code.Add((byte)((value >> 8) & 0xff));
            _code.Add((byte)(value & 0xff));
        }
    }

    public void MovwImm(int value, int dstOffset)
        => Emit(Opcode.IMOVW, Add(AXNON, AIMM, AFP), value, dstOffset);

    public void Movw(int srcOffset, int dstOffset)
        => Emit(Opcode.IMOVW, Add(AXNON, AFP, AFP), srcOffset, dstOffset);

    public void MovwMpToFp(int mpOffset, int dstOffset)
        => Emit(Opcode.IMOVW, Add(AXNON, AMP, AFP), mpOffset, dstOffset);

    public void MovwFpToMp(int srcOffset, int mpOffset)
        => Emit(Opcode.IMOVW, Add(AXNON, AFP, AMP), srcOffset, mpOffset);

    public void New(int typeIndex, int dstOffset)
        => Emit(Opcode.INEW, Add(AXNON, AIMM, AFP), typeIndex, dstOffset);

    public void Consp(int srcOffset, int listSlotOffset)
        => Emit(Opcode.ICONSP, Add(AXNON, AFP, AFP), srcOffset, listSlotOffset);

    public void Tail(int srcOffset, int dstOffset)
        => Emit(Opcode.ITAIL, Add(AXNON, AFP, AFP), srcOffset, dstOffset);

    public void BeqwImm(int mImmediate, int sOffset, int target)
        => Emit(Opcode.IBEQW, Add(AXIMM, AFP, AIMM), mImmediate, sOffset, target);

    public void MovwImmToMp(int value, int mpOffset)
        => Emit(Opcode.IMOVW, Add(AXNON, AIMM, AMP), value, mpOffset);

    public void AddwFp(int mOffset, int sOffset, int dOffset)
        => Emit(Opcode.IADDW, Add(AXINF, AFP, AFP), mOffset, sOffset, dOffset);

    public void SubwImm(int mOffset, int imm, int dOffset)
        => Emit(Opcode.ISUBW, Add(AXINF, AIMM, AFP), mOffset, imm, dOffset);

    public void AddwImm(int mOffset, int imm, int dOffset)
        => Emit(Opcode.IADDW, Add(AXINF, AIMM, AFP), mOffset, imm, dOffset);

    public void MulwImm(int mOffset, int imm, int dOffset)
        => Emit(Opcode.IMULW, Add(AXINF, AIMM, AFP), mOffset, imm, dOffset);

    public void BgtwImm(int mImmediate, int sOffset, int target)
        => Emit(Opcode.IBGTW, Add(AXIMM, AFP, AIMM), mImmediate, sOffset, target);

    public void Frame(int typeIndex, int dstOffset)
        => Emit(Opcode.IFRAME, Add(AXNON, AIMM, AFP), typeIndex, dstOffset);

    public void Call(int frameSlotOffset, int target)
        => Emit(Opcode.ICALL, Add(AXNON, AFP, AIMM), frameSlotOffset, target);

    public void Spawn(int frameSlotOffset, int target)
        => Emit(Opcode.ISPAWN, Add(AXNON, AFP, AIMM), frameSlotOffset, target);

    public void Newcw(int capacity, int dstOffset)
        => Emit(Opcode.INEWCW, Add(AXIMM, 3 /*AXXX*/, AFP), capacity, dstOffset);

    public void NewcwMp(int capacity, int mpOffset)
        => Emit(Opcode.INEWCW, Add(AXIMM, 3 /*AXXX*/, AMP), capacity, mpOffset);

    public void Send(int valueOffset, int channelOffset)
        => Emit(Opcode.ISEND, Add(AXNON, AFP, AFP), valueOffset, channelOffset);

    public void Recv(int channelOffset, int valueOffset)
        => Emit(Opcode.IRECV, Add(AXNON, AFP, AFP), channelOffset, valueOffset);

    public void RecvMp(int mpChannelOffset, int valueOffset)
        => Emit(Opcode.IRECV, Add(AXNON, AMP, AFP), mpChannelOffset, valueOffset);

    /// <summary>MOVW MP[src] -> frame[baseSlot]+disp, i.e. through a frame pointer.</summary>
    public void MovwMpToFrameIndirect(int mpOffset, int baseSlotOffset, int dstOffset)
        => Emit(Opcode.IMOVW, Add(AXNON, AMP, 5 /*AIND|AFP*/), mpOffset, baseSlotOffset, dstOffset);

    /// <summary>MOVW immediate -> frame[baseSlot]+disp through a frame pointer.</summary>
    public void MovwImmToFrameIndirect(int value, int baseSlotOffset, int dstOffset)
        => Emit(Opcode.IMOVW, Add(AXNON, AIMM, 5 /*AIND|AFP*/), value, baseSlotOffset, dstOffset);

    /// <summary>MOVW immediate -> the address held in frame[baseSlot]+disp.</summary>
    public void MovwImmToIndirect(int value, int baseSlotOffset, int disp)
        => Emit(Opcode.IMOVW, Add(AXNON, AIMM, 5 /*AIND|AFP*/), value, baseSlotOffset, disp);

    /// <summary>MOVW from the address held in frame[baseSlot]+disp.</summary>
    public void MovwIndirectToFp(int baseSlotOffset, int disp, int dstOffset)
        => Emit(Opcode.IMOVW, Add(AXNON, 5 /*AIND|AFP*/, AFP), baseSlotOffset, disp, dstOffset);

    public void Newa(int typeIndex, int length, int dstOffset)
        => Emit(Opcode.INEWA, Add(AXIMM, AIMM, AFP), typeIndex, length, dstOffset);

    /// <summary>INDW array[index] -> address token written to outOffset.</summary>
    public void Indw(int outOffset, int arrayOffset, int indexOffset)
        => Emit(Opcode.IINDW, Add(AXINF, AFP, AFP), outOffset, arrayOffset, indexOffset);

    public void Ret() => Emit(Opcode.IRET, 0x3b); // AXXX|AXXX: no operands

    public void Jmp(int target) => Emit(Opcode.IJMP, Add(AXNON, 3 /*AXXX*/, AIMM), target);

    public byte[] Build(int entryPc, int entryType, int dataSize = 0)
    {
        var image = new List<byte>();
        WriteOperand(image, 819248); // XMAGIC
        WriteOperand(image, 0);      // rt: no HASLDT/HASEXCEPT
        WriteOperand(image, 65536);  // ss
        WriteOperand(image, _instructionCount);
        WriteOperand(image, dataSize);
        WriteOperand(image, _types.Count);
        WriteOperand(image, 0);      // lsize
        WriteOperand(image, entryPc);
        WriteOperand(image, entryType);

        image.AddRange(_code);

        for (int i = 0; i < _types.Count; i++)
        {
            var (size, map) = _types[i];
            WriteOperand(image, i);
            WriteOperand(image, size);
            WriteOperand(image, map.Length);
            image.AddRange(map);
        }

        image.Add(0); // end of module data records
        image.AddRange(System.Text.Encoding.UTF8.GetBytes("Test"));
        image.Add(0);
        return image.ToArray();
    }

    private static void WriteOperand(List<byte> image, int value)
    {
        if (value >= 0 && value <= 0x3f)
        {
            image.Add((byte)value);
        }
        else if (value >= -64 && value < 0)
        {
            image.Add((byte)(value & 0x7f));
        }
        else if (value >= -8192 && value <= 8191)
        {
            int hi = (value >> 8) & 0x3f;
            if (value < 0) hi |= 0x20;
            image.Add((byte)(0x80 | hi));
            image.Add((byte)(value & 0xff));
        }
        else
        {
            int hi = (value >> 24) & 0x1f;
            if (value < 0) hi |= 0x20;
            image.Add((byte)(0xc0 | hi));
            image.Add((byte)((value >> 16) & 0xff));
            image.Add((byte)((value >> 8) & 0xff));
            image.Add((byte)(value & 0xff));
        }
    }
}
