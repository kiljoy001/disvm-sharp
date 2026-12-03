using System.Buffers.Binary;
using System.Text;
using NinePSharp;
using NinePSharp.Constants;
using NinePSharp.Interfaces;
using NinePSharp.Messages;

namespace DisVM.Tests;

/// <summary>Tiny 9P2000 tree: /data/text and /data/event (delayed read).</summary>
public sealed class TestNinePServer
{
    private readonly Stream _stream;
    private readonly Dictionary<uint, Fid> _fids = new();
    private readonly DomNode _root;
    private uint _msize = 8192;

    public TestNinePServer(Stream stream)
    {
        _stream = stream;
        _root = DomNode.Directory("dom",
            DomNode.Directory("data",
                DomNode.Text("text", this),
                DomNode.EventNode("event", this)));
    }

    public string Text { get; private set; } = "0";
    public List<string> Writes { get; } = new();
    public TaskCompletionSource<bool> EventReadPending { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource<bool>? _click;

    public void Click()
    {
        var c = _click;
        _click = null;
        c?.TrySetResult(true);
    }

    public async Task RunAsync(CancellationToken ct = default)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var frame = await ReadFrameAsync(ct);
                if (frame is null) return;
                await DispatchAsync(frame, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    private async Task DispatchAsync(byte[] frame, CancellationToken ct)
    {
        var type = (MessageTypes)frame[4];
        var tag = BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(5, 2));
        switch (type)
        {
            case MessageTypes.Tversion:
                _msize = Math.Min(new Tversion(frame).MSize, 65536);
                await WriteAsync(new Rversion(tag, _msize, "9P2000"), ct);
                return;
            case MessageTypes.Tattach:
                _fids[new Tattach(frame).Fid] = new Fid(_root);
                await WriteAsync(new Rattach(tag, Qid(_root)), ct);
                return;
            case MessageTypes.Twalk:
                await WalkAsync(new Twalk(frame), tag, ct);
                return;
            case MessageTypes.Topen:
            {
                var req = new Topen(frame);
                if (!_fids.TryGetValue(req.Fid, out var fid)) { await ErrorAsync(tag, "unknown fid", ct); return; }
                fid.Open = true;
                await WriteAsync(new Ropen(tag, Qid(fid.Node), _msize - NinePConstants.HeaderSize - 4), ct);
                return;
            }
            case MessageTypes.Tread:
            {
                var req = new Tread(frame);
                if (!_fids.TryGetValue(req.Fid, out var fid) || !fid.Open) { await ErrorAsync(tag, "fid not open", ct); return; }
                byte[] data;
                if (fid.Node.IsEvent)
                {
                    var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    _click = gate;
                    EventReadPending.TrySetResult(true);
                    await gate.Task.WaitAsync(ct);
                    data = Encoding.UTF8.GetBytes("click\n");
                }
                else if (fid.Node.IsText)
                    data = Encoding.UTF8.GetBytes(Text);
                else
                    data = DirectoryBytes(fid.Node);
                int offset = req.Offset > (ulong)data.Length ? data.Length : (int)req.Offset;
                int count = Math.Min((int)req.Count, data.Length - offset);
                await WriteAsync(new Rread(tag, data.AsMemory(offset, count)), ct);
                return;
            }
            case MessageTypes.Twrite:
            {
                var req = new Twrite(frame);
                if (!_fids.TryGetValue(req.Fid, out var fid) || !fid.Node.IsText) { await ErrorAsync(tag, "not text", ct); return; }
                string value = Encoding.UTF8.GetString(req.Data.ToArray());
                Text = value;
                Writes.Add(value);
                await WriteAsync(new Rwrite(tag, (uint)req.Data.Length), ct);
                return;
            }
            case MessageTypes.Tclunk:
                _fids.Remove(new Tclunk(frame).Fid);
                await WriteAsync(new Rclunk(tag), ct);
                return;
            default:
                await ErrorAsync(tag, "unsupported", ct);
                return;
        }
    }

    private async Task WalkAsync(Twalk req, ushort tag, CancellationToken ct)
    {
        if (!_fids.TryGetValue(req.Fid, out var source)) { await ErrorAsync(tag, "unknown fid", ct); return; }
        var current = source.Node;
        var qids = new List<Qid>();
        foreach (var name in req.Wname)
        {
            var child = current.Children.FirstOrDefault(n => n.Name == name);
            if (child is null) break;
            current = child;
            qids.Add(Qid(child));
        }
        if (qids.Count == req.Wname.Length)
        {
            if (req.NewFid == req.Fid) source.Node = current;
            else _fids[req.NewFid] = new Fid(current);
        }
        await WriteAsync(new Rwalk(tag, qids.ToArray()), ct);
    }

    private async Task<byte[]?> ReadFrameAsync(CancellationToken ct)
    {
        var header = new byte[NinePConstants.HeaderSize];
        try { await _stream.ReadExactlyAsync(header, ct); }
        catch (EndOfStreamException) { return null; }
        uint size = BinaryPrimitives.ReadUInt32LittleEndian(header);
        var frame = new byte[size];
        header.CopyTo(frame, 0);
        if (size > NinePConstants.HeaderSize)
            await _stream.ReadExactlyAsync(frame.AsMemory(NinePConstants.HeaderSize), ct);
        return frame;
    }

    private async Task WriteAsync(ISerializable message, CancellationToken ct)
    {
        var bytes = new byte[message.Size];
        message.WriteTo(bytes);
        await _stream.WriteAsync(bytes, ct);
        await _stream.FlushAsync(ct);
    }

    private Task ErrorAsync(ushort tag, string text, CancellationToken ct)
        => WriteAsync(new Rerror(tag, text), ct);

    private static Qid Qid(DomNode n)
        => new(n.IsDirectory ? QidType.QTDIR : QidType.QTFILE, 0, n.Qid);

    private static Stat StatFor(DomNode n) => new(0, 0, 0, Qid(n), n.IsDirectory ? 0x800001EDu : 0x124u,
        0, 0, 0, n.Name, "none", "none", "none", NinePDialect.NineP2000);

    private static byte[] DirectoryBytes(DomNode dir)
    {
        using var ms = new MemoryStream();
        foreach (var child in dir.Children)
        {
            var stat = StatFor(child);
            var bytes = new byte[stat.Size];
            int offset = 0;
            stat.WriteTo(bytes, ref offset);
            ms.Write(bytes);
        }
        return ms.ToArray();
    }

    private sealed class Fid(DomNode node) { public DomNode Node { get; set; } = node; public bool Open { get; set; } }

    private sealed class DomNode
    {
        private static uint _next = 2;
        private DomNode(string name, bool dir) { Name = name; IsDirectory = dir; Qid = _next++; }
        public string Name { get; }
        public bool IsDirectory { get; }
        public bool IsEvent { get; private init; }
        public bool IsText { get; private init; }
        public uint Qid { get; }
        public List<DomNode> Children { get; } = new();
        public static DomNode Directory(string name, params DomNode[] children)
        { var n = new DomNode(name, true); n.Children.AddRange(children); return n; }
        public static DomNode Text(string name, TestNinePServer s) => new(name, false) { IsText = true };
        public static DomNode EventNode(string name, TestNinePServer s) => new(name, false) { IsEvent = true };
    }
}
