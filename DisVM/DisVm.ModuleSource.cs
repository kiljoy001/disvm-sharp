namespace DisVM;

// docs/HOSTING.md H7: load through the host's module source. LoadModuleRef calls LoadFromSource
// when a source is set and the name is neither a registered native nor a registered module.
public sealed partial class DisVm
{
    // H7.1, H7.4: ask the host's source for the path, parking the Prog until its task completes;
    // a $ name the VM does not have is never asked, as readmod refuses it.
    private void LoadFromSource(Func<string, Task<byte[]>> source, string path, DisLinkageDescriptor ldt, Addr destination)
    {
        if (path.StartsWith('$'))
        {
            LoadFailed(destination, "module not built-in");
            return;
        }

        Task<byte[]> read;
        try
        {
            read = source(path);
        }
        catch (Exception e)
        {
            LoadFailed(destination, e.Message);
            return;
        }

        if (read.IsCompleted)
            FinishSourceLoad(read, path, ldt, destination);
        else
            BlockCurrentOn(read, () => FinishSourceLoad(read, path, ldt, destination));
    }

    // H7.2, H7.3: parse what the source gave and link it as linkm does, or give nil with the
    // reason. Nothing is kept by path (H7.5).
    private void FinishSourceLoad(Task<byte[]> read, string path, DisLinkageDescriptor ldt, Addr destination)
    {
        if (!read.IsCompletedSuccessfully)
        {
            LoadFailed(destination, read.Exception?.GetBaseException().Message ?? "load cancelled");
            return;
        }

        // Module data is initialised here, as parsemod does, so a bad initialiser is a parse error.
        DisModule target;
        byte[] mp;
        try
        {
            target = DisModule.Load(read.Result, WordSize, path);
            mp = CreateModuleData(target);
        }
        catch (Exception e)
        {
            LoadFailed(destination, e.Message);
            return;
        }

        var links = new List<ModuleLink>();
        foreach (var import in ldt.Imports)
        {
            var ext = target.ExternalLinks.FirstOrDefault(l => l.Name == import.Name);
            if (ext is null)
            {
                LoadFailed(destination, $"link failed fn {target.Name}->{import.Name}() not implemented");
                return;
            }
            if (ext.Signature != import.Signature)
            {
                LoadFailed(destination, $"link typecheck {target.Name}->{import.Name}() {ext.Signature:x}/{import.Signature:x}");
                return;
            }
            var frameType = target.GetType(ext.DescriptorIndex);
            if (frameType is null)
            {
                LoadFailed(destination, $"link {import.Name} has no frame type");
                return;
            }
            links.Add(new ModuleLink(import.Name, frameType, target, ext.Pc, null));
        }

        // Not added to _instances, which nothing reads: a program loading in a loop would grow it
        // for ever, since nothing from the source is kept (H7.5).
        var instance = new ModuleInstance(target, mp, links);
        WrP(destination, Heap.NewModuleRef(path, instance).Handle);
    }

    private void LoadFailed(Addr destination, string error)
    {
        LastError = error;
        WrP(destination, -1);
    }
}
