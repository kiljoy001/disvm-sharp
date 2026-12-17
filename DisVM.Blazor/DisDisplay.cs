using DisVM.Draw;
using DrawDisplay = DisVM.Draw.DisDisplay;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;

namespace DisVM.Blazor;

public partial class DisDisplay : ComponentBase, IDisplayHost, IDisposable
{
    [Parameter] public int Width { get; set; } = 640;
    [Parameter] public int Height { get; set; } = 480;
    [Parameter] public EventCallback<DrawInputEvent> OnInput { get; set; }

    [Inject] public IJSRuntime JS { get; set; } = default!;

    private ElementReference _canvas;
    private DrawDisplay? _display;
    private int[]? _pending;

    public DrawDisplay? Display => _display;
    public ElementReference Canvas => _canvas;

    public void Open(DrawDisplay display, string title)
    {
        _display = display;
        Width = display.Rect.Dx;
        Height = display.Rect.Dy;
        _ = InvokeAsync(StateHasChanged);
    }

    public void Present(DrawDisplay display)
    {
        // Stryker disable once Statement : DisDisplay.Image is allocated in the constructor and never null
        if (display.Image is null) return;
        _pending = ToRgbaPayload(display.Image);
        _ = InvokeAsync(StateHasChanged);
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (_pending is { } bytes)
        {
            _pending = null;
            await JS.InvokeVoidAsync("disvm.present", _canvas, bytes, Width, Height);
        }
    }

    public void Close()
    {
        _ = JS.InvokeVoidAsync("disvm.close", _canvas);
        _ = OnInput.InvokeAsync(new DrawCloseEvent(0));
    }

    public void Dispose() => Close();

    private async Task OnPointerDown(PointerEventArgs e)
    {
        await JS.InvokeVoidAsync("disvm.focus", _canvas);
        await EmitPointer(e);
    }

    private Task OnPointerUp(PointerEventArgs e) => EmitPointer(e);
    private Task OnPointerMove(PointerEventArgs e) => EmitPointer(e);
    private Task OnWheel(WheelEventArgs e)
        => OnInput.InvokeAsync(new DrawMouseEvent((int)e.OffsetX, (int)e.OffsetY, 0, (int)e.DeltaY, 0));

    private Task EmitPointer(PointerEventArgs e)
    {
        int bits = 0;
        if ((e.Buttons & 1) != 0) bits += 1;  // left
        if ((e.Buttons & 2) != 0) bits += 4;  // right
        if ((e.Buttons & 4) != 0) bits += 2;  // middle
        return OnInput.InvokeAsync(new DrawMouseEvent((int)e.OffsetX, (int)e.OffsetY, bits, 0, 0));
    }

    private Task OnKeyDown(KeyboardEventArgs e) => EmitKey(e, true);
    private Task OnKeyUp(KeyboardEventArgs e) => EmitKey(e, false);

    private Task EmitKey(KeyboardEventArgs e, bool down)
    {
        int rune = e.Key.Length == 1 ? e.Key[0] : KeyCode(e.Key);
        return OnInput.InvokeAsync(new DrawKeyEvent(rune, down, 0));
    }

    private static int KeyCode(string key) => key switch
    {
        "Enter" => 13, "Tab" => 9, "Backspace" => 8, "Escape" => 27,
        "ArrowLeft" => 0x2190, "ArrowUp" => 0x2191,
        "ArrowRight" => 0x2192, "ArrowDown" => 0x2193,
        _ => 0,
    };

    // Blazor JS interop path: int[] of RGBA bytes (0..255) -> JSON number array ->
    // Uint8ClampedArray in disvm.js. Kept as int[] for the verified browser path.
    private static int[] ToRgbaPayload(DisImage image)
    {
        var src = image.ToRgbaArray();
        var payload = new int[src.Length * 4];
        for (int i = 0; i < src.Length; i++)
        {
            uint c = src[i];
            // Stryker disable once Bitwise : c is uint, so >> is already a logical shift
            payload[i * 4] = (int)((c >> 16) & 0xff);
            // Stryker disable once Bitwise : c is uint, so >> is already a logical shift
            payload[i * 4 + 1] = (int)((c >> 8) & 0xff);
            payload[i * 4 + 2] = (int)(c & 0xff);
            // Stryker disable once Bitwise : c is uint, so >> is already a logical shift
            payload[i * 4 + 3] = (int)((c >> 24) & 0xff);
        }
        return payload;
    }
}
