using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using DisVM.Draw;

namespace DisVM.Gui;

/// <summary>
/// Avalonia presentation of a headless Dis Draw display. All window/bitmap
/// calls are marshalled to the Avalonia UI thread; the VM scheduler never
/// runs there. Input is translated to Draw button bits (1=left, 2=middle,
/// 4=right) and window coordinates.
/// </summary>
public sealed class AvaloniaDisplayHost : IDisplayHost
{
    private Window? _window;
    private Image? _image;
    private WriteableBitmap? _bitmap;
    private DisDisplay? _display;

    public event Action<DrawInputEvent>? Input;

    public void Open(DisDisplay display, string title)
    {
        Dispatcher.UIThread.Post(() =>
        {
            _display = display;
            _image = new Image { Stretch = Avalonia.Media.Stretch.None };
            _window = new Window
            {
                Title = title,
                Width = display.Rect.Dx,
                Height = display.Rect.Dy,
                Content = _image,
            };
            _window.PointerMoved += (_, e) => EmitPointer(e, 0);
            _window.PointerPressed += (_, e) => EmitPointer(e, ButtonBits(e));
            _window.PointerReleased += (_, e) => EmitPointer(e, 0);
            _window.KeyDown += (_, e) => Emit(e.Key, true);
            _window.KeyUp += (_, e) => Emit(e.Key, false);
            _window.Closed += (_, _) => Input?.Invoke(new DrawCloseEvent(0));
            _window.Show();
        });
    }

    public void Present(DisDisplay display)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_image is null || display.Image is null) return;
            int w = display.Image.Width, h = display.Image.Height;
            if (_bitmap is null || _bitmap.PixelSize.Width != w || _bitmap.PixelSize.Height != h)
            {
                _bitmap = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96),
                    PixelFormat.Bgra8888, AlphaFormat.Premul);
                _image.Source = _bitmap;
            }
            var src = display.Image.ToRgbaArray();
            using var fb = _bitmap.Lock();
            unsafe
            {
                byte* p = (byte*)fb.Address;
                for (int y = 0; y < h; y++)
                {
                    byte* row = p + y * fb.RowBytes;
                    for (int x = 0; x < w; x++)
                    {
                        uint c = src[y * w + x];
                        byte a = (byte)(c >> 24), r = (byte)(c >> 16), g = (byte)(c >> 8), b = (byte)c;
                        row[x * 4 + 0] = (byte)(b * a / 255);
                        row[x * 4 + 1] = (byte)(g * a / 255);
                        row[x * 4 + 2] = (byte)(r * a / 255);
                        row[x * 4 + 3] = a;
                    }
                }
            }
        });
    }

    public void Close() => Dispatcher.UIThread.Post(() => _window?.Close());

    private void EmitPointer(PointerEventArgs e, int buttons)
    {
        var p = e.GetPosition(_window);
        Input?.Invoke(new DrawMouseEvent((int)p.X, (int)p.Y, buttons, 0, 0));
    }

    private static int ButtonBits(PointerPressedEventArgs e)
    {
        var props = e.GetCurrentPoint(null).Properties;
        return (props.IsLeftButtonPressed ? 1 : 0) |
               (props.IsMiddleButtonPressed ? 2 : 0) |
               (props.IsRightButtonPressed ? 4 : 0);
    }

    private void Emit(Key key, bool down) => Input?.Invoke(new DrawKeyEvent((int)key, down, 0));
}
