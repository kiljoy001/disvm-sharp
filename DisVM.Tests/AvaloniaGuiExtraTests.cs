using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Skia;
using Avalonia.Threading;
using DisVM;
using DisVM.Draw;
using DisVM.Gui;

namespace DisVM.Tests;

public static class AvaloniaTestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<AvaloniaTestApplication>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

public sealed class AvaloniaTestApplication : Application
{
}

public sealed class AvaloniaGuiExtraTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.StartNew(typeof(AvaloniaTestAppBuilder));

    private static async Task FlushUi() => await Dispatcher.UIThread.InvokeAsync(() => { });

    private static byte[] ReadPixels(WriteableBitmap bmp)
    {
        using var fb = bmp.Lock();
        var bytes = new byte[fb.RowBytes * bmp.PixelSize.Height];
        Marshal.Copy(fb.Address, bytes, 0, bytes.Length);
        return bytes;
    }


    [Fact]
    public async Task Avalonia_display_host_open_present_input_and_close()
    {
        await Session.Dispatch<int>(async () =>
        {
        var vm = new DisVm(WordSize.Bits64);
        var display = vm.Heap.NewDisplay(12, 12);
        display.Image.SetRgba(0, 0, 0x80FF8040u);
        display.Image.SetRgba(1, 0, 0x00112233u);
        var host = new AvaloniaDisplayHost();
        var events = new List<DrawInputEvent>();
        host.Input += e => events.Add(e);

        // Present before Open is ignored safely.
        host.Present(display);
        await FlushUi();
        Assert.Null(typeof(AvaloniaDisplayHost).GetField("_bitmap",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(host));

        host.Open(display, "Test Title");
        await FlushUi();
        var window = (Window)typeof(AvaloniaDisplayHost).GetField("_window",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(host)!;
        Assert.Equal("Test Title", window.Title);
        Assert.Equal(12d, window.Width);
        Assert.Equal(12d, window.Height);
        var image = Assert.IsType<Image>(window.Content);
        Assert.Equal(Avalonia.Media.Stretch.None, image.Stretch);

        host.Present(display);
        await FlushUi();
        var bmpField = typeof(AvaloniaDisplayHost).GetField("_bitmap",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var bmp = Assert.IsType<WriteableBitmap>(bmpField.GetValue(host));
        Assert.Equal(new PixelSize(12, 12), bmp.PixelSize);
        var pixels = ReadPixels(bmp);
        Assert.Equal(new byte[] { 32, 64, 128, 128, 0, 0, 0, 0 }, pixels[..8]);
        host.Present(display);
        await FlushUi();
        Assert.Same(bmp, bmpField.GetValue(host));

        // Different size replaces the bitmap and updates the image source.
        var bigger = vm.Heap.NewDisplay(14, 13);
        bigger.Image.SetRgba(0, 0, 0xFFFFFFFFu);
        host.Present(bigger);
        await FlushUi();
        var bmp2 = Assert.IsType<WriteableBitmap>(bmpField.GetValue(host));
        Assert.NotSame(bmp, bmp2);
        Assert.Equal(new PixelSize(14, 13), bmp2.PixelSize);
        Assert.Equal(new byte[] { 255, 255, 255, 255 }, ReadPixels(bmp2)[..4]);
        Assert.Same(bmp2, image.Source);

        // Pointer and keyboard events flow through the window handlers.
        Assert.True(window.IsVisible);
        window.Activate();
        window.Focus();
        window.MouseMove(new Point(4, 5), RawInputModifiers.None);
        window.MouseDown(new Point(6, 7), MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(new Point(6, 7), MouseButton.Left, RawInputModifiers.None);
        window.MouseDown(new Point(8, 9), MouseButton.Middle, RawInputModifiers.None);
        window.MouseUp(new Point(8, 9), MouseButton.Middle, RawInputModifiers.None);
        window.MouseDown(new Point(10, 11), MouseButton.Right, RawInputModifiers.None);
        window.MouseUp(new Point(10, 11), MouseButton.Right, RawInputModifiers.None);
        window.KeyPress(Key.Enter, RawInputModifiers.None, default, null);
        window.KeyRelease(Key.A, RawInputModifiers.None, default, "a");
        await FlushUi();

        var mouse = events.OfType<DrawMouseEvent>().ToList();
        Assert.Contains(mouse, e => e.X == 4 && e.Y == 5 && e.Buttons == 0);
        Assert.Contains(mouse, e => e.X == 6 && e.Y == 7 && e.Buttons == 1);
        Assert.Contains(mouse, e => e.X == 6 && e.Y == 7 && e.Buttons == 0);
        Assert.Contains(mouse, e => e.X == 8 && e.Y == 9 && e.Buttons == 2);
        Assert.Contains(mouse, e => e.X == 10 && e.Y == 11 && e.Buttons == 4);
        Assert.Contains(mouse, e => e.X == 10 && e.Y == 11 && e.Buttons == 0);
        Assert.Contains(events.OfType<DrawKeyEvent>(), e => e.Rune == (int)Key.Enter && e.Down);
        Assert.Contains(events.OfType<DrawKeyEvent>(), e => e.Rune == (int)Key.A && !e.Down);

        host.Close();
        await FlushUi();
        Assert.Contains(events, e => e is DrawCloseEvent close && close.TimeMs == 0);
            return 0;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Avalonia_tk_host_creates_maps_widgets_and_presents()
    {
        await Session.Dispatch<int>(async () =>
        {
        var host = new AvaloniaTkHost();
        var frame = host.Create("frame", ".f");
        Assert.IsType<Border>(frame);
        Assert.IsType<StackPanel>(((Border)frame).Child);
        Assert.IsType<TextBlock>(host.Create("label", ".l"));
        Assert.IsType<Button>(host.Create("button", ".b"));
        Assert.IsType<TextBox>(host.Create("entry", ".e"));
        Assert.IsType<ListBox>(host.Create("listbox", ".lb"));
        Assert.IsType<ScrollBar>(host.Create("scrollbar", ".sb"));
        var canvas = Assert.IsType<Image>(host.Create("canvas", ".c"));
        Assert.Equal(Avalonia.Media.Stretch.None, canvas.Stretch);
        Assert.IsType<Border>(host.Create("mystery", ".m"));
        Assert.NotNull(host.Window);
        Assert.True(host.Window!.IsVisible);
        Assert.NotNull(host.Root);
        Assert.Equal(400d, host.Window.Width);
        Assert.Equal(300d, host.Window.Height);
        Assert.Same(host.Root, host.Window.Content);
        Assert.Equal(8, host.Root!.Children.Count);
        var firstWindow = host.Window;
        host.Create("label", ".l2");
        Assert.Same(firstWindow, host.Window);
        await FlushUi();

        var label = (TextBlock)host.Create("label", ".t");
        host.SetText(label, "L");
        Assert.Equal("L", label.Text);
        var button = (Button)host.Create("button", ".bb");
        host.SetText(button, "B");
        Assert.Equal("B", button.Content);
        var entry = (TextBox)host.Create("entry", ".ee");
        host.SetText(entry, "E");
        Assert.Equal("E", entry.Text);
        var img = (Image)host.Create("canvas", ".cc");
        host.SetText(img, "tag");
        Assert.Equal("tag", img.Tag);
        host.SetText(frame, "ignored");
        host.Pack(label, "-side left");

        var vm = new DisVm(WordSize.Bits64);
        var display = vm.Heap.NewDisplay(2, 1);
        display.Image.SetRgba(0, 0, 0x80FF8040u);
        host.Present(display.Image);
        var source = Assert.IsType<WriteableBitmap>(canvas.Source);
        Assert.Equal(new PixelSize(2, 1), source.PixelSize);
        Assert.Equal(new byte[] { 32, 64, 128, 128 }, ReadPixels(source)[..4]);
        Assert.Null(img.Source);

        var noImage = new AvaloniaTkHost();
        noImage.Present(display.Image);
        Assert.Null(noImage.Window);
            return 0;
        }, CancellationToken.None);
    }

    [Fact]
    public void Pixel_writer_premultiplies_bgra_with_row_stride()
    {
        var src = new uint[] { 0x80FF8040u, 0x00112233u, 0xAA804020u, 0xAAFF8040u };
        int rowBytes = 12; // 4 pixels wide max = 8 bytes used, 4 bytes padding
        IntPtr buf = Marshal.AllocHGlobal(rowBytes * 2);
        try
        {
            for (int i = 0; i < rowBytes * 2; i++) Marshal.WriteByte(buf, i, 0xEE);
            AvaloniaPixel.WriteBgraPremul(src, 2, 2, rowBytes, buf);
            var bytes = new byte[rowBytes * 2];
            Marshal.Copy(buf, bytes, 0, bytes.Length);
            Assert.Equal(new byte[] { 32, 64, 128, 128, 0, 0, 0, 0, 0xEE, 0xEE, 0xEE, 0xEE }, bytes[..12]);
            Assert.Equal(new byte[] { 21, 42, 85, 170, 42, 85, 170, 170, 0xEE, 0xEE, 0xEE, 0xEE }, bytes[12..]);
        }
        finally { Marshal.FreeHGlobal(buf); }
    }
}
