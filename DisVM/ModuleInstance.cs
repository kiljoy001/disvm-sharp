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
    private readonly Dictionary<string, (int Signature, DisNativeFunction Function)> _functions
        = new(StringComparer.Ordinal);

    public DisNativeModule(string name) => Name = name;

    public string Name { get; }
    public int FunctionCount => _functions.Count;

    /// <summary>Registers one exported function under its Limbo name.</summary>
    public DisNativeModule Export(string name, DisNativeFunction fn)
        => Export(name, 0, fn);

    /// <summary>
    /// Registers an export with its 32-bit Limbo signature. A non-zero
    /// signature is compared with the caller's import (link.c linkm does the
    /// same name+sig check); 0 means the test-only unchecked form.
    /// </summary>
    public DisNativeModule Export(string name, int signature, DisNativeFunction fn)
    {
        _functions[name] = (signature, fn);
        return this;
    }

    public bool TryGet(string name, out DisNativeFunction fn, out int signature)
    {
        if (_functions.TryGetValue(name, out var entry))
        {
            fn = entry.Function;
            signature = entry.Signature;
            return true;
        }
        fn = null!;
        signature = 0;
        return false;
    }
}
