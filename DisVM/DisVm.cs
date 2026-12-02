namespace DisVM;

/// <summary>
/// Interpreter core. Instruction semantics follow purgatorio-64/libinterp/xec.c
/// (arithmetic/load/store: lines 37-137; branches: 90-119; frames/calls:
/// 340-396 and 657-725; allocation: 303-456; indirect indexing: 222-276).
/// Operand addressing follows libinterp/dec.c (D00-D3F direct modes,
/// D40+ middle-immediate modes) and include/isa.h:191-204.
///
/// Frames and module data are byte arrays because Dis operands are byte
/// offsets. Pointer slots hold pointer-sized heap handles; -1 is H.
/// </summary>
public sealed class DisVm
{
    private const int Nreg = 5; // REGLINK, REGFRAME, REGMOD, REGTYPE, REGRET (isa.h:219-224)

    private readonly Dictionary<string, DisModule> _modules = new(StringComparer.Ordinal);
    private readonly Dictionary<int, DisFrame> _frames = new();
    private readonly byte[] _immS = new byte[8];
    private readonly byte[] _immM = new byte[8];

    private DisModule? _module;
    private byte[] _mp = Array.Empty<byte>();
    private DisFrame? _frame;
    private int _nextFrame;
    private int _pc;
    private long _budget;
    private long _executed;
    private bool _halted;
    private int _exitCode;

    public DisVm(WordSize wordSize, TextWriter? output = null)
    {
        Layout = new WordLayout(wordSize);
        Heap = new DisHeap(wordSize);
        Output = output ?? TextWriter.Null;
    }

    public WordLayout Layout { get; }
    public DisHeap Heap { get; }
    public TextWriter Output { get; }
    public WordSize WordSize => Layout.WordSize;
    public IReadOnlyDictionary<string, DisModule> Modules => _modules;
    public DisFrame? CurrentFrame => _frame;
    public int Pc => _pc;

    public DisModule LoadModule(string path)
    {
        var module = DisModule.Load(path, WordSize);
        _modules[module.Name] = module;
        _modules[path] = module;
        return module;
    }

    public void RegisterModule(DisModule module) => _modules[module.Name] = module;

    public bool TryResolveModule(string name, out DisModule module)
        => _modules.TryGetValue(name, out module!);

    public DisExecutionResult Run(DisModule module, long instructionBudget = 1_000_000)
    {
        _module = module;
        _mp = CreateModuleData(module);
        _frames.Clear();
        _nextFrame = 0;
        _executed = 0;
        _budget = instructionBudget;
        _halted = false;
        _exitCode = 0;

        var entryType = module.GetType(module.EntryType)
            ?? throw new DisRuntimeException($"module {module.Name} has no entry frame type");
        _frame = AllocateFrame(entryType, module);
        _pc = module.EntryPc;

        while (!_halted)
        {
            if (_pc < 0 || _pc >= module.InstructionCount)
                throw new DisRuntimeException($"pc {_pc} outside module code");
            if (_budget-- <= 0)
                throw new DisRuntimeException("instruction budget exceeded");

            var inst = module.Instructions[_pc];
            _pc++;
            _executed++;
            Execute(inst);
        }

        return new DisExecutionResult(_frame!, _exitCode, _executed, new Dictionary<int, DisFrame>(_frames));
    }

