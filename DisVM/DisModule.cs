namespace DisVM;

/// <summary>
/// A parsed .dis module image. This is the slice-(a) loader: it walks the
/// whole file (including code operands, type descriptors and data/link
/// records, which are needed to find later sections) but does not execute or
/// materialise runtime heap objects.
///
/// Section order and field encodings follow purgatorio-64/libinterp/load.c
/// parsemod(): magic, runtime flags, stack size, code/type/data/link counts,
/// entry pc/type, code stream, heap type descriptors, module data, module
/// name, external links, optional linkage descriptors, optional exceptions.
/// </summary>
public sealed class DisModule
{
    // include/isa.h runtime flags.
    public const int MustCompile = 1 << 0;
    public const int DontCompile = 1 << 1;
    public const int SharedMp = 1 << 2;
    public const int DynMod = 1 << 3;
    public const int HasLdt0 = 1 << 4;      // obsolete
    public const int HasExcept = 1 << 5;
    public const int HasLdt = 1 << 6;

    private readonly List<DisInstruction> _instructions;
    private readonly List<DisTypeDescriptor> _types;
    private readonly List<DisDataRecord> _dataRecords;
    private readonly List<DisExternalLink> _externalLinks;
    private readonly List<DisLinkageDescriptor> _linkageDescriptors;
    private readonly List<DisHandler> _handlers;

    private DisModule(
        string source,
        WordSize wordSize,
        int magic,
        bool signed,
        int runtimeFlags,
        int stackSize,
        int declaredDataSize,
        int entryPc,
        int entryType,
        int codeOffset,
        int codeLength,
        int typeOffset,
        int typeLength,
        int dataOffset,
        int dataLength,
        int linkOffset,
        int linkLength,
        int linkageDescriptorOffset,
        int linkageDescriptorLength,
        int exceptionOffset,
        int exceptionLength,
        string name,
        List<DisInstruction> instructions,
        List<DisTypeDescriptor> types,
        List<DisDataRecord> dataRecords,
        List<DisExternalLink> externalLinks,
        List<DisLinkageDescriptor> linkageDescriptors,
        int ldtImportCount,
        int exceptionCount,
        List<DisHandler> handlers)
    {
        Source = source;
        WordSize = wordSize;
        Magic = magic;
        IsSigned = signed;
        RuntimeFlags = runtimeFlags;
        StackSize = stackSize;
        DeclaredDataSize = declaredDataSize;
        EntryPc = entryPc;
        EntryType = entryType;
        CodeOffset = codeOffset;
        CodeLength = codeLength;
        TypeOffset = typeOffset;
        TypeLength = typeLength;
        DataOffset = dataOffset;
        DataLength = dataLength;
        LinkOffset = linkOffset;
        LinkLength = linkLength;
        LinkageDescriptorOffset = linkageDescriptorOffset;
        LinkageDescriptorLength = linkageDescriptorLength;
        ExceptionOffset = exceptionOffset;
        ExceptionLength = exceptionLength;
        Name = name;
        _instructions = instructions;
        _types = types;
        _dataRecords = dataRecords;
        _externalLinks = externalLinks;
        _linkageDescriptors = linkageDescriptors;
        LdtImportCount = ldtImportCount;
        ExceptionCount = exceptionCount;
        _handlers = handlers;
    }

    public string Source { get; }
    internal byte[] Image { get; private set; } = Array.Empty<byte>();
    public WordSize WordSize { get; }
    public int Magic { get; }
    public bool IsSigned { get; }
    public int RuntimeFlags { get; }
    public int StackSize { get; }
    public int DeclaredDataSize { get; }
    public int EntryPc { get; }
    public int EntryType { get; }
    public string Name { get; }

    public int InstructionCount => _instructions.Count;
    public int TypeCount => _types.Count;
    public int ExternalLinkCount => _externalLinks.Count;
    public int LdtImportCount { get; }
    public int ExceptionCount { get; }

    public IReadOnlyList<DisHandler> Handlers => _handlers;

    /// <summary>Type descriptor by its in-file id (load.c m->type[id]).</summary>
    public DisTypeDescriptor? GetType(int id) => _types.FirstOrDefault(t => t.Id == id);

    /// <summary>Raw payload bytes for a data-initialiser record.</summary>
    public ReadOnlySpan<byte> GetDataPayload(DisDataRecord record)
        => Image.AsSpan(record.PayloadOffset, record.PayloadLength);

    public IReadOnlyList<DisInstruction> Instructions => _instructions;
    public IReadOnlyList<DisTypeDescriptor> Types => _types;
    public IReadOnlyList<DisDataRecord> DataRecords => _dataRecords;
    public IReadOnlyList<DisExternalLink> ExternalLinks => _externalLinks;
    public IReadOnlyList<DisLinkageDescriptor> LinkageDescriptors => _linkageDescriptors;

