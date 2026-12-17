using Bunit;
using DisVM;
using DisVM.Draw;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using BlazorDisplay = DisVM.Blazor.DisDisplay;

namespace DisVM.Blazor.Tests;

public sealed class DisDisplayExtraTests
{
    [Fact]
    public void Present_payload_orders_rgba_bytes_for_all_channels()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = ctx.Render<BlazorDisplay>(p => p.Add(x => x.Width, 2).Add(x => x.Height, 1));
        var heap = new DisHeap(WordSize.Bits64);
        var display = heap.NewDisplay(2, 1);
        display.Image.SetRgba(0, 0, 0x12345678u);
        display.Image.SetRgba(1, 0, 0xFF8040C0u);
        cut.InvokeAsync(() => cut.Instance.Present(display));
        cut.WaitForAssertion(() =>
        {
            var inv = ctx.JSInterop.Invocations.Last(i => i.Identifier == "disvm.present");
            var payload = Assert.IsType<int[]>(inv.Arguments[1]);
            Assert.Equal(new[] { 0x34, 0x56, 0x78, 0x12, 0x80, 0x40, 0xC0, 0xFF }, payload);
            Assert.Equal(2, (int)inv.Arguments[2]!);
            Assert.Equal(1, (int)inv.Arguments[3]!);
        });
    }

    [Fact]
    public void Open_updates_display_and_dimensions_and_close_emits_close_event()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var events = new List<DrawInputEvent>();
        var cut = ctx.Render<BlazorDisplay>(p => p
            .Add(x => x.Width, 64)
            .Add(x => x.Height, 48)
            .Add(x => x.OnInput, e => events.Add(e)));
        var heap = new DisHeap(WordSize.Bits64);
        var display = heap.NewDisplay(3, 5);
        cut.InvokeAsync(() => cut.Instance.Open(display, "title"));
        cut.WaitForAssertion(() =>
        {
            Assert.Same(display, cut.Instance.Display);
            Assert.Equal(3, cut.Instance.Width);
            Assert.Equal(5, cut.Instance.Height);
        });
        cut.InvokeAsync(() => cut.Instance.Close());
        cut.WaitForAssertion(() =>
        {
            Assert.Contains(ctx.JSInterop.Invocations, i => i.Identifier == "disvm.close");
            var ev = Assert.Single(events);
            Assert.Equal(new DrawCloseEvent(0), ev);
        });
        cut.Instance.Dispose();
        cut.WaitForAssertion(() =>
        {
            Assert.Contains(ctx.JSInterop.Invocations, i => i.Identifier == "disvm.close");
        });
    }

    [Fact]
    public void Pointer_wheel_and_keys_map_to_draw_events()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var events = new List<DrawInputEvent>();
        var cut = ctx.Render<BlazorDisplay>(p => p
            .Add(x => x.Width, 40)
            .Add(x => x.Height, 30)
            .Add(x => x.OnInput, e => events.Add(e)));
        var canvas = cut.Find("canvas");
        canvas.TriggerEvent("onpointerdown", new PointerEventArgs { OffsetX = 1.9, OffsetY = 2.8, Buttons = 1 | 2 });
        canvas.TriggerEvent("onpointermove", new PointerEventArgs { OffsetX = 3, OffsetY = 4, Buttons = 4 });
        canvas.TriggerEvent("onpointerup", new PointerEventArgs { OffsetX = 5, OffsetY = 6, Buttons = 0 });
        canvas.TriggerEvent("onwheel", new WheelEventArgs { OffsetX = 7.2, OffsetY = 8.9, DeltaY = 3.7 });
        canvas.TriggerEvent("onkeydown", new KeyboardEventArgs { Key = "z" });
        canvas.TriggerEvent("onkeyup", new KeyboardEventArgs { Key = "Enter" });
        canvas.TriggerEvent("onkeydown", new KeyboardEventArgs { Key = "Tab" });
        canvas.TriggerEvent("onkeyup", new KeyboardEventArgs { Key = "Backspace" });
        canvas.TriggerEvent("onkeydown", new KeyboardEventArgs { Key = "Escape" });
        canvas.TriggerEvent("onkeyup", new KeyboardEventArgs { Key = "ArrowLeft" });
        canvas.TriggerEvent("onkeydown", new KeyboardEventArgs { Key = "ArrowUp" });
        canvas.TriggerEvent("onkeyup", new KeyboardEventArgs { Key = "ArrowRight" });
        canvas.TriggerEvent("onkeydown", new KeyboardEventArgs { Key = "ArrowDown" });
        canvas.TriggerEvent("onkeyup", new KeyboardEventArgs { Key = "Shift" });
        canvas.TriggerEvent("onkeydown", new KeyboardEventArgs { Key = "" });

        Assert.Contains(ctx.JSInterop.Invocations, i => i.Identifier == "disvm.focus");
        Assert.Equal(new DrawMouseEvent(1, 2, 1 | 4, 0, 0), events[0]);
        Assert.Equal(new DrawMouseEvent(3, 4, 2, 0, 0), events[1]);
        Assert.Equal(new DrawMouseEvent(5, 6, 0, 0, 0), events[2]);
        Assert.Equal(new DrawMouseEvent(7, 8, 0, 3, 0), events[3]);
        Assert.Equal(new DrawKeyEvent('z', true, 0), events[4]);
        Assert.Equal(new DrawKeyEvent(13, false, 0), events[5]);
        Assert.Equal(new DrawKeyEvent(9, true, 0), events[6]);
        Assert.Equal(new DrawKeyEvent(8, false, 0), events[7]);
        Assert.Equal(new DrawKeyEvent(27, true, 0), events[8]);
        Assert.Equal(new DrawKeyEvent(0x2190, false, 0), events[9]);
        Assert.Equal(new DrawKeyEvent(0x2191, true, 0), events[10]);
        Assert.Equal(new DrawKeyEvent(0x2192, false, 0), events[11]);
        Assert.Equal(new DrawKeyEvent(0x2193, true, 0), events[12]);
        Assert.Equal(new DrawKeyEvent(0, false, 0), events[13]);
        Assert.Equal(new DrawKeyEvent(0, true, 0), events[14]);
    }
}