    /// <summary>Create and initialise a module-data instance (MP).</summary>
    public byte[] CreateModuleData(DisModule module)
    {
        var mp = new byte[module.DeclaredDataSize];
        var mpType = module.GetType(0);
        if (mpType is not null)
            InitPointerSlots(mp, mpType, 0, mp.Length);

        var addrStack = new Stack<(byte[] Buffer, int Offset)>();
        byte[] cur = mp;
        int curOff = 0;

        foreach (var rec in module.DataRecords)
        {
            var payload = module.Image.AsSpan(rec.PayloadOffset, rec.PayloadLength);
            int at = curOff + rec.TargetOffset;
            switch (rec.Kind)
            {
                case 1: // DEFB
                    payload.CopyTo(cur.AsSpan(at, rec.PayloadLength));
                    break;
                case 2: // DEFW: 4-byte file words, pointer-sized slots in memory
                    for (int i = 0; i < rec.Count; i++)
                    {
                        int v = ReadBE32(payload[(i * 4)..]);
                        Ensure(cur, at + i * Layout.WordBytes, Layout.WordBytes);
                        Layout.WriteWord(cur, at + i * Layout.WordBytes, v);
                    }
                    break;
                case 3: // DEFS
                {
                    var s = Heap.NewString(System.Text.Encoding.UTF8.GetString(payload));
                    Ensure(cur, at, Layout.WordBytes);
                    Layout.WriteHandle(cur, at, s.Handle);
                    break;
                }
                case 4: // DEFF: two 4-byte words per value
                    for (int i = 0; i < rec.Count; i++)
                    {
                        int lo = ReadBE32(payload[(i * 8)..]);
                        int hi = ReadBE32(payload[(i * 8 + 4)..]);
                        long bits = ((long)(uint)hi << 32) | (uint)lo;
                        Ensure(cur, at + i * 8, 8);
                        Layout.WriteReal(cur, at + i * 8, BitConverter.Int64BitsToDouble(bits));
                    }
                    break;
                case 5: // DEFA: type index + element count
                {
                    int ti = rec.TypeIndex ?? throw new DisFormatException("DEFA without type");
                    int n = rec.Index ?? throw new DisFormatException("DEFA without length");
                    var elem = module.GetType(ti)
                        ?? throw new DisFormatException($"DEFA unknown type {ti}");
                    var array = Heap.AllocateArray(elem, n);
                    Ensure(cur, at, Layout.WordBytes);
                    Layout.WriteHandle(cur, at, array.Handle);
                    break;
                }
                case 6: // DIND: descend into array element
                {
                    int handle = Layout.ReadHandle(cur, at);
                    if (Heap.Resolve(handle) is not DisArray array)
                        throw new DisFormatException("DIND does not reference an array");
                    int idx = rec.Index ?? throw new DisFormatException("DIND without index");
                    addrStack.Push((cur, curOff));
                    cur = array.Data;
                    curOff = idx * array.ElementType.Size;
                    break;
                }
                case 7: // DAPOP
                    if (addrStack.Count == 0)
                        throw new DisFormatException("DAPOP with empty address stack");
                    (cur, curOff) = addrStack.Pop();
                    break;
                case 8: // DEFL
                    for (int i = 0; i < rec.Count; i++)
                    {
                        int hi = ReadBE32(payload[(i * 8)..]);
                        int lo = ReadBE32(payload[(i * 8 + 4)..]);
                        long v = ((long)hi << 32) | (uint)lo;
                        Ensure(cur, at + i * 8, 8);
                        Layout.WriteBig(cur, at + i * 8, v);
                    }
                    break;
                default:
                    throw new DisFormatException($"unsupported data record kind {rec.Kind}");
            }
        }
        return mp;
    }

    private DisFrame AllocateFrame(DisTypeDescriptor type, DisModule module)
    {
        if (type.Size < Nreg * Layout.WordBytes)
            throw new DisRuntimeException($"frame type {type.Id} is smaller than the register area");
        var data = new byte[type.Size];
        InitPointerSlots(data, type, 0, type.Size);
        var frame = new DisFrame(_nextFrame++, type, data, module);
        _frames[frame.Handle] = frame;
        return frame;
    }

    private void InitPointerSlots(byte[] data, DisTypeDescriptor type, int baseOffset, int totalSize)
    {
        if (type.PointerMap.Length == 0 || data.Length == 0) return;
        int slots = Math.Min(type.Size, totalSize) / Layout.WordBytes;
        for (int slot = 0; slot < slots; slot++)
        {
            int off = baseOffset + slot * Layout.WordBytes;
            if (off + Layout.WordBytes > data.Length) break;
            if (Layout.IsPointerSlot(type, slot))
                Layout.WriteHandle(data, off, -1);
        }
    }

    private static int ReadBE32(ReadOnlySpan<byte> p)
        => (p[0] << 24) | (p[1] << 16) | (p[2] << 8) | p[3];

    private static void Ensure(byte[] data, int offset, int size)
    {
        if (offset < 0 || size < 0 || offset > data.Length - size)
            throw new DisFormatException("module data initialiser out of range");
    }

    // --- operand addressing -------------------------------------------------

    private readonly struct Addr
    {
        public Addr(byte[] buffer, int offset) { Buffer = buffer; Offset = offset; }
        public byte[]? Buffer { get; }
        public int Offset { get; }
        public bool Valid => Buffer is not null;
    }

    private byte[] FrameData => _frame?.Data
        ?? throw new DisRuntimeException("no current frame");

