using DisVM.Draw;
using DisVM.Gui;

namespace DisVM.Tests;

public class GuiHostTests
{
    [Fact]
    public void Avalonia_host_implements_the_core_display_contract()
    {
        IDisplayHost host = new AvaloniaDisplayHost();
        Assert.NotNull(host);
    }
}
