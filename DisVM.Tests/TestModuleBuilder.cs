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
    private readonly List<byte> _data = new();
    private readonly List<(int Size, byte[] Map)> _types = new();
    private readonly List<string[]> _ldt = new();
    private readonly List<int[]> _ldtSigs = new();
    private readonly List<(int Pc, int DescriptorIndex, int Signature, string Name)> _links = new();
    private readonly List<(int Eoff, int Pc1, int Pc2, (string Name, int Pc)[] Cases, int DefaultPc)> _handlers = new();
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

    /// <summary>Emit a DEFS record (UTF-8 string at a module-data offset).</summary>
    public void AddDefS(string value, int targetOffset)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(value);
        // A count nibble of 0 means the count follows as an operand, so "" takes that form.
        if (bytes.Length is > 0 and <= 15)
            _data.Add((byte)((3 << 4) | bytes.Length));
        else
        {
            _data.Add(3 << 4);
            WriteOperand(_data, bytes.Length);
        }
        WriteOperand(_data, targetOffset);
        _data.AddRange(bytes);
    }

    /// <summary>Emit a DEFA record: an array of <paramref name="count"/> elements at a module-data offset.</summary>
    public void AddDefA(int typeIndex, int count, int targetOffset)
    {
        if (count is > 0 and <= 15)
            _data.Add((byte)((5 << 4) | count));
        else
        {
            _data.Add(5 << 4);
            WriteOperand(_data, count);
        }
        WriteOperand(_data, targetOffset);
        _data.Add((byte)(typeIndex >> 24));
        _data.Add((byte)(typeIndex >> 16));
        _data.Add((byte)(typeIndex >> 8));
        _data.Add((byte)typeIndex);
        _data.Add((byte)(count >> 24));
        _data.Add((byte)(count >> 16));
        _data.Add((byte)(count >> 8));
        _data.Add((byte)count);
    }

    /// <summary>Emit a one-word DEFW record.</summary>
    public void AddDefW(int value, int targetOffset)
    {
        _data.Add((byte)((2 << 4) | 1));
        WriteOperand(_data, targetOffset);
        _data.Add((byte)(value >> 24));
        _data.Add((byte)(value >> 16));
        _data.Add((byte)(value >> 8));
        _data.Add((byte)value);
    }

    public void AddDefB(byte value, int targetOffset)
    {
        _data.Add((byte)((1 << 4) | 1));
        WriteOperand(_data, targetOffset);
        _data.Add(value);
    }

    public void AddDefL(long value, int targetOffset)
    {
        _data.Add((byte)((8 << 4) | 1));
        WriteOperand(_data, targetOffset);
        WriteBe32((int)(value >> 32));
        WriteBe32((int)value);
    }

    public void AddDefF(double value, int targetOffset)
    {
        long bits = BitConverter.DoubleToInt64Bits(value);
        _data.Add((byte)((4 << 4) | 1));
        WriteOperand(_data, targetOffset);
        WriteBe32((int)(bits >> 32));
        WriteBe32((int)bits);
    }

    public void AddDefWValues(int[] values, int targetOffset)
    {
        int n = values.Length;
        if (n is > 0 and <= 15) _data.Add((byte)((2 << 4) | n));
        else { _data.Add(2 << 4); WriteOperand(_data, n); }
        WriteOperand(_data, targetOffset);
        foreach (int v in values) WriteBe32(v);
    }

    public void AddDefLValues(long[] values, int targetOffset)
    {
        int n = values.Length;
        if (n is > 0 and <= 15) _data.Add((byte)((8 << 4) | n));
        else { _data.Add(8 << 4); WriteOperand(_data, n); }
        WriteOperand(_data, targetOffset);
        foreach (long v in values) { WriteBe32((int)(v >> 32)); WriteBe32((int)v); }
    }

    public void AddDefFValues(double[] values, int targetOffset)
    {
        int n = values.Length;
        if (n is > 0 and <= 15) _data.Add((byte)((4 << 4) | n));
        else { _data.Add(4 << 4); WriteOperand(_data, n); }
        WriteOperand(_data, targetOffset);
        foreach (double v in values)
        {
            long bits = BitConverter.DoubleToInt64Bits(v);
            WriteBe32((int)(bits >> 32)); WriteBe32((int)bits);
        }
    }

    public void AddDefDind(int index, int targetOffset = 0)
    {
        _data.Add((byte)((6 << 4) | 1));
        WriteOperand(_data, targetOffset);
        WriteBe32(index);
    }

    public void AddDefDapop()
    {
        _data.Add((byte)((7 << 4) | 1));
        WriteOperand(_data, 0);
    }

    private void WriteBe32(int value)
    {
        _data.Add((byte)(value >> 24));
        _data.Add((byte)(value >> 16));
        _data.Add((byte)(value >> 8));
        _data.Add((byte)value);
    }

    /// <summary>Add a HASLDT import group; returns its ILOAD index.</summary>
    public int AddLinkage(params string[] imports)
    {
        _ldt.Add(imports);
        _ldtSigs.Add(new int[imports.Length]);
        return _ldt.Count - 1;
    }

    public int AddLinkageWithSignatures(params (string Name, int Signature)[] imports)
    {
        _ldt.Add(imports.Select(i => i.Name).ToArray());
        _ldtSigs.Add(imports.Select(i => i.Signature).ToArray());
        return _ldt.Count - 1;
    }

    public void AddExternalLink(int pc, int descriptorIndex, int signature, string name)
        => _links.Add((pc, descriptorIndex, signature, name));

    public void AddHandler(int eoff, int pc1, int pc2, int defaultPc, params (string Name, int Pc)[] cases)
        => _handlers.Add((eoff, pc1, pc2, cases, defaultPc));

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

    public void Iload(int mpNameOffset, int group, int dstOffset)
        => Emit(Opcode.ILOAD, Add(AXIMM, AMP, AFP), group, mpNameOffset, dstOffset);

    public void Mframe(int moduleSlotOffset, int linkIndex, int dstOffset)
        => Emit(Opcode.IMFRAME, Add(AXIMM, AFP, AFP), linkIndex, moduleSlotOffset, dstOffset);

    public void Mcall(int frameSlotOffset, int linkIndex, int moduleSlotOffset)
        => Emit(Opcode.IMCALL, Add(AXIMM, AFP, AFP), linkIndex, frameSlotOffset, moduleSlotOffset);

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

    public void MovwIndirectToIndirect(int srcBase, int srcDisp, int dstBase, int dstDisp)
        => Emit(Opcode.IMOVW, Add(AXNON, 5 /*AIND|AFP*/, 5 /*AIND|AFP*/),
            srcBase, srcDisp, dstBase, dstDisp);

    public void MovwFpToIndirect(int srcOffset, int baseSlotOffset, int disp)
        => Emit(Opcode.IMOVW, Add(AXNON, AFP, 5 /*AIND|AFP*/), srcOffset, baseSlotOffset, disp);

    public void Newa(int typeIndex, int length, int dstOffset)
        => Emit(Opcode.INEWA, Add(AXIMM, AIMM, AFP), typeIndex, length, dstOffset);

    /// <summary>INDW array[index] -> address token written to outOffset.</summary>
    public void Indw(int outOffset, int arrayOffset, int indexOffset)
        => Emit(Opcode.IINDW, Add(AXINF, AFP, AFP), outOffset, arrayOffset, indexOffset);

    public void Ret() => Emit(Opcode.IRET, 0x3b); // AXXX|AXXX: no operands

    public void Jmp(int target) => Emit(Opcode.IJMP, Add(AXNON, 3 /*AXXX*/, AIMM), target);

    public void Raise(int stringOffset)
        => Emit(Opcode.IRAISE, Add(AXNON, AFP, 3 /*AXXX*/), stringOffset);

    public byte[] Build(int entryPc, int entryType, int dataSize = 0)
    {
        var image = new List<byte>();
        WriteOperand(image, 819248); // XMAGIC
        int rt = (_ldt.Count > 0 ? 0x40 : 0) | (_handlers.Count > 0 ? 0x20 : 0);
        WriteOperand(image, rt); // HASLDT when imports exist, HASEXCEPT when handlers exist
        WriteOperand(image, 65536);  // ss
        WriteOperand(image, _instructionCount);
        WriteOperand(image, dataSize);
        WriteOperand(image, _types.Count);
        WriteOperand(image, _links.Count); // lsize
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

        image.AddRange(_data);
        image.Add(0); // end of module data records
        image.AddRange(System.Text.Encoding.UTF8.GetBytes("Test"));
        image.Add(0);
        foreach (var link in _links)
        {
            WriteOperand(image, link.Pc);
            WriteOperand(image, link.DescriptorIndex);
            WriteWordBE(image, link.Signature);
            image.AddRange(System.Text.Encoding.UTF8.GetBytes(link.Name));
            image.Add(0);
        }

        if (_ldt.Count > 0)
        {
            WriteOperand(image, _ldt.Count);
            for (int gi = 0; gi < _ldt.Count; gi++)
            {
                var group = _ldt[gi];
                var sigs = _ldtSigs[gi];
                WriteOperand(image, group.Length);
                for (int j = 0; j < group.Length; j++)
                {
                    WriteWordBE(image, sigs[j]);
                    image.AddRange(System.Text.Encoding.UTF8.GetBytes(group[j]));
                    image.Add(0);
                }
            }
            image.Add(0); // load.c istream++ after the table
        }
        if (_handlers.Count > 0)
        {
            WriteOperand(image, _handlers.Count);
            foreach (var h in _handlers)
            {
                WriteOperand(image, h.Eoff);
                WriteOperand(image, h.Pc1);
                WriteOperand(image, h.Pc2);
                WriteOperand(image, 0); // exception type index (unused)
                WriteOperand(image, h.Cases.Length);
                foreach (var c in h.Cases)
                {
                    image.AddRange(System.Text.Encoding.UTF8.GetBytes(c.Name));
                    image.Add(0);
                    WriteOperand(image, c.Pc);
                }
                WriteOperand(image, h.DefaultPc);
            }
        }
        return image.ToArray();
    }

    private static void WriteWordBE(List<byte> image, int value)
    {
        image.Add((byte)(value >> 24)); image.Add((byte)(value >> 16));
        image.Add((byte)(value >> 8)); image.Add((byte)value);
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