    private Addr Source(DisInstruction i)
    {
        int mode = (i.Add >> 3) & 7;
        return mode switch
        {
            0 => new Addr(_mp, i.Source1!.Value),                       // AMP
            1 => new Addr(FrameData, i.Source1!.Value),                 // AFP
            2 => Immediate(_immS, i.Source1!.Value),                // AIMM
            4 => Indirect(_mp, i.Source1!.Value, i.Source2!.Value),     // AIND|AMP
            5 => Indirect(FrameData, i.Source1!.Value, i.Source2!.Value), // AIND|AFP
            _ => throw new DisRuntimeException($"unsupported source mode {mode}"),
        };
    }

    private Addr Destination(DisInstruction i)
    {
        int mode = i.Add & 7;
        return mode switch
        {
            0 => new Addr(_mp, i.Dest1!.Value),                         // AMP
            1 => new Addr(FrameData, i.Dest1!.Value),                   // AFP
            2 => throw new DisRuntimeException("immediate destination is a branch target"),
            4 => Indirect(_mp, i.Dest1!.Value, i.Dest2!.Value),         // AIND|AMP
            5 => Indirect(FrameData, i.Dest1!.Value, i.Dest2!.Value),   // AIND|AFP
            _ => throw new DisRuntimeException($"unsupported destination mode {mode}"),
        };
    }

    /// <summary>dec.c D00-D3F: AXNON makes the middle alias the destination.</summary>
    private Addr Middle(DisInstruction i)
    {
        return (i.Add & 0xC0) switch
        {
            0x00 => Destination(i),                     // AXNON
            0x40 => Immediate(_immM, i.Middle!.Value), // AXIMM
            0x80 => new Addr(FrameData, i.Middle!.Value),  // AXINF
            0xC0 => new Addr(_mp, i.Middle!.Value),        // AXINM
            _ => throw new DisRuntimeException("bad middle mode"),
        };
    }

    private Addr Immediate(byte[] scratch, int value)
    {
        Layout.WriteWord(scratch, 0, value);
        return new Addr(scratch, 0);
    }

    /// <summary>dec.c DIND: read a pointer slot, then add the displacement.</summary>
    private Addr Indirect(byte[] buffer, int baseOffset, int displacement)
    {
        int handle = Layout.ReadHandle(buffer, baseOffset);
        if (handle < 0)
            throw new DisRuntimeException("nil pointer in indirect addressing");
        var obj = Heap.Resolve(handle)
            ?? throw new DisRuntimeException($"stale heap handle {handle}");
        return obj switch
        {
            DisArray a => new Addr(a.Data, displacement),
            DisAdt d => new Addr(d.Data, displacement),
            _ => throw new DisRuntimeException("indirect addressing requires array/adt"),
        };
    }

    private int Target(DisInstruction i)
        => i.Dest1 ?? throw new DisRuntimeException("branch without target");

    private static byte RdB(Addr a) => a.Buffer![a.Offset];
    private static void WrB(Addr a, byte v) => a.Buffer![a.Offset] = v;
    private int RdW(Addr a) => Layout.ReadWord(a.Buffer!, a.Offset);
    private void WrW(Addr a, int v) => Layout.WriteWord(a.Buffer!, a.Offset, v);
    private long RdL(Addr a) => Layout.ReadBig(a.Buffer!, a.Offset);
    private void WrL(Addr a, long v) => Layout.WriteBig(a.Buffer!, a.Offset, v);
    private double RdF(Addr a) => Layout.ReadReal(a.Buffer!, a.Offset);
    private void WrF(Addr a, double v) => Layout.WriteReal(a.Buffer!, a.Offset, v);
    private int RdP(Addr a) => Layout.ReadHandle(a.Buffer!, a.Offset);
    private void WrP(Addr a, int v) => Layout.WriteHandle(a.Buffer!, a.Offset, v);
    private short RdS(Addr a) => BitConverter.ToInt16(a.Buffer!, a.Offset);
    private void WrS(Addr a, short v) => BitConverter.TryWriteBytes(a.Buffer!.AsSpan(a.Offset), v);

    private DisString Str(Addr a)
    {
        int h = RdP(a);
        if (Heap.Resolve(h) is not DisString s)
            throw new DisRuntimeException("string operand is not a string");
        return s;
    }

    // --- execution ----------------------------------------------------------

