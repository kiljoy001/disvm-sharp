namespace DisVM;

/// <summary>
/// Maps the word values <c>LEA</c>/<c>INDX</c> write into pointer slots
/// ("address tokens") to the buffer and offset they name. The C interpreter
/// stores a raw pointer there; this VM stores a non-negative integer below the
/// frame-handle range, so <c>AIND</c> can tell an address, a heap handle and a
/// frame handle apart. See docs/ADDRESSES.md.
/// </summary>
internal sealed class AddressTable
{
    /// <summary>First token value; heap handles are allocated below this.</summary>
    public const int Start = 0x10000000;

    /// <summary>First frame handle; a token never reaches it.</summary>
    public const int Limit = 0x20000000;

    private readonly Dictionary<int, (byte[] Buffer, int Offset)> _entries = new();
    private int _start = Start;
    private int _limit = Limit;
    private int _next = Start;

    public int Count => _entries.Count;

    /// <summary>Every token value currently in the table (test hook).</summary>
    public IEnumerable<int> Tokens => _entries.Keys;

    /// <summary>First token value this table issues.</summary>
    public int FirstToken => _start;

    /// <summary>One past the last token value this table may issue.</summary>
    public int TokenLimit => _limit;

    /// <summary>How many distinct address entries can be live at once.</summary>
    public int SlotCount => _limit - _start;

    /// <summary>Next slot a never-used entry would take (test hook).</summary>
    public int NextSlot => _next - _start;

    /// <summary>
    /// Records <paramref name="offset"/> in <paramref name="buffer"/> and
    /// returns the token that names it. A null buffer is a compiler/runtime
    /// fault, not a token.
    /// </summary>
    public int Add(byte[]? buffer, int offset)
    {
        if (buffer is null)
            throw new DisRuntimeException("LEA of an invalid address");
        int token = _next++;
        _entries[token] = (buffer, offset);
        return token;
    }

    /// <summary>Resolves a token to the buffer and offset it was created for.</summary>
    public bool TryResolve(int token, out byte[] buffer, out int offset)
    {
        if (_entries.TryGetValue(token, out var p))
        {
            buffer = p.Buffer;
            offset = p.Offset;
            return true;
        }
        buffer = null!;
        offset = 0;
        return false;
    }

    /// <summary>Narrows the token range; only valid before the first Add (test hook).</summary>
    public void SetRange(int start, int limit)
    {
        if (_entries.Count != 0)
            throw new InvalidOperationException("the token range cannot change while entries exist");
        if (start < 0 || limit > Limit || limit <= start)
            throw new ArgumentOutOfRangeException(nameof(limit));
        _start = start;
        _limit = limit;
        _next = start;
    }

    /// <summary>Drops every entry and starts issuing tokens at the first value.</summary>
    public void Reset()
    {
        _entries.Clear();
        _next = _start;
    }
}
