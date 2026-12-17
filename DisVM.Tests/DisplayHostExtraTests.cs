using DisVM;
using DisVM.Draw;
namespace DisVM.Tests;
public sealed class DisplayHostExtraTests
{
    [Fact]
    public void Headless_host_opens_presents_and_closes()
    {
        var host = new HeadlessDisplayHost();
        var display = new DisDisplay(new DisHeap(WordSize.Bits32), DRect.Rect(0, 0, 1, 1));
        Assert.False(host.IsOpen);
        host.Open(display, "title");
        Assert.True(host.IsOpen);
        Assert.Same(display, host.Display);
        host.Present(display);
        Assert.Equal(1, host.PresentCount);
        host.Close();
        Assert.False(host.IsOpen);
    }
}
