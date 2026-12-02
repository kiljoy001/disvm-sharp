namespace DisVM;

/// <summary>
/// A loaded instance of a module (Modlink): its MP plus the resolved links
/// for the import group used by ILOAD (link.c linkmod/Modlink).
/// </summary>
public sealed class ModuleInstance
{
    internal ModuleInstance(DisModule module, byte[] mp, IReadOnlyList<ModuleLink> links)
    {
        Module = module;
        Mp = mp;
        Links = links;
    }

    public DisModule Module { get; }
    public byte[] Mp { get; }
    public IReadOnlyList<ModuleLink> Links { get; }
}

public sealed class ModuleLink
{
    internal ModuleLink(string name, DisTypeDescriptor frameType, DisModule? module,
        int pc, DisNativeFunction? native)
    {
        Name = name;
        FrameType = frameType;
        Module = module;
        Pc = pc;
        Native = native;
    }

    public string Name { get; }
    public DisTypeDescriptor FrameType { get; }
    public DisModule? Module { get; }
    public int Pc { get; }
    public DisNativeFunction? Native { get; }
}

/// <summary>Host implementation of a Limbo module function.</summary>
public delegate void DisNativeFunction(DisVm vm, DisFrame frame);

/// <summary>A native module (e.g. the v1 Sys subset) bindable by ILOAD.</summary>
public sealed class DisNativeModule
{
    private readonly Dictionary<string, DisNativeFunction> _functions = new(StringComparer.Ordinal);

    public DisNativeModule(string name) => Name = name;

    public string Name { get; }
    public IReadOnlyDictionary<string, DisNativeFunction> Functions => _functions;

    /// <summary>Registers one exported function under its Limbo name.</summary>
    public DisNativeModule Export(string name, DisNativeFunction fn)
    {
        _functions[name] = fn;
        return this;
    }

    public bool TryGet(string name, out DisNativeFunction fn) => _functions.TryGetValue(name, out fn!);
}
