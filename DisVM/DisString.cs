using System.Text;
using Plan9.Utf;

namespace DisVM;

/// <summary>
/// A Dis string: a row of runes. Limbo indexes, slices, measures and compares
/// by the rune, and a string is UTF-8 only where it comes from or goes to bytes
/// (string.c). One of nothing but ASCII is kept a byte each, as there. The UTF-8
/// is Plan 9's own, from Plan9.Utf.
/// </summary>
public sealed class DisString : DisHeapObject
{
    private readonly byte[]? _ascii;
    private readonly uint[]? _runes;

    /// <summary>A string from UTF-8, as c2string reads it.</summary>
    internal DisString(ReadOnlySpan<byte> utf8)
    {
        if (utf8.IndexOfAnyInRange((byte)Utf.RuneSelf, byte.MaxValue) < 0)
        {
            _ascii = utf8.ToArray();
            return;
        }
        // It ends before a sequence that the bytes end within.
        int end = 0;
        while (end < utf8.Length && Utf.FullRune(utf8[end..]))
            end += Utf.CharToRune(out _, utf8[end..]);
        utf8 = utf8[..end];
        _runes = new uint[Utf.CountRunes(utf8)];
        Utf.ToRunes(utf8, _runes);
    }

    private DisString(uint[] runes) => _runes = runes;

    /// <summary>The length in runes.</summary>
    public int Length => _ascii?.Length ?? _runes!.Length;

    /// <summary>The rune at an index.</summary>
    public int this[int index] => _ascii is not null ? _ascii[index] : (int)_runes![index];

    /// <summary>The bytes of storage it takes.</summary>
    internal int Size => _ascii?.Length ?? _runes!.Length * sizeof(int);

    /// <summary>The string as UTF-8.</summary>
    public byte[] Bytes
    {
        get
        {
            if (_ascii is not null) return _ascii;
            var utf8 = new byte[Utf.RuneNLen(_runes)];
            Utf.ToUtf(_runes, utf8);
            return utf8;
        }
    }

    public override string ToString() => Plan9Utf8Encoding.Instance.GetString(Bytes);

    /// <summary>A string from .NET text.</summary>
    internal static DisString From(string text) => new(Plan9Utf8Encoding.Instance.GetBytes(text).AsSpan());

    /// <summary>The runes from start up to end (slicer).</summary>
    internal DisString Slice(int start, int end) => _ascii is not null
        ? new DisString(_ascii.AsSpan(start, end - start))
        : new DisString(_runes.AsSpan(start, end - start).ToArray());

    /// <summary>This string and then another (addstring).</summary>
    internal DisString Append(DisString other)
    {
        if (_ascii is not null && other._ascii is not null)
            return new DisString([.. _ascii, .. other._ascii]);
        var runes = new uint[Length + other.Length];
        CopyTo(runes);
        other.CopyTo(runes.AsSpan(Length));
        return new DisString(runes);
    }

    /// <summary>This string with a rune put at an index, or just past the end (insc).</summary>
    internal DisString With(int index, int rune)
    {
        int length = Math.Max(Length, index + 1);
        if (_ascii is not null && (uint)rune < Utf.RuneSelf)
        {
            var bytes = new byte[length];
            _ascii.CopyTo(bytes, 0);
            bytes[index] = (byte)rune;
            return new DisString(bytes.AsSpan());
        }
        var runes = new uint[length];
        CopyTo(runes);
        runes[index] = (uint)rune;
        return new DisString(runes);
    }

    /// <summary>The order of two strings, rune by rune (stringcmp).</summary>
    internal static int Compare(DisString a, DisString b)
    {
        if (a._ascii is not null && b._ascii is not null)
            return a._ascii.AsSpan().SequenceCompareTo(b._ascii);
        int n = Math.Min(a.Length, b.Length);
        for (int i = 0; i < n; i++)
            if (a[i] != b[i]) return a[i].CompareTo(b[i]);
        return a.Length.CompareTo(b.Length);
    }

    private void CopyTo(Span<uint> runes)
    {
        if (_runes is not null) _runes.CopyTo(runes);
        else for (int i = 0; i < _ascii!.Length; i++) runes[i] = _ascii[i];
    }
}
