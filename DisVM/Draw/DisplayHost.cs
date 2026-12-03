namespace DisVM.Draw;

/// <summary>Input events delivered by a Draw display host.</summary>
public abstract record DrawInputEvent(long TimeMs);

public sealed record DrawMouseEvent(int X, int Y, int Buttons, int Wheel, long TimeMs)
    : DrawInputEvent(TimeMs);

public sealed record DrawKeyEvent(int Rune, bool Down, long TimeMs)
    : DrawInputEvent(TimeMs);

public sealed record DrawCloseEvent(long TimeMs) : DrawInputEvent(TimeMs);

/// <summary>
/// Host presentation contract. Core keeps only this interface; Avalonia lives
/// in DisVM.Gui. A null host uses <see cref="HeadlessDisplayHost"/>.
/// </summary>
public interface IDisplayHost
{
    void Open(DisDisplay display, string title);
    void Present(DisDisplay display);
    void Close();
}

/// <summary>Memory-only host used by tests and headless embedding.</summary>
public sealed class HeadlessDisplayHost : IDisplayHost
{
    public int PresentCount { get; private set; }
    public bool IsOpen { get; private set; }
    public DisDisplay? Display { get; private set; }

    public void Open(DisDisplay display, string title)
    {
        Display = display;
        IsOpen = true;
    }

    public void Present(DisDisplay display)
    {
        Display = display;
        PresentCount++;
    }

    public void Close() => IsOpen = false;
}
