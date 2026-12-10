using System.Buffers.Binary;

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

    // Values a sweep proved unreachable. Reissuing one is invisible to Dis code
    // because no live word names it (docs/ADDRESSES.md A3).
    private readonly Stack<int> _free = new();
    private int _start = Start;
    private int _limit = Limit;
    private int _next = Start;

    public int Count => _entries.Count;

    /// <summary>Values proved unreachable and waiting to be reissued.</summary>
    public int FreeCount => _free.Count;

    /// <summary>Every token value currently in the table (test hook).</summary>
    public IEnumerable<int> Tokens => _entries.Keys;

    /// <summary>First token value this table issues.</summary>
    public int FirstToken => _start;

    /// <summary>One past the last token value this table may issue.</summary>
    public int TokenLimit => _limit;

    /// <summary>How many address entries can be live at once.</summary>
    public int SlotCount => _limit - _start;

    /// <summary>Next never-used value, relative to the first (test hook).</summary>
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
        int token;
        if (_free.Count > 0)
            token = _free.Pop();
        else if (_next < _limit)
            token = _next++;
        else
            throw new DisRuntimeException(
                "address table exhausted: every value in the token range is live");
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

    /// <summary>
    /// Drops every entry whose value is not in <paramref name="liveValues"/> and
    /// makes those values available again. Returns how many were dropped.
    /// </summary>
    public int Sweep(IReadOnlySet<int> liveValues)
    {
        ArgumentNullException.ThrowIfNull(liveValues);
        List<int>? dead = null;
        foreach (int token in _entries.Keys)
        {
            if (liveValues.Contains(token)) continue;
            (dead ??= new List<int>()).Add(token);
        }
        if (dead is null) return 0;
        foreach (int token in dead)
        {
            _entries.Remove(token);
            _free.Push(token);
        }
        return dead.Count;
    }

    /// <summary>
    /// Adds every word of a Dis buffer that falls in the token range. The scan is
    /// deliberately conservative (a big's low word or a plain int that equals a
    /// token is retained): it can only over-retain, never miss a token a live
    /// instruction can read. <paramref name="wordBytes"/> is the VM's word size.
    /// </summary>
    public static void GatherWords(byte[] data, int offset, int length, int wordBytes,
        HashSet<int> live)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(live);
        if (wordBytes != 4 && wordBytes != 8)
            throw new ArgumentOutOfRangeException(nameof(wordBytes));
        int end = offset + length;
        if (offset < 0 || end < offset) return;
        if (end > data.Length) end = data.Length;
        for (int at = offset; at + wordBytes <= end; at += wordBytes)
        {
            // Every Dis word is written little-endian; a token occupies its low
            // 32 bits, so reading the low half is the same for either stride
            // (and keeps a big whose low word matches, conservatively).
            int value = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at, 4));
            if (value >= Start && value < Limit)
                live.Add(value);
        }
    }

    /// <summary>Narrows the token range; only valid before the first Add (test hook).</summary>
    public void SetRange(int start, int limit)
    {
        if (_entries.Count != 0)
            throw new InvalidOperationException("the token range cannot change while entries exist");
        if (start < Start || limit > Limit || limit <= start)
            throw new ArgumentOutOfRangeException(nameof(limit));
        _start = start;
        _limit = limit;
        _next = start;
        _free.Clear();
    }

    /// <summary>Drops every entry and starts issuing tokens at the first value.</summary>
    public void Reset()
    {
        _entries.Clear();
        _free.Clear();
        _next = _start;
    }
}