    private void Execute(DisInstruction inst)
    {
        var op = (Opcode)inst.Op;
        switch (op)
        {
            case Opcode.INOP:
            case Opcode.IRUNT:
                return;

            // loads/stores/moves: xec.c:37-53, 277-324
            case Opcode.IMOVB: WrB(Destination(inst), RdB(Source(inst))); return;
            case Opcode.IMOVW: WrW(Destination(inst), RdW(Source(inst))); return;
            case Opcode.IMOVF: WrF(Destination(inst), RdF(Source(inst))); return;
            case Opcode.IMOVL: WrL(Destination(inst), RdL(Source(inst))); return;
            case Opcode.IMOVP: WrP(Destination(inst), RdP(Source(inst))); return;
            case Opcode.IMOVM:
            {
                var s = Source(inst); var d = Destination(inst);
                Array.Copy(s.Buffer!, s.Offset, d.Buffer!, d.Offset, RdW(Middle(inst)));
                return;
            }

            // arithmetic/logic: xec.c:54-89
            case Opcode.IADDB: WrB(Destination(inst), (byte)(RdB(Middle(inst)) + RdB(Source(inst)))); return;
            case Opcode.IADDW: WrW(Destination(inst), RdW(Middle(inst)) + RdW(Source(inst))); return;
            case Opcode.IADDF: WrF(Destination(inst), RdF(Middle(inst)) + RdF(Source(inst))); return;
            case Opcode.IADDL: WrL(Destination(inst), RdL(Middle(inst)) + RdL(Source(inst))); return;
            case Opcode.ISUBB: WrB(Destination(inst), (byte)(RdB(Middle(inst)) - RdB(Source(inst)))); return;
            case Opcode.ISUBW: WrW(Destination(inst), RdW(Middle(inst)) - RdW(Source(inst))); return;
            case Opcode.ISUBF: WrF(Destination(inst), RdF(Middle(inst)) - RdF(Source(inst))); return;
            case Opcode.ISUBL: WrL(Destination(inst), RdL(Middle(inst)) - RdL(Source(inst))); return;
            case Opcode.IMULB: WrB(Destination(inst), (byte)(RdB(Middle(inst)) * RdB(Source(inst)))); return;
            case Opcode.IMULW: WrW(Destination(inst), unchecked(RdW(Middle(inst)) * RdW(Source(inst)))); return;
            case Opcode.IMULF: WrF(Destination(inst), RdF(Middle(inst)) * RdF(Source(inst))); return;
            case Opcode.IMULL: WrL(Destination(inst), RdL(Middle(inst)) * RdL(Source(inst))); return;
            case Opcode.IDIVB:
            {
                int s = RdB(Source(inst)); if (s == 0) throw new DisRuntimeException("divide by zero");
                WrB(Destination(inst), (byte)(RdB(Middle(inst)) / s)); return;
            }
            case Opcode.IDIVW:
            {
                int s = RdW(Source(inst)); if (s == 0) throw new DisRuntimeException("divide by zero");
                WrW(Destination(inst), RdW(Middle(inst)) / s); return;
            }
            case Opcode.IDIVL:
            {
                long s = RdL(Source(inst)); if (s == 0) throw new DisRuntimeException("divide by zero");
                WrL(Destination(inst), RdL(Middle(inst)) / s); return;
            }
            case Opcode.IDIVF: WrF(Destination(inst), RdF(Middle(inst)) / RdF(Source(inst))); return;
            case Opcode.IMODB:
            {
                int s = RdB(Source(inst)); if (s == 0) throw new DisRuntimeException("divide by zero");
                WrB(Destination(inst), (byte)(RdB(Middle(inst)) % s)); return;
            }
            case Opcode.IMODW:
            {
                int s = RdW(Source(inst)); if (s == 0) throw new DisRuntimeException("divide by zero");
                WrW(Destination(inst), RdW(Middle(inst)) % s); return;
            }
            case Opcode.IMODL:
            {
                long s = RdL(Source(inst)); if (s == 0) throw new DisRuntimeException("divide by zero");
                WrL(Destination(inst), RdL(Middle(inst)) % s); return;
            }
            case Opcode.IANDB: WrB(Destination(inst), (byte)(RdB(Middle(inst)) & RdB(Source(inst)))); return;
            case Opcode.IANDW: WrW(Destination(inst), RdW(Middle(inst)) & RdW(Source(inst))); return;
            case Opcode.IANDL: WrL(Destination(inst), RdL(Middle(inst)) & RdL(Source(inst))); return;
            case Opcode.IORB: WrB(Destination(inst), (byte)(RdB(Middle(inst)) | RdB(Source(inst)))); return;
            case Opcode.IORW: WrW(Destination(inst), RdW(Middle(inst)) | RdW(Source(inst))); return;
            case Opcode.IORL: WrL(Destination(inst), RdL(Middle(inst)) | RdL(Source(inst))); return;
            case Opcode.IXORB: WrB(Destination(inst), (byte)(RdB(Middle(inst)) ^ RdB(Source(inst)))); return;
            case Opcode.IXORW: WrW(Destination(inst), RdW(Middle(inst)) ^ RdW(Source(inst))); return;
            case Opcode.IXORL: WrL(Destination(inst), RdL(Middle(inst)) ^ RdL(Source(inst))); return;
            case Opcode.ISHLB: WrB(Destination(inst), (byte)(RdB(Middle(inst)) << RdW(Source(inst)))); return;
            case Opcode.ISHLW: WrW(Destination(inst), RdW(Middle(inst)) << (RdW(Source(inst)) & 31)); return;
            default:
                ExecuteExtended(inst, op);
                return;
        }
    }