    // Byte spans of each encoded section, for debugging/das-style tooling.
    public int CodeOffset { get; }
    public int CodeLength { get; }
    public int TypeOffset { get; }
    public int TypeLength { get; }
    public int DataOffset { get; }
    public int DataLength { get; }
    public int LinkOffset { get; }
    public int LinkLength { get; }
    public int LinkageDescriptorOffset { get; }
    public int LinkageDescriptorLength { get; }
    public int ExceptionOffset { get; }
    public int ExceptionLength { get; }

    /// <summary>Loads and parses a .dis file in the given word-size ABI.</summary>
    /// <exception cref="DisFormatException">Bad magic, truncation or malformed section.</exception>
    public static DisModule Load(string path, WordSize wordSize)
    {
        var bytes = File.ReadAllBytes(path);
        return Load(bytes, wordSize, path);
    }

    /// <summary>Parses a .dis image from a stream in the given word-size ABI.</summary>
    public static DisModule Load(Stream stream, WordSize wordSize, string source = "<stream>")
    {
        if (stream is null) throw new ArgumentNullException(nameof(stream));
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return Load(ms.ToArray(), wordSize, source);
    }

    /// <summary>
    /// Detects the ABI a .dis image was compiled for (docs/HOSTING.md H10).
    /// </summary>
    /// <exception cref="DisFormatException">
    /// Bad magic/truncation, or signals that contradict the word-size evidence.
    /// </exception>
    public static WordSize DetectWordSize(byte[] image)
    {
        if (image is null) throw new ArgumentNullException(nameof(image));

        DisModule probe;
        try
        {
            probe = Load(image, WordSize.Bits64, "<detect>");
        }
        catch (DisFormatException)
        {
            probe = Load(image, WordSize.Bits32, "<detect>");
        }

        bool typeProves32 = false;
        bool tooFarForFourBytes = false;
        foreach (var t in probe.Types)
        {
            int bits = t.PointerMap.Length * 8;
            for (int w = 0; w < bits; w++)
            {
                if ((t.PointerMap[w / 8] & (0x80 >> (w % 8))) == 0)
                    continue;
                if ((w + 1) * 8 > t.Size)
                    typeProves32 = true;
                if ((w + 1) * 4 > t.Size)
                    tooFarForFourBytes = true;
            }
        }

        bool dataProves32 = false;
        foreach (var rec in probe.DataRecords)
        {
            if ((rec.Kind == 3 || rec.Kind == 5) && (rec.TargetOffset & 7) == 4)
                dataProves32 = true;
        }

        if (typeProves32 && tooFarForFourBytes)
            throw new DisFormatException(
                "word-size signals contradict: a pointer bit is outside both a 4-byte and an 8-byte slot layout");
        return typeProves32 || dataProves32 ? WordSize.Bits32 : WordSize.Bits64;
    }

    /// <summary>Loads a .dis image, detecting its word size first.</summary>
    /// <exception cref="DisFormatException">Bad magic, truncation or malformed section.</exception>
    public static DisModule Load(byte[] image, string source = "<bytes>")
    {
        WordSize size = DetectWordSize(image);
        return Load(image, size, source);
    }

    // A data item's payload: count items of size bytes, which must be in the image; a count whose
    // payload passes int's range is a malformed image, not an overflow.
    private static int PayloadLength(DisReader r, int count, int size)
    {
        long length = (long)count * size;
        if (count < 0 || length > r.Remaining)
            throw r.Error($"truncated data: need {length} bytes, have {r.Remaining}");
        return (int)length;
    }

