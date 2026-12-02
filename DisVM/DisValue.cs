namespace DisVM;

public enum DisValueKind
{
    Nil,
    Byte,   // b — 8-bit unsigned
    Int,    // w — 32-bit signed, sign-extended into a word slot
    Big,    // l — 64-bit signed
    Real,   // f — IEEE 754 double
    String, // c
    Array,  // a
    List,   // list of any of the above
    Adt,    // ref adt / module data instance
    Module, // ref Modlink
}

/// <summary>
/// A Dis value as seen by the interpreter. Scalar widths follow
/// include/interp.h:1-11 and xec.c:30-35: byte=8, int=32, big=64, real=64.
/// Compound values carry their heap object.
/// </summary>
public readonly struct DisValue
{
    private readonly long _bits;
    private readonly double _real;
    private readonly DisHeapObject? _ref;

    private DisValue(DisValueKind kind, long bits, double real, DisHeapObject? reference)
    {
        Kind = kind;
        _bits = bits;
        _real = real;
        _ref = reference;
    }

    public DisValueKind Kind { get; }
    public DisHeapObject? Reference => _ref;

    public static readonly DisValue Nil = default;

    public static DisValue FromByte(byte b) => new(DisValueKind.Byte, b, 0, null);
    public static DisValue FromInt(int i) => new(DisValueKind.Int, i, 0, null);
    public static DisValue FromBig(long l) => new(DisValueKind.Big, l, 0, null);
    public static DisValue FromReal(double f) => new(DisValueKind.Real, 0, f, null);

    public static DisValue FromString(DisString s) => new(DisValueKind.String, 0, 0, s);
    public static DisValue FromArray(DisArray a) => new(DisValueKind.Array, 0, 0, a);
    public static DisValue FromList(DisList l) => new(DisValueKind.List, 0, 0, l);
    public static DisValue FromAdt(DisAdt a) => new(DisValueKind.Adt, 0, 0, a);
    public static DisValue FromModule(DisModuleRef m) => new(DisValueKind.Module, 0, 0, m);

    public static DisValue FromReference(DisHeapObject obj) => obj switch
    {
        DisString s => FromString(s),
        DisArray a => FromArray(a),
        DisList l => FromList(l),
        DisAdt a => FromAdt(a),
        DisModuleRef m => FromModule(m),
        _ => new(DisValueKind.Adt, 0, 0, obj),
    };

    public byte AsByte => Kind == DisValueKind.Byte
        ? (byte)_bits
        : throw new InvalidOperationException($"value is {Kind}, not byte");

    public int AsInt => Kind == DisValueKind.Int
        ? (int)_bits
        : throw new InvalidOperationException($"value is {Kind}, not int");

    public long AsBig => Kind == DisValueKind.Big
        ? _bits
        : throw new InvalidOperationException($"value is {Kind}, not big");

    public double AsReal => Kind == DisValueKind.Real
        ? _real
        : throw new InvalidOperationException($"value is {Kind}, not real");

    public DisString AsString => _ref as DisString
        ?? throw new InvalidOperationException($"value is {Kind}, not string");

    public DisArray AsArray => _ref as DisArray
        ?? throw new InvalidOperationException($"value is {Kind}, not array");

    public DisList AsList => _ref as DisList
        ?? throw new InvalidOperationException($"value is {Kind}, not list");

    public DisAdt AsAdt => _ref as DisAdt
        ?? throw new InvalidOperationException($"value is {Kind}, not adt");

    public DisModuleRef AsModule => _ref as DisModuleRef
        ?? throw new InvalidOperationException($"value is {Kind}, not module");
}