    private void ExecuteExtended(DisInstruction inst, Opcode op)
    {
        switch (op)
        {
            case Opcode.ISHLW:
                WrW(Destination(inst), RdW(Middle(inst)) << (RdW(Source(inst)) & 31)); return;
            case Opcode.ISHRW:
                WrW(Destination(inst), RdW(Middle(inst)) >> (RdW(Source(inst)) & 31)); return;
            case Opcode.ILSRW:
                WrW(Destination(inst), (int)((uint)RdW(Middle(inst)) >> (RdW(Source(inst)) & 31))); return;
            case Opcode.ISHLL:
                WrL(Destination(inst), RdL(Middle(inst)) << (RdW(Source(inst)) & 63)); return;
            case Opcode.ISHRL:
                WrL(Destination(inst), RdL(Middle(inst)) >> (RdW(Source(inst)) & 63)); return;
            case Opcode.ILSRL:
                WrL(Destination(inst), (long)((ulong)RdL(Middle(inst)) >> (RdW(Source(inst)) & 63))); return;

            case Opcode.INEGF: WrF(Destination(inst), -RdF(Source(inst))); return;

            // conversions: xec.c:47-52, 121-147
            case Opcode.ICVTBW: WrW(Destination(inst), RdB(Source(inst))); return;
            case Opcode.ICVTWB: WrB(Destination(inst), (byte)RdW(Source(inst))); return;
            case Opcode.ICVTWF: WrF(Destination(inst), RdW(Source(inst))); return;
            case Opcode.ICVTFW:
            {
                double f = RdF(Source(inst));
                WrW(Destination(inst), (int)(f < 0 ? f - .5 : f + .5)); return;
            }
            case Opcode.ICVTWL: WrL(Destination(inst), RdW(Source(inst))); return;
            case Opcode.ICVTLW: WrW(Destination(inst), unchecked((int)RdL(Source(inst)))); return;
            case Opcode.ICVTLF: WrF(Destination(inst), RdL(Source(inst))); return;
            case Opcode.ICVTFL:
            {
                double f = RdF(Source(inst));
                WrL(Destination(inst), (long)(f < 0 ? f - .5 : f + .5)); return;
            }
            case Opcode.ICVTWS: WrS(Destination(inst), (short)RdW(Source(inst))); return;
            case Opcode.ICVTSW: WrW(Destination(inst), RdS(Source(inst))); return;
            case Opcode.ICVTRF: WrF(Destination(inst), BitConverter.Int32BitsToSingle(RdW(Source(inst)))); return;
            case Opcode.ICVTFR: WrW(Destination(inst), BitConverter.SingleToInt32Bits((float)RdF(Source(inst)))); return;

            // comparisons/branches: xec.c:90-119
            case Opcode.IBEQB: if (RdB(Source(inst)) == RdB(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBNEB: if (RdB(Source(inst)) != RdB(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBLTB: if (RdB(Source(inst)) < RdB(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBLEB: if (RdB(Source(inst)) <= RdB(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBGTB: if (RdB(Source(inst)) > RdB(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBGEB: if (RdB(Source(inst)) >= RdB(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBEQW: if (RdW(Source(inst)) == RdW(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBNEW: if (RdW(Source(inst)) != RdW(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBLTW: if (RdW(Source(inst)) < RdW(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBLEW: if (RdW(Source(inst)) <= RdW(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBGTW: if (RdW(Source(inst)) > RdW(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBGEW: if (RdW(Source(inst)) >= RdW(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBEQL: if (RdL(Source(inst)) == RdL(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBNEL: if (RdL(Source(inst)) != RdL(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBLTL: if (RdL(Source(inst)) < RdL(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBLEL: if (RdL(Source(inst)) <= RdL(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBGTL: if (RdL(Source(inst)) > RdL(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBGEL: if (RdL(Source(inst)) >= RdL(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBEQF: if (RdF(Source(inst)) == RdF(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBNEF: if (RdF(Source(inst)) != RdF(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBLTF: if (RdF(Source(inst)) < RdF(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBLEF: if (RdF(Source(inst)) <= RdF(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBGTF: if (RdF(Source(inst)) > RdF(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBGEF: if (RdF(Source(inst)) >= RdF(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBEQC: if (StringCompare(Str(Source(inst)), Str(Middle(inst))) == 0) _pc = Target(inst); return;
            case Opcode.IBNEC: if (StringCompare(Str(Source(inst)), Str(Middle(inst))) != 0) _pc = Target(inst); return;
            case Opcode.IBLTC: if (StringCompare(Str(Source(inst)), Str(Middle(inst))) < 0) _pc = Target(inst); return;
            case Opcode.IBLEC: if (StringCompare(Str(Source(inst)), Str(Middle(inst))) <= 0) _pc = Target(inst); return;
            case Opcode.IBGTC: if (StringCompare(Str(Source(inst)), Str(Middle(inst))) > 0) _pc = Target(inst); return;
            case Opcode.IBGEC: if (StringCompare(Str(Source(inst)), Str(Middle(inst))) >= 0) _pc = Target(inst); return;

            // addresses, lengths, allocation: xec.c:222-276, 303-456, 813-836
            case Opcode.ILENA:
            {
                int h = RdP(Source(inst));
                var a = h < 0 ? null : Heap.Resolve(h) as DisArray;
                WrW(Destination(inst), a?.Length ?? 0); return;
            }
            case Opcode.ILENC:
            {
                int h = RdP(Source(inst));
                WrW(Destination(inst), (h < 0 ? null : Heap.Resolve(h) as DisString)?.Length ?? 0); return;
            }
            case Opcode.ILENL:
            {
                int h = RdP(Source(inst));
                int n = 0;
                for (var l = h < 0 ? null : Heap.Resolve(h) as DisList; l is not null; l = l.Tail) n++;
                WrW(Destination(inst), n); return;
            }
            case Opcode.INEW:
            case Opcode.INEWZ:
            {
                int ti = RdW(Source(inst));
                var t = _frame!.Module.GetType(ti)
                    ?? throw new DisRuntimeException($"NEW unknown type {ti}");
                var adt = Heap.AllocateAdt(t);
                WrP(Destination(inst), adt.Handle); return;
            }
            case Opcode.INEWA:
            case Opcode.INEWAZ:
            {
                int ti = RdW(Middle(inst));
                var t = _frame!.Module.GetType(ti)
                    ?? throw new DisRuntimeException($"NEWA unknown type {ti}");
                int n = RdW(Source(inst));
                var a = Heap.AllocateArray(t, n);
                WrP(Destination(inst), a.Handle); return;
            }

            // frames/calls: xec.c:340-396, 657-725
            case Opcode.IFRAME:
            {
                int ti = inst.Source1 ?? throw new DisRuntimeException("FRAME without type");
                var t = _frame!.Module.GetType(ti)
                    ?? throw new DisRuntimeException($"FRAME unknown type {ti}");
                WrP(Destination(inst), AllocateFrame(t, _frame.Module).Handle); return;
            }
            case Opcode.ICALL:
            {
                int h = RdP(Source(inst));
                if (!_frames.TryGetValue(h, out var callee))
                    throw new DisRuntimeException("CALL target is not a frame");
                callee.SavedPc = _pc;
                callee.SavedFp = _frame!.Handle;
                _frame = callee;
                _pc = Target(inst);
                return;
            }
            case Opcode.IRET:
            {
                var f = _frame!;
                if (f.SavedFp < 0)
                {
                    _halted = true;
                    return;
                }
                if (!_frames.TryGetValue(f.SavedFp, out var caller))
                    throw new DisRuntimeException("RET to missing frame");
                _frame = caller;
                _pc = f.SavedPc;
                return;
            }
            case Opcode.IJMP: _pc = Target(inst); return;
            case Opcode.IEXIT: _halted = true; _exitCode = 0; return;

            default:
                throw new DisRuntimeException(
                    $"opcode {op} ({(byte)op}) is not implemented in this slice");
        }
    }

    private static int StringCompare(DisString a, DisString b)
        => a.Bytes.AsSpan().SequenceCompareTo(b.Bytes.AsSpan());
}
