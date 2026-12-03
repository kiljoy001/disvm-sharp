using DisVM.Draw;

namespace DisVM.Gui;

/// <summary>Host-side widget factory. Avalonia implements this; tests use FakeTkHost.</summary>
public interface ITkHost
{
    object Create(string kind, string path);
    void SetText(object widget, string text);
    void Pack(object widget, string options);
    void Present(DisImage image);
}

public sealed class FakeTkWidget
{
    public required string Kind { get; init; }
    public required string Path { get; init; }
    public string Text { get; set; } = "";
    public string Options { get; set; } = "";
    public string Command { get; set; } = "";
    public DisImage? Canvas { get; set; }
}

public sealed class FakeTkHost : ITkHost
{
    public Dictionary<string, FakeTkWidget> Widgets { get; } = new();
    public int PresentCount { get; private set; }
    public DisImage? LastPresented { get; private set; }

    public object Create(string kind, string path)
    {
        var w = new FakeTkWidget { Kind = kind, Path = path };
        Widgets[path] = w;
        return w;
    }

    public void SetText(object widget, string text) => ((FakeTkWidget)widget).Text = text;
    public void Pack(object widget, string options) => ((FakeTkWidget)widget).Options = options;
    public void Present(DisImage image) { LastPresented = image; PresentCount++; }
}

/// <summary>
/// Native Tk subset. Commands are parsed as Limbo Tk strings; widgets are
/// mapped to an ITkHost (Avalonia controls in the real host). Canvas widgets
/// own a Draw DisImage; canvas *items* are a named v1 gap.
/// </summary>
public sealed class TkNative
{
    private sealed class ToplevelState
    {
        public required DisDisplay Display { get; init; }
        public Dictionary<string, FakeTkWidget> Widgets { get; } = new();
    }

    private readonly DisVm _vm;
    private readonly ITkHost _host;
    private readonly Dictionary<int, ToplevelState> _tops = new();
    private readonly Dictionary<string, Queue<string>> _events = new();
    private readonly Dictionary<string, DisChannel> _channels = new();

    private TkNative(DisVm vm, ITkHost host)
    {
        _vm = vm;
        _host = host;
        Module = BuildModule();
    }

    public DisNativeModule Module { get; }

    public static TkNative Create(DisVm vm, ITkHost host) => new(vm, host);

    public int ToplevelCount => _tops.Count;
    public int LastToplevel { get; private set; }

    /// <summary>Create a headless toplevel for command-level tests.</summary>
    public int CreateToplevelForTest(int width, int height)
    {
        var st = new ToplevelState { Display = _vm.Heap.NewDisplay(width, height) };
        _tops[st.Display.Handle] = st;
        LastToplevel = st.Display.Handle;
        return LastToplevel;
    }
    public IReadOnlyDictionary<string, Queue<string>> Events => _events;

    public string? TakeEvent(string channelName)
        => _events.TryGetValue(channelName, out var q) && q.Count > 0 ? q.Dequeue() : null;

    public FakeTkWidget? Widget(int top, string path)
        => _tops.TryGetValue(top, out var t) && t.Widgets.TryGetValue(path, out var w) ? w : null;

    public DisImage? CanvasImage(int top, string path)
        => Widget(top, path)?.Canvas;

    private DisNativeModule BuildModule() => new DisNativeModule("Tk")
        .Export("toplevel", unchecked((int)0x96ab1cc9), (v, f) => Toplevel(f))
        .Export("cmd", 0x1ee9697, (v, f) => Cmd(f))
        .Export("namechan", 0x35182638, (v, f) => Namechan(f));

    private void Toplevel(DisFrame f)
    {
        var d = _vm.Heap.NewDisplay(400, 300);
        var st = new ToplevelState { Display = d };
        int id = st.Display.Handle;
        LastToplevel = id;
        _tops[id] = st;
        _vm.SetReturnHandle(f, _vm.Heap.NewOpaque(st).Handle);
    }

    private void Namechan(DisFrame f)
    {
        string name = _vm.ReadArgString(f, 2) ?? "";
        if (_vm.ReadArgRef(f, 1) is DisChannel c)
            _channels[name] = c;
        _events.TryAdd(name, new Queue<string>());
        _vm.SetReturnWord(f, 0);
    }

    private void Cmd(DisFrame f)
    {
        int top = (_vm.ReadArgRef(f, 0) as DisOpaque)?.Value is ToplevelState st ? st.Display.Handle : 0;
        string cmd = _vm.ReadArgString(f, 1) ?? "";
        string err = Execute(top, cmd);
        _vm.SetReturnHandle(f, _vm.Heap.NewString(err).Handle);
    }

