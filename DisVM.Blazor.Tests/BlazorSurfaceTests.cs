using Bunit;
using DisVM;
using DisVM.Draw;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using BlazorDisplay = DisVM.Blazor.DisDisplay;

namespace DisVM.Blazor.Tests;

public class BlazorSurfaceTests
{
    private static string FixtureRoot => Path.Combine(AppContext.BaseDirectory, "fixtures");

    [Fact]
    public void Present_calls_js_with_rgba_payload_and_dimensions()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = ctx.Render<BlazorDisplay>(p => p
            .Add(x => x.Width, 4)
            .Add(x => x.Height, 2));

        var heap = new DisHeap(WordSize.Bits64);
        var display = heap.NewDisplay(4, 2);
        display.Image.SetRgba(0, 0, 0xffff0000u);
        display.Image.SetRgba(3, 1, 0xff0000ffu);

        cut.InvokeAsync(() => cut.Instance.Open(display, "test"));
        cut.InvokeAsync(() => cut.Instance.Present(display));
        cut.WaitForAssertion(() => Assert.Contains(ctx.JSInterop.Invocations, i => i.Identifier == "disvm.present"));

        var inv = ctx.JSInterop.Invocations.First(i => i.Identifier == "disvm.present");
        Assert.Equal(4, (int)inv.Arguments[2]!);
        Assert.Equal(2, (int)inv.Arguments[3]!);
        // The component deliberately sends an int[] payload (commit 634882a):
        // Blazor JS interop marshals it as a JSON number array and disvm.js
        // hands it straight to Uint8ClampedArray, which is the path verified
        // end-to-end in the browser. Values are RGBA bytes in 0..255.
        var payload = Assert.IsType<int[]>(inv.Arguments[1]);
        Assert.Equal(32, payload.Length);
        Assert.Equal(new[] { 255, 0, 0, 255 }, payload[..4]);
        Assert.Equal(new[] { 0, 0, 255, 255 }, payload[^4..]);
    }

    [Fact]
    public void Pointer_and_key_events_map_to_draw_events()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var events = new List<DrawInputEvent>();
        var cut = ctx.Render<BlazorDisplay>(p => p
            .Add(x => x.Width, 20)
            .Add(x => x.Height, 10)
            .Add(x => x.OnInput, e => events.Add(e)));

        var canvas = cut.Find("canvas");
        canvas.TriggerEvent("onpointerdown", new PointerEventArgs { OffsetX = 3, OffsetY = 4, Buttons = 1 });
        canvas.TriggerEvent("onpointerup", new PointerEventArgs { OffsetX = 5, OffsetY = 6, Buttons = 2 });
        canvas.TriggerEvent("onkeydown", new KeyboardEventArgs { Key = "a" });
        canvas.TriggerEvent("onkeyup", new KeyboardEventArgs { Key = "a" });

        var mouseDown = Assert.IsType<DrawMouseEvent>(events[0]);
        Assert.Equal(new DrawMouseEvent(3, 4, 1, 0, 0), mouseDown);
        var mouseUp = Assert.IsType<DrawMouseEvent>(events[1]);
        Assert.Equal(4, mouseUp.Buttons); // right button
        Assert.Equal(new DrawKeyEvent('a', true, 0), events[2]);
        Assert.Equal(new DrawKeyEvent('a', false, 0), events[3]);
    }

    [Fact]
    public void Blazor_project_does_not_reference_Avalonia_or_Gui()
    {
        var refs = typeof(BlazorDisplay).Assembly.GetReferencedAssemblies().Select(a => a.Name).ToArray();
        Assert.DoesNotContain("DisVM.Gui", refs);
        Assert.DoesNotContain(refs, r => r?.StartsWith("Avalonia") == true);
    }

    [Fact]
    public async Task Real_drawtest_runs_against_Blazor_host_memory_display()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = ctx.Render<BlazorDisplay>();
        var vm = new DisVm(WordSize.Bits64);
        vm.RegisterNativeModule(SysNative.Create(TextWriter.Null, Path.GetTempPath()));
        var draw = DrawNative.Create(vm, cut.Instance);
        draw.FontPath = Path.Combine(FixtureRoot, "fonts", "ascii.6x10.font");
        vm.RegisterNativeModule(draw.Module);

        var module = DisModule.Load(Path.Combine(FixtureRoot, "draw", "drawtest.dis"), WordSize.Bits64);
        var result = await cut.InvokeAsync(() => vm.Run(module, 100_000));

        Assert.Equal(0, result.ExitCode);
        Assert.NotNull(draw.LastPresented);
        Assert.Equal(0xffff0000u, draw.LastPresented!.GetRgba(0, 0));
        Assert.Equal(0xff0000ffu, draw.LastPresented.GetRgba(32, 24));
    }
}
