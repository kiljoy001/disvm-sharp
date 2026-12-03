using DisVM;
using DisVM.Draw;
using DisVM.Gui;

namespace DisVM.Tests;

public class TkNativeTests
{
    private static string FixtureRoot => Path.Combine(AppContext.BaseDirectory, "fixtures");

    [Fact]
    public void Stopwatch_widget_tree_button_event_and_label_state()
    {
        var vm = new DisVm(WordSize.Bits64);
        vm.RegisterNativeModule(SysNative.Create(TextWriter.Null, Path.GetTempPath()));
        var host = new FakeTkHost();
        var tk = TkNative.Create(vm, host);
        vm.RegisterNativeModule(tk.Module);

        var module = DisModule.Load(Path.Combine(FixtureRoot, "draw", "tktest.dis"), WordSize.Bits64);
        var result = vm.Run(module, 100_000);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(1, tk.ToplevelCount);

        int top = tk.LastToplevel;
        Assert.NotNull(tk.Widget(top, ".f"));
        Assert.NotNull(tk.Widget(top, ".f.b1"));
        Assert.Equal("Start", tk.Widget(top, ".f.b1")!.Text);

        Assert.Equal("", tk.Invoke(top, ".f.b1"));
        Assert.Equal("start", tk.TakeEvent("cmd"));
        Assert.Equal("", tk.Invoke(top, ".f.b2"));
        Assert.Equal("stop", tk.TakeEvent("cmd"));

        Assert.Equal("", tk.Execute(top, ".f.l configure -label {0:00:01}"));
        Assert.Equal("0:00:01", tk.Widget(top, ".f.l")!.Text);

        var err = tk.Execute(top, ".missing invoke");
        Assert.Contains("unknown widget", err);
    }

    [Fact]
    public void Canvas_is_a_Draw_image_surface()
    {
        var vm = new DisVm(WordSize.Bits64);
        var host = new FakeTkHost();
        var tk = TkNative.Create(vm, host);
        int top = MakeTop(tk);
        Assert.Equal("", tk.Execute(top, "canvas .c -width 40 -height 30"));
        var canvas = tk.CanvasImage(top, ".c");
        Assert.NotNull(canvas);
        DrawRenderer.FillRect(canvas!, canvas!.R, 0xffff0000u);
        Assert.Equal(0xffff0000u, canvas.GetRgba(1, 1));
        host.Present(canvas);
        Assert.Equal(1, host.PresentCount);
    }

    private static int MakeTop(TkNative tk)
    {
        // Toplevel is normally created by the VM; use a tiny synthetic module.
        var b = new TestModuleBuilder(WordSize.Bits64);
        int w = b.Word;
        int data = b.AddWordType();
        int entry = b.AddFrameType(1);
        b.Ret();
        var m = DisModule.Load(b.Build(0, entry, dataSize: w), WordSize.Bits64);
        // No direct native call available; create via reflection-free test hook:
        return tk.CreateToplevelForTest(400, 300);
    }
}
