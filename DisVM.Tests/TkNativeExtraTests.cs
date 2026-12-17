using System.Collections;
using System.Reflection;
using DisVM;
using DisVM.Draw;
using DisVM.Gui;

namespace DisVM.Tests;

public sealed class TkNativeExtraTests
{
    private static (DisVm Vm, TkNative Tk, FakeTkHost Host) New()
    {
        var vm = new DisVm(WordSize.Bits64);
        var host = new FakeTkHost();
        var tk = TkNative.Create(vm, host);
        vm.RegisterNativeModule(tk.Module);
        return (vm, tk, host);
    }

    private static (DisFrame Frame, byte[] Result) Invoke(TkNative tk, DisVm vm, string name, Action<DisFrame> setup)
    {
        int w = vm.Layout.WordBytes;
        var type = new DisTypeDescriptor { Id = -1, Size = 256 * w, PointerMap = Array.Empty<byte>(), FileOffset = 0 };
        var frame = new DisFrame(0x20000001, type, new byte[256 * w], null!);
        var result = new byte[1024];
        Array.Fill(result, (byte)0x5A);
        int token = 0x10000001;
        vm.Layout.WriteWord(frame.Data, 4 * w, token);
        var addresses = typeof(DisVm).GetField("_addresses", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(vm)!;
        ((IDictionary)addresses)[token] = (result, 0);
        setup(frame);
        Assert.True(tk.Module.TryGet(name, out var fn, out _));
        fn(vm, frame);
        return (frame, result);
    }

    private static void ArgHandle(DisVm vm, DisFrame f, int slot, int handle)
        => vm.Layout.WriteHandle(f.Data, vm.ArgumentOffset(slot), handle);

    [Fact]
    public void Native_toplevel_cmd_and_namechan_paths()
    {
        var (vm, tk, host) = New();
        var (_, topResult) = Invoke(tk, vm, "toplevel", _ => { });
        int opaqueHandle = vm.Layout.ReadHandle(topResult, 0);
        Assert.True(opaqueHandle >= 0);
        var opaque = Assert.IsType<DisOpaque>(vm.Heap.Resolve(opaqueHandle));
        Assert.Equal(1, tk.ToplevelCount);
        int top = tk.LastToplevel;
        Assert.True(top > 0);
        Assert.Equal("", tk.Execute(top, "frame .f"));

        var (_, okResult) = Invoke(tk, vm, "cmd", f =>
        {
            ArgHandle(vm, f, 0, opaqueHandle);
            ArgHandle(vm, f, 1, vm.Heap.NewString("label .l -label Hi").Handle);
        });
        Assert.Equal("", ((DisString)vm.Heap.Resolve(vm.Layout.ReadHandle(okResult, 0))!).ToString());
        Assert.Equal("Hi", tk.Widget(top, ".l")!.Text);

        // Nil/non-state toplevel arguments become top 0 and fail lookup.
        var (_, badTop) = Invoke(tk, vm, "cmd", f =>
        {
            ArgHandle(vm, f, 0, -1);
            ArgHandle(vm, f, 1, vm.Heap.NewString("update").Handle);
        });
        Assert.Equal("no such toplevel", ((DisString)vm.Heap.Resolve(vm.Layout.ReadHandle(badTop, 0))!).ToString());

        var strHandle = vm.Heap.NewString("not opaque").Handle;
        var (_, notOpaque) = Invoke(tk, vm, "cmd", f =>
        {
            ArgHandle(vm, f, 0, strHandle);
            ArgHandle(vm, f, 1, vm.Heap.NewString("update").Handle);
        });
        Assert.Equal("no such toplevel", ((DisString)vm.Heap.Resolve(vm.Layout.ReadHandle(notOpaque, 0))!).ToString());

        // Nil command string runs the empty command on a valid toplevel.
        var (_, emptyCmd) = Invoke(tk, vm, "cmd", f =>
        {
            ArgHandle(vm, f, 0, opaqueHandle);
            ArgHandle(vm, f, 1, -1);
        });
        Assert.Equal("", ((DisString)vm.Heap.Resolve(vm.Layout.ReadHandle(emptyCmd, 0))!).ToString());

        // Namechan accepts a nil name and nil channel, returns 0 and creates event queue.
        var (_, nameRes) = Invoke(tk, vm, "namechan", f =>
        {
            ArgHandle(vm, f, 1, -1);
            ArgHandle(vm, f, 2, -1);
        });
        Assert.Equal(0, vm.Layout.ReadWord(nameRes, 0));
        Assert.True(tk.Events.ContainsKey(""));

        var elem = new DisTypeDescriptor { Id = -1, Size = vm.Layout.WordBytes, PointerMap = Array.Empty<byte>(), FileOffset = 0 };
        var channel = vm.Heap.NewChannel(elem, 1);
        var nameHandle = vm.Heap.NewString("chan").Handle;
        var (_, nameRes2) = Invoke(tk, vm, "namechan", f =>
        {
            ArgHandle(vm, f, 1, channel.Handle);
            ArgHandle(vm, f, 2, nameHandle);
        });
        Assert.Equal(0, vm.Layout.ReadWord(nameRes2, 0));
        Assert.True(tk.Events.ContainsKey("chan"));
        int evTop = tk.CreateToplevelForTest(40, 30);
        Assert.Equal(2, tk.ToplevelCount);
        Assert.Equal(evTop, tk.LastToplevel);
        Assert.Equal("", tk.Execute(evTop, "button .b -command {send chan hello}"));
        Assert.Equal("", tk.Invoke(evTop, ".b"));
        Assert.Single(channel.Buffer);
        int bh = vm.Layout.ReadHandle(channel.Buffer[0], 0);
        Assert.Equal("hello", ((DisString)vm.Heap.Resolve(bh)!).ToString());
        // Re-registering preserves existing queue and event strings.
        var (_, nameRes3) = Invoke(tk, vm, "namechan", f =>
        {
            ArgHandle(vm, f, 1, -1);
            ArgHandle(vm, f, 2, nameHandle);
        });
        Assert.Equal(0, vm.Layout.ReadWord(nameRes3, 0));
        Assert.Equal("hello", tk.TakeEvent("chan"));
        Assert.Null(tk.TakeEvent("chan"));
        Assert.Null(tk.TakeEvent("missing"));

        host.Present(vm.Heap.NewDisplay(1, 1).Image!);
        host.Present(vm.Heap.NewDisplay(1, 1).Image!);
        Assert.Equal(2, host.PresentCount);
    }

    [Fact]
    public void Execute_handles_commands_widgets_pack_configure_set_and_errors()
    {
        var (vm, tk, host) = New();
        int top = tk.CreateToplevelForTest(400, 300);
        Assert.Equal("no such toplevel", tk.Execute(999, "update"));
        Assert.Equal("", tk.Execute(top, ""));
        Assert.Equal("", tk.Execute(top, "   "));
        Assert.Equal("", tk.Execute(top, "update"));
        Assert.Equal("", tk.Execute(top, "update whatever"));
        Assert.Equal("", tk.Execute(top, "pack propagate .any"));
        Assert.Equal("", tk.Execute(top, "pack"));
        Assert.Equal("", tk.Execute(top, "pack notwidget"));
        Assert.Equal("missing widget path", tk.Execute(top, "frame"));
        Assert.Equal("missing widget path", tk.Execute(top, "canvas"));
        Assert.Equal("unknown command \"bogus\"", tk.Execute(top, "bogus"));

        foreach (var kind in new[] { "frame", "label", "button", "entry", "listbox", "scrollbar", "canvas", "toplevel" })
        {
            string path = "." + kind;
            Assert.Equal("", tk.Execute(top, $"{kind} {path} -text {kind}-txt -command {{send ev v}}"));
            var w = tk.Widget(top, path)!;
            Assert.Equal(kind, w.Kind);
            Assert.Equal(path, w.Path);
            Assert.Equal(kind + "-txt", w.Text);
            Assert.Equal($"send ev v", w.Command);
            Assert.NotNull(host.Widgets[path]);
        }
        Assert.NotNull(tk.CanvasImage(top, ".canvas"));
        Assert.Null(tk.CanvasImage(top, ".label"));
        Assert.Null(tk.Widget(top, ".missing"));

        // -label fallback and -text precedence; option at end has no value.
        Assert.Equal("", tk.Execute(top, "label .l1 -label OnlyLabel"));
        Assert.Equal("OnlyLabel", tk.Widget(top, ".l1")!.Text);
        Assert.Equal("", tk.Execute(top, "label .l2 -label Lab -text Txt"));
        Assert.Equal("Txt", tk.Widget(top, ".l2")!.Text);
        Assert.Equal("", tk.Execute(top, "label .l3 -text"));
        Assert.Equal("", tk.Widget(top, ".l3")!.Text);

        Assert.Equal("", tk.Execute(top, "pack .frame -side left"));
        Assert.Equal("-side left", tk.Widget(top, ".frame")!.Options);

        Assert.Equal("unknown widget \".missing\"", tk.Execute(top, ".missing invoke"));
        Assert.Equal("", tk.Execute(top, ".label configure -text Updated"));
        Assert.Equal("Updated", tk.Widget(top, ".label")!.Text);
        Assert.Equal("", tk.Execute(top, ".label configure -label Labeled"));
        Assert.Equal("Labeled", tk.Widget(top, ".label")!.Text);
        Assert.Equal("", tk.Execute(top, ".label configure"));
        Assert.Equal("Labeled", tk.Widget(top, ".label")!.Text);
        var direct = new FakeTkHost();
        var fw = Assert.IsType<FakeTkWidget>(direct.Create("label", ".x"));
        Assert.Same(fw, direct.Widgets[".x"]);
        direct.SetText(fw, "Direct");
        Assert.Equal("Direct", fw.Text);
        direct.Pack(fw, "-fill x");
        Assert.Equal("-fill x", fw.Options);
    }

    [Fact]
    public void Execute_set_invoke_split_and_unknown_widget_branches()
    {
        var (vm, tk, host) = New();
        int top = tk.CreateToplevelForTest(400, 300);
        Assert.Equal("", tk.Execute(top, "button .b -text Start -command {send cmd val}"));
        var w = tk.Widget(top, ".b")!;
        Assert.Equal("", tk.Execute(top, ".b set Entered"));
        Assert.Equal("Entered", w.Text);
        Assert.Equal("unknown command \"set\" for .b", tk.Execute(top, ".b set"));
        Assert.Equal("unknown command \"other\" for .b", tk.Execute(top, ".b other"));
        Assert.Equal("unknown widget \".x\"", tk.Invoke(top, ".x"));
        Assert.Equal("no such toplevel", tk.Invoke(123, ".b"));
        Assert.Equal("", tk.Invoke(top, ".b"));
        Assert.Equal("val", tk.TakeEvent("cmd"));
        Assert.True(tk.Events.ContainsKey("cmd"));

        // Non-send command scripts and short send scripts are ignored.
        Assert.Equal("", tk.Execute(top, "button .n -command {noop}"));
        Assert.Equal("", tk.Invoke(top, ".n"));
        Assert.Equal("", tk.Execute(top, "button .s -command {send}"));
        Assert.Equal("", tk.Invoke(top, ".s"));
        Assert.Equal("", tk.Execute(top, "button .s2 -command {send only}"));
        Assert.Equal("", tk.Invoke(top, ".s2"));
        Assert.Equal("", tk.Execute(top, "button .s3 -command {send chan {two words} extra}"));
        Assert.Equal("", tk.Invoke(top, ".s3"));
        Assert.Equal("two words", tk.TakeEvent("chan"));
        Assert.Null(tk.TakeEvent("chan"));

        // Configuring a widget without text options is a no-op.
        Assert.Equal("", tk.Execute(top, ".b configure -command {x}"));
        Assert.Equal("", tk.Execute(top, ".b configure -text BTN"));
        Assert.Equal("BTN", tk.Widget(top, ".b")!.Text);

        Assert.Equal(new[] { "a", "b", "c" }, TkNative.Split("a  b\tc"));
        Assert.Empty(TkNative.Split(""));
        Assert.Empty(TkNative.Split("   "));
        Assert.Equal(new[] { "a b", "c" }, TkNative.Split("{a b} c"));
        Assert.Equal(new[] { "{a} b" }, TkNative.Split("{{a} b}"));
        Assert.Equal(new[] { "ab" }, TkNative.Split("{abc"));
        Assert.Equal(new[] { "}" }, TkNative.Split("}"));
        Assert.Equal(new[] { "" }, TkNative.Split("{a"));
        Assert.Equal(new[] { "" }, TkNative.Split("{}"));
        Assert.Equal(new[] { "quote", "\"two" }, TkNative.Split("quote \"two"));
    }

    private sealed class RecordingTkHost : ITkHost
    {
        public Dictionary<string, FakeTkWidget> Widgets { get; } = new();
        public List<(string Path, string Text)> SetTexts { get; } = new();
        public List<(string Path, string Options)> Packs { get; } = new();
        public object Create(string kind, string path)
        {
            var w = new FakeTkWidget { Kind = kind, Path = path };
            Widgets[path] = w;
            return w;
        }
        public void SetText(object widget, string text)
        {
            var w = (FakeTkWidget)widget;
            w.Text = text;
            SetTexts.Add((w.Path, text));
        }
        public void Pack(object widget, string options)
        {
            var w = (FakeTkWidget)widget;
            w.Options = options;
            Packs.Add((w.Path, options));
        }
        public void Present(DisImage image) { }
    }

    [Fact]
    public void Recording_host_observes_text_pack_command_forms_and_defaults()
    {
        var vm = new DisVm(WordSize.Bits64);
        var host = new RecordingTkHost();
        var tk = TkNative.Create(vm, host);
        int top = tk.CreateToplevelForTest(40, 30);

        Assert.Equal("", tk.Execute(top, "label .l -label A"));
        Assert.Equal("", tk.Execute(top, ".l configure -text B"));
        Assert.Equal("B", tk.Widget(top, ".l")!.Text);
        Assert.Contains((".l", "B"), host.SetTexts);
        host.SetTexts.Clear();
        Assert.Equal("", tk.Execute(top, ".l set C"));
        Assert.Equal("C", tk.Widget(top, ".l")!.Text);
        Assert.Contains((".l", "C"), host.SetTexts);

        Assert.Equal("", tk.Execute(top, "label .p -label P"));
        Assert.Equal("", tk.Execute(top, "pack {} .p"));
        Assert.Equal(".p", tk.Widget(top, ".p")!.Options);
        Assert.Contains((".p", ".p"), host.Packs);

        Assert.Equal("", tk.Execute(top, "label .both -text T -label L"));
        Assert.Equal("T", tk.Widget(top, ".both")!.Text);
        Assert.Equal("", tk.Execute(top, ".both configure -label L2 -text T2"));
        Assert.Equal("T2", tk.Widget(top, ".both")!.Text);

        Assert.Equal("unknown command \"zzz\"", tk.Execute(top, "zzz propagate"));
        Assert.Equal("unknown command \"\"", tk.Execute(top, "{} propagate"));
        Assert.Equal("unknown command \"other\" for .p", tk.Execute(top, ".p other x"));

        Assert.Equal("", tk.Execute(top, "button .b -command {send ev1 val}"));
        Assert.Equal("", tk.Execute(top, ".b invoke"));
        Assert.Equal("val", tk.TakeEvent("ev1"));
        Assert.Equal("", tk.Execute(top, ".b dirty"));
        Assert.Equal("", tk.Execute(top, ".b dirty extra"));

        Assert.Equal("", tk.Execute(top, "frame .f"));
        Assert.Equal("", tk.Widget(top, ".f")!.Command);
        var bare = new FakeTkWidget { Kind = "k", Path = ".k" };
        Assert.Equal("", bare.Text);
        Assert.Equal("", bare.Options);
        Assert.Equal("", bare.Command);

        var option = typeof(TkNative).GetMethod("Option", BindingFlags.Static | BindingFlags.NonPublic)!;
        Assert.Equal("v", (string?)option.Invoke(null, [new List<string> { "-x", "v" }, "-x"]));
        Assert.Null(option.Invoke(null, [new List<string> { "-x" }, "-x"]));
    }

    [Fact]
    public void Namechan_zero_size_channel_send_throws_out_of_range()
    {
        var (vm, tk, _) = New();
        var channel = vm.Heap.NewChannel(null, 1);
        var nameHandle = vm.Heap.NewString("zero").Handle;
        var (_, res) = Invoke(tk, vm, "namechan", f =>
        {
            ArgHandle(vm, f, 1, channel.Handle);
            ArgHandle(vm, f, 2, nameHandle);
        });
        Assert.Equal(0, vm.Layout.ReadWord(res, 0));
        int top = tk.CreateToplevelForTest(20, 20);
        Assert.Equal("", tk.Execute(top, "button .b -command {send zero hi}"));
        Assert.Throws<ArgumentOutOfRangeException>(() => tk.Invoke(top, ".b"));
    }
}
