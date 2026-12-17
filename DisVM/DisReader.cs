namespace DisVM;

/// <summary>
/// Bounds-checked big-endian cursor over a .dis image.
/// Operand encoding is lifted from libinterp/load.c operand() (lines 13-44):
/// top two bits select 1/1/2/4-byte encoding and the 0x20 bit sign-extends
/// the short forms. All values are signed 32-bit Dis words.
/// </summary>
internal sealed class DisReader
{
    private readonly byte[] _data;

    public DisReader(byte[] data, string source)
    {
        _data = data ?? throw new ArgumentNullException(nameof(data));
        Source = source;
    }

    public string Source { get; }
    public int Position { get; private set; }
    public int Length => _data.Length;
    public int Remaining => _data.Length - Position;

    public bool AtEnd => Position >= _data.Length;

    public byte ReadByte()
    {
        if (Position >= _data.Length)
            throw Error("unexpected end of file");
        return _data[Position++];
    }

    public byte PeekByte()
    {
        if (Position >= _data.Length)
            throw Error("unexpected end of file");
        return _data[Position];
    }

    public byte[] ReadBytes(int count)
    {
        if (count < 0)
            throw Error($"negative byte count {count}");
        if (count > Remaining)
            throw Error($"truncated section: need {count} bytes, have {Remaining}");
        var result = new byte[count];
        Buffer.BlockCopy(_data, Position, result, 0, count);
        Position += count;
        return result;
    }

    public void Skip(int count)
    {
        if (count < 0 || count > Remaining)
            throw Error($"truncated data: need {count} bytes, have {Remaining}");
        Position += count;
    }

    /// <summary>load.c operand(): variable-length signed Dis operand.</summary>
    public int ReadOperand()
    {
        int c = ReadByte();
        switch (c & 0xC0)
        {
            case 0x00:
                return c;
            case 0x40:
                return c - 0x80; // c | ~0x7F in the C original
            case 0x80:
            {
                int b = ReadByte();
                int hi = (c & 0x20) != 0 ? (c | ~0x3F) : (c & 0x3F);
                return (hi << 8) | b;
            }
            case 0xC0:
            {
                int b1 = ReadByte();
                int b2 = ReadByte();
                int b3 = ReadByte();
                int hi = (c & 0x20) != 0 ? (c | ~0x3F) : (c & 0x3F);
                return (hi << 24) | (b1 << 16) | (b2 << 8) | b3;
            }
            default:
                // Stryker disable once Statement, String : c & 0xC0 only yields the four handled cases
                throw Error("unreachable operand encoding");
        }
    }

    /// <summary>
    /// load.c disw(): a fixed 4-byte, big-endian Dis word. The same routine is
    /// used for link signatures, array type/length fields and data payload
    /// words, on both 32- and 64-bit hosts.
    /// </summary>
    public int ReadDisWord()
    {
        var b = ReadBytes(4);
        return (b[0] << 24) | (b[1] << 16) | (b[2] << 8) | b[3];
    }

    /// <summary>NUL-terminated module/import name; requires a terminator.</summary>
    public string ReadCString()
    {
        int start = Position;
        while (true)
        {
            if (Position >= _data.Length)
                throw Error("unterminated string");
            if (_data[Position] == 0)
            {
                var s = System.Text.Encoding.UTF8.GetString(_data, start, Position - start);
                Position++;
                return s;
            }
            Position++;
        }
    }

    public DisFormatException Error(string message)
        => new($"{Source}: {message} (offset {Position})");
}
