using NinePSharp.Client;
using NinePSharp.Constants;

namespace DisVM;

/// <summary>A 9P2000 client mounted at a Dis namespace prefix (e.g. /dom).</summary>
public sealed class P9Mount
{
    internal P9Mount(string prefix, NinePClient client, uint rootFid)
    {
        Prefix = prefix;
        Client = client;
        RootFid = rootFid;
    }

    public string Prefix { get; }
    public NinePClient Client { get; }
    public uint RootFid { get; }

    public static P9Mount From(string prefix, NinePClient client, uint rootFid)
    {
        var p = prefix.TrimEnd('/');
        if (p.Length == 0) p = "/";
        return new P9Mount(p, client, rootFid);
    }

    public static P9Mount Connect(string prefix, NinePClient client)
        => ConnectAsync(prefix, client).GetAwaiter().GetResult();

    public static async Task<P9Mount> ConnectAsync(string prefix, NinePClient client)
    {
        var p = prefix.TrimEnd('/');
        if (p.Length == 0) p = "/";
        await client.VersionAsync(version: "9P2000");
        uint fid = client.GetNextFid();
        await client.AttachAsync(fid, NinePConstants.NoFid, "root", "/");
        return new P9Mount(p, client, fid);
    }

    public bool Under(string path) => path == Prefix || path.StartsWith(Prefix + "/", StringComparison.Ordinal);

    private string[] Components(string path)
    {
        string rest = path.Length == Prefix.Length ? "" : path[(Prefix.Length + 1)..];
        return rest.Split('/', StringSplitOptions.RemoveEmptyEntries);
    }

    public P9File Open(string path, int mode)
        => OpenAsync(path, mode).GetAwaiter().GetResult();

    public async Task<P9File> OpenAsync(string path, int mode)
    {
        uint fid = Client.GetNextFid();
        var comps = Components(path);
        var walk = await Client.WalkAsync(RootFid, fid, comps);
        if (walk.Wqid.Length != comps.Length)
        {
            await Client.ClunkAsync(fid);
            throw new DisRuntimeException($"9P: path not found: {path}");
        }
        byte flags = (mode & 3) switch
        {
            1 => NinePConstants.OWRITE,
            2 => NinePConstants.ORDWR,
            _ => NinePConstants.OREAD,
        };
        await Client.OpenAsync(fid, flags);
        return new P9File(Client, fid);
    }

    public P9File Create(string path, int mode, int perm)
        => CreateAsync(path, mode, perm).GetAwaiter().GetResult();

    public async Task<P9File> CreateAsync(string path, int mode, int perm)
    {
        var comps = Components(path);
        if (comps.Length == 0) throw new DisRuntimeException("9P: cannot create at mount root");
        string name = comps[^1];
        uint dirFid = Client.GetNextFid();
        var walk = await Client.WalkAsync(RootFid, dirFid, comps[..^1]);
        if (walk.Wqid.Length != comps.Length - 1)
        {
            await Client.ClunkAsync(dirFid);
            throw new DisRuntimeException($"9P: parent not found: {path}");
        }
        byte flags = (mode & 3) switch
        {
            1 => NinePConstants.OWRITE,
            2 => NinePConstants.ORDWR,
            _ => NinePConstants.OREAD,
        };
        // Create returns a fid on the new file when the server supports it.
        await Client.CreateAsync(dirFid, name, (uint)perm, flags);
        return new P9File(Client, dirFid);
    }
}

/// <summary>Per-open 9P fid and offset.</summary>
public sealed class P9File
{
    internal P9File(NinePClient client, uint fid)
    {
        Client = client;
        Fid = fid;
    }

    public NinePClient Client { get; }
    public uint Fid { get; }
    public ulong Offset { get; set; }

    public async Task<byte[]> ReadAsync(int count)
    {
        var r = await Client.ReadAsync(Fid, Offset, (uint)count);
        Offset += (ulong)r.Count;
        return r.Data.ToArray();
    }

    public async Task<int> WriteAsync(byte[] data)
    {
        var r = await Client.WriteAsync(Fid, Offset, data);
        Offset += (uint)r.Count;
        return (int)r.Count;
    }

    public void Close() => CloseAsync().GetAwaiter().GetResult();
    public Task CloseAsync() => Client.ClunkAsync(Fid);
}
