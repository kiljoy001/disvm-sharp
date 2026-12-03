using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using DisVM.Draw;

namespace DisVM.Gui;

/// <summary>
/// Avalonia widget mapping for the Tk subset. The native look is intentional:
/// Tk widget commands create Avalonia controls rather than cloning Inferno Tk's
/// rasterizer. Canvas is an Avalonia Image showing a Draw DisImage.
/// </summary>
public sealed class AvaloniaTkHost : ITkHost
{
    private readonly Dictionary<string, Control> _widgets = new();

    public Window? Window { get; private set; }
    public StackPanel? Root { get; private set; }

    public object Create(string kind, string path)
    {
        Control c = kind switch
        {
            "frame" => new Border { Child = new StackPanel() },
            "label" => new TextBlock(),
            "button" => new Button(),
            "entry" => new TextBox(),
            "listbox" => new ListBox(),
            "scrollbar" => new ScrollBar(),
            "canvas" => new Image { Stretch = Avalonia.Media.Stretch.None },
            _ => new Border(),
        };
        _widgets[path] = c;
        if (Window is null)
        {
            Root = new StackPanel();
            Window = new Window { Content = Root, Width = 400, Height = 300 };
            Window.Show();
        }
        Root!.Children.Add(c);
        return c;
    }

    public void SetText(object widget, string text)
    {
        switch (widget)
        {
            case TextBlock t: t.Text = text; break;
            case Button b: b.Content = text; break;
            case TextBox t: t.Text = text; break;
            case Image i: i.Tag = text; break;
        }
    }

    public void Pack(object widget, string options)
    {
        // Avalonia StackPanel handles flow; options are retained by TkNative.
    }

    public void Present(DisImage image)
    {
        var ctl = _widgets.Values.OfType<Image>().FirstOrDefault();
        if (ctl is null) return;
        int w = image.Width, h = image.Height;
        var bmp = new WriteableBitmap(new Avalonia.PixelSize(w, h), new Avalonia.Vector(96, 96),
            PixelFormat.Bgra8888, AlphaFormat.Premul);
        var src = image.ToRgbaArray();
        using var fb = bmp.Lock();
        unsafe
        {
            byte* p = (byte*)fb.Address;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    uint c = src[y * w + x];
                    byte a = (byte)(c >> 24), r = (byte)(c >> 16), g = (byte)(c >> 8), b = (byte)c;
                    byte* q = p + y * fb.RowBytes + x * 4;
                    q[0] = (byte)(b * a / 255); q[1] = (byte)(g * a / 255);
                    q[2] = (byte)(r * a / 255); q[3] = a;
                }
        }
        ctl.Source = bmp;
    }
}