    /// <summary>Execute one Limbo Tk command string; returns "" or an error string.</summary>
    public string Execute(int top, string command)
    {
        if (!_tops.TryGetValue(top, out var st)) return "no such toplevel";
        var words = Split(command);
        if (words.Count == 0) return "";
        string head = words[0];
        if (head == "update" || head == "pack" && words.Count > 1 && words[1] == "propagate")
            return "";
        if (head is "frame" or "label" or "button" or "entry" or "listbox" or "scrollbar" or "canvas" or "toplevel")
        {
            if (words.Count < 2) return "missing widget path";
            string path = words[1];
            var w = new FakeTkWidget { Kind = head, Path = path };
            string? text = Option(words, "-text") ?? Option(words, "-label");
            w.Text = text ?? "";
            w.Options = command;
            w.Command = Option(words, "-command") ?? "";
            if (head == "canvas")
                w.Canvas = st.Display.NewImage(DRect.Rect(0, 0, 200, 200), DrawChans.RGBA32, 0, 0);
            st.Widgets[path] = w;
            _host.Create(head, path);
            if (head == "button")
            {
                // Event command is parsed on invoke.
            }
            return "";
        }
        if (head == "pack")
        {
            foreach (var p in words.Skip(1).Where(x => x.StartsWith('.')))
                if (st.Widgets.TryGetValue(p, out var w)) _host.Pack(w, string.Join(' ', words.Skip(2)));
            return "";
        }
        if (head.StartsWith('.'))
        {
            if (!st.Widgets.TryGetValue(head, out var w)) return $"unknown widget \"{head}\"";
            if (words.Count >= 2 && words[1] == "configure")
            {
                string? text = Option(words, "-text") ?? Option(words, "-label");
                if (text is not null) { w.Text = text; _host.SetText(w, text); }
                return "";
            }
            if (words.Count >= 2 && words[1] == "set" && words.Count >= 3)
            {
                w.Text = words[2];
                _host.SetText(w, w.Text);
                return "";
            }
            if (words.Count >= 2 && words[1] == "invoke")
                return InvokeButton(st, w);
            if (words.Count >= 2 && words[1] == "dirty") return "";
            return $"unknown command \"{words[1]}\" for {head}";
        }
        return $"unknown command \"{head}\"";
    }

    private string InvokeButton(ToplevelState st, FakeTkWidget w)
    {
        string script = w.Command;
        // Limbo Tk event convention used by tklib: {send chan value}
        var parts = Split(script);
        if (parts.Count >= 3 && parts[0] == "send")
        {
            string chan = parts[1], value = parts[2];
            if (!_events.TryGetValue(chan, out var q)) { q = new Queue<string>(); _events[chan] = q; }
            q.Enqueue(value);
            if (_channels.TryGetValue(chan, out var c) && c.ElementSize >= 0)
            {
                var bytes = new byte[c.ElementSize];
                var s = _vm.Heap.NewString(value);
                _vm.Layout.WriteHandle(bytes, 0, s.Handle);
                c.Buffer.Add(bytes);
            }
            return "";
        }
        return "";
    }

    /// <summary>Test/host entry: invoke a button by widget path.</summary>
    public string Invoke(int top, string path)
    {
        if (!_tops.TryGetValue(top, out var st)) return "no such toplevel";
        if (!st.Widgets.TryGetValue(path, out var w)) return $"unknown widget \"{path}\"";
        return InvokeButton(st, w);
    }

    private static string? Option(List<string> words, string name)
    {
        int i = words.IndexOf(name);
        return i >= 0 && i + 1 < words.Count ? words[i + 1] : null;
    }

    /// <summary>Tcl/Limbo Tk word splitter: braces group, quotes group.</summary>
    public static List<string> Split(string s)
    {
        var result = new List<string>();
        int i = 0;
        while (i < s.Length)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
            if (i >= s.Length) break;
            if (s[i] == '{')
            {
                int depth = 1, start = ++i;
                while (i < s.Length && depth > 0)
                {
                    if (s[i] == '{') depth++;
                    else if (s[i] == '}') depth--;
                    i++;
                }
                result.Add(s[start..Math.Max(start, i - 1)]);
            }
            else
            {
                int start = i;
                while (i < s.Length && !char.IsWhiteSpace(s[i])) i++;
                result.Add(s[start..i]);
            }
        }
        return result;
    }
}