    /// <summary>Parses an in-memory .dis image in the given word-size ABI.</summary>
    /// <exception cref="DisFormatException">Bad magic, truncation or malformed section.</exception>
    public static DisModule Load(byte[] image, WordSize wordSize, string source = "<bytes>")
    {
        if (image is null) throw new ArgumentNullException(nameof(image));
        if (wordSize != WordSize.Bits32 && wordSize != WordSize.Bits64)
            throw new ArgumentOutOfRangeException(nameof(wordSize));

        var r = new DisReader(image, source);
        var instructions = new List<DisInstruction>();
        var types = new List<DisTypeDescriptor>();
        var dataRecords = new List<DisDataRecord>();
        var links = new List<DisExternalLink>();
        var linkageDescriptors = new List<DisLinkageDescriptor>();
        var handlers = new List<DisHandler>();

        // --- header: load.c parsemod() lines 159-196 ---------------------
        int magic = r.ReadOperand();
        bool signed = false;
        if (magic == 923426) // SMAGIC
        {
            signed = true;
            int siglen = r.ReadOperand();
            if (siglen < 0) throw r.Error("negative signature length");
            r.Skip(siglen); // signature verification is out of scope for v1
        }
        else if (magic != 819248) // XMAGIC
        {
            throw r.Error($"bad Dis magic {magic}");
        }

        int rt = r.ReadOperand();
        int ss = r.ReadOperand();
        int isize = r.ReadOperand();
        int dsize = r.ReadOperand();
        int hsize = r.ReadOperand();
        int lsize = r.ReadOperand();
        int entry = r.ReadOperand();
        int entryt = r.ReadOperand();

        if (isize < 0 || dsize < 0 || hsize < 0 || lsize < 0)
            throw r.Error("implausible Dis file: negative section count");
        if (isize > image.Length || hsize > image.Length || lsize > image.Length)
            throw r.Error("implausible Dis file: section count exceeds image");

        // --- code section: load.c lines 198-252 ---------------------------
        int codeStart = r.Position;
        int codeByteLength = 0;
        for (int i = 0; i < isize; i++)
        {
            int instStart = r.Position;
            byte op = r.ReadByte();
            byte add = r.ReadByte();
            int? middle = null, s1 = null, s2 = null, d1 = null, d2 = null;

            switch (add & 0xC0) // ARM
            {
                case 0x40: // AXIMM
                case 0x80: // AXINF
                case 0xC0: // AXINM
                    middle = r.ReadOperand();
                    break;
            }

            switch ((add >> 3) & 0x07) // USRC
            {
                case 0x00: // AMP
                case 0x01: // AFP
                case 0x02: // AIMM
                    s1 = r.ReadOperand();
                    break;
                case 0x04: // AIND|AMP
                case 0x05: // AIND|AFP
                    s1 = r.ReadOperand();
                    s2 = r.ReadOperand();
                    break;
            }

            switch (add & 0x07) // UDST
            {
                case 0x00: // AMP
                case 0x01: // AFP
                case 0x02: // AIMM
                    d1 = r.ReadOperand();
                    break;
                case 0x04: // AIND|AMP
                case 0x05: // AIND|AFP
                    d1 = r.ReadOperand();
                    d2 = r.ReadOperand();
                    break;
            }

            instructions.Add(new DisInstruction
            {
                Index = i,
                FileOffset = instStart,
                Op = op,
                Add = add,
                Middle = middle,
                Source1 = s1,
                Source2 = s2,
                Dest1 = d1,
                Dest2 = d2,
            });
        }
        codeByteLength = r.Position - codeStart;

        // --- heap type descriptors: load.c lines 254-279 ------------------
        int typeStart = r.Position;
        for (int i = 0; i < hsize; i++)
        {
            int at = r.Position;
            int id = r.ReadOperand();
            int tsz = r.ReadOperand();
            int tnp = r.ReadOperand();
            if (id < 0 || id > hsize)
                throw r.Error($"heap type id {id} out of range");
            if (tsz < 0 || tnp < 0 || tnp > 128 * 1024)
                throw r.Error("implausible type descriptor");
            var map = r.ReadBytes(tnp);
            types.Add(new DisTypeDescriptor
            {
                Id = id,
                Size = tsz,
                PointerMap = map,
                FileOffset = at,
            });
        }
        int typeLength = r.Position - typeStart;

        // --- data section: load.c lines 280-378 ---------------------------
        int dataStart = r.Position;
        while (true)
        {
            int recStart = r.Position;
            byte sm = r.ReadByte();
            if (sm == 0) break;
            int n = sm & 0x0F; // DLEN
            if (n == 0) n = r.ReadOperand();
            int target = r.ReadOperand();
            int payloadAt = r.Position;
            int payloadLen = 0;
            int? typeIndex = null, index = null;
            switch (sm >> 4) // DTYPE
            {
                case 1: // DEFB
                    payloadLen = n;
                    r.Skip(n);
                    break;
                case 2: // DEFW: file stores 32-bit words
                    payloadLen = PayloadLength(r, n, 4);
                    r.Skip(payloadLen);
                    break;
                case 3: // DEFS: UTF-8 string bytes
                    payloadLen = n;
                    r.Skip(n);
                    break;
                case 4: // DEFF: two 32-bit words per value
                case 8: // DEFL: two 32-bit words per value
                    payloadLen = PayloadLength(r, n, 8);
                    r.Skip(payloadLen);
                    break;
                case 5: // DEFA: type index + element count
                    typeIndex = r.ReadDisWord();
                    index = r.ReadDisWord();
                    break;
                case 6: // DIND: array element index
                    index = r.ReadDisWord();
                    break;
                case 7: // DAPOP
                    break;
                default:
                    throw r.Error($"bad data item kind {sm >> 4}");
            }
            dataRecords.Add(new DisDataRecord
            {
                Kind = sm >> 4,
                TargetOffset = target,
                Count = n,
                FileOffset = recStart,
                PayloadOffset = payloadAt,
                PayloadLength = payloadLen,
                TypeIndex = typeIndex,
                Index = index,
            });
        }
        int dataLength = r.Position - dataStart;

        // --- module name: load.c lines 379-390 ----------------------------
        string name = r.ReadCString();

        // --- external link table: load.c lines 392-408 --------------------
        int linkStart = r.Position;
        for (int i = 0; i < lsize; i++)
        {
            int at = r.Position;
            int pc = r.ReadOperand();
            int de = r.ReadOperand();
            int sig = r.ReadDisWord();
            string importName = r.ReadCString();
            links.Add(new DisExternalLink
            {
                Pc = pc,
                DescriptorIndex = de,
                Signature = sig,
                Name = importName,
                FileOffset = at,
            });
        }
        int linkLength = r.Position - linkStart;

        // --- HASLDT linkage descriptors: load.c lines 410-444 -------------
        int ldtStart = r.Position;
        int ldtImportCount = 0;
        if ((rt & HasLdt) != 0)
        {
            int nl = r.ReadOperand();
            if (nl < 0) throw r.Error("negative linkage descriptor count");
            for (int i = 0; i < nl; i++)
            {
                int n = r.ReadOperand();
                if (n < 0) throw r.Error("negative linkage import count");
                var imports = new List<DisImport>(n);
                for (int j = 0; j < n; j++)
                {
                    int sig = r.ReadDisWord();
                    string importName = r.ReadCString();
                    imports.Add(new DisImport { Signature = sig, Name = importName });
                    ldtImportCount++;
                }
                linkageDescriptors.Add(new DisLinkageDescriptor { Imports = imports });
            }
            r.Skip(1); // load.c istream++ after the table
        }
        if ((rt & HasLdt0) != 0)
            throw r.Error("obsolete Dis linkage descriptor format (HASLDT0)");
        int ldtLength = r.Position - ldtStart;

        // --- exception table: load.c lines 446-488 ------------------------
        int excStart = r.Position;
        int exceptionCount = 0;
        if ((rt & HasExcept) != 0)
        {
            int nh = r.ReadOperand();
            if (nh < 0) throw r.Error("negative handler count");
            exceptionCount = nh;
            for (int i = 0; i < nh; i++)
            {
                int eoff = r.ReadOperand();
                int pc1 = r.ReadOperand();
                int pc2 = r.ReadOperand();
                r.ReadOperand(); // exception type index
                int n = r.ReadOperand();
                int count = n & 0xffff;
                if (count < 0) throw r.Error("negative exception count");
                var cases = new List<DisExceptionCase>(count);
                for (int j = 0; j < count; j++)
                {
                    string caseName = r.ReadCString();
                    cases.Add(new DisExceptionCase { Name = caseName, Pc = r.ReadOperand() });
                }

                int defaultPc = r.ReadOperand();
                handlers.Add(new DisHandler
                {
                    Pc1 = pc1,
                    Pc2 = pc2,
                    DefaultPc = defaultPc,
                    Eoff = eoff,
                    Cases = cases,
                });
            }
            r.Skip(1);
        }
        int excLength = r.Position - excStart;

        // load.c only installs an entry point when both indices are valid;
        // otherwise it falls back to prog[0]. Keep that distinction explicit.
        int entryPc = 0;
        int entryType = -1;
        if (entry >= 0 && entry < isize && entryt >= 0 && entryt < hsize)
        {
            entryPc = entry;
            entryType = entryt;
        }

        // load.c checks the data descriptor against dsize when data is
        // present. Keep that integrity check; type 0 is the module-data type.
        if (dsize != 0)
        {
            var mpType = types.FirstOrDefault(t => t.Id == 0);
            if (mpType is null || mpType.Size != dsize)
                throw r.Error("bad descriptor for module data");
        }

        var module = new DisModule(
            source, wordSize, magic, signed, rt, ss, dsize, entryPc, entryType,
            codeStart, codeByteLength,
            typeStart, typeLength,
            dataStart, dataLength,
            linkStart, linkLength,
            ldtStart, ldtLength,
            excStart, excLength,
            name, instructions, types, dataRecords, links, linkageDescriptors,
            ldtImportCount, exceptionCount, handlers);
        module.Image = image;
        return module;
    }
}
