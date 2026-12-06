using DisVM;
using DisVM.Draw;

namespace DisVM.Tests;

public class DrawNativeTests
{
    private static string FixtureRoot => Path.Combine(AppContext.BaseDirectory, "fixtures");

    [Fact]
    public void Real_drawtest_program_renders_exact_pixels_headless()
    {
        var output = new StringWriter();
        var vm = new DisVm(WordSize.Bits64, output);
        vm.RegisterNativeModule(SysNative.Create(output, Path.GetTempPath()));
        var host = new HeadlessDisplayHost();
        var configured = DrawNative.Create(vm, host);
        configured.Width = 64;
        configured.Height = 48;
        configured.FontPath = Path.Combine(FixtureRoot, "fonts", "ascii.6x10.font");
        vm.RegisterNativeModule(configured.Module);

        var module = DisModule.Load(Path.Combine(FixtureRoot, "draw", "drawtest.dis"), WordSize.Bits64);
        var result = vm.Run(module, 100_000);

        Assert.Equal(0, result.ExitCode);
        Assert.True(configured.PresentCount > 0);
        Assert.NotNull(configured.LastPresented);
        var img = configured.LastPresented!;
        Assert.Equal(0xffff0000u, img.GetRgba(0, 0));      // red background
        Assert.Equal(0xff0000ffu, img.GetRgba(32, 24));    // blue filled ellipse centre
        Assert.Equal(0xffff0000u, img.GetRgba(63, 47));    // outside ellipse stays red

        bool sawWhite = false;
        for (int y = 0; y < 16 && !sawWhite; y++)
            for (int x = 0; x < 32 && !sawWhite; x++)
                if (img.GetRgba(x, y) == 0xffffffffu) sawWhite = true;
        Assert.True(sawWhite, "font text should have drawn white pixels");
    }

    [Fact]
    public void Real_drawtest_32bit_program_renders_exact_pixels_headless()
    {
        var output = new StringWriter();
        var vm = new DisVm(WordSize.Bits32, output);
        vm.RegisterNativeModule(SysNative.Create(output, Path.GetTempPath()));
        var host = new HeadlessDisplayHost();
        var configured = DrawNative.Create(vm, host);
        configured.Width = 64;
        configured.Height = 48;
        configured.FontPath = Path.Combine(FixtureRoot, "fonts", "ascii.6x10.font");
        vm.RegisterNativeModule(configured.Module);

        var module = DisModule.Load(Path.Combine(FixtureRoot, "draw", "drawtest32.dis"), WordSize.Bits32);
        var result = vm.Run(module, 100_000);

        Assert.Equal(0, result.ExitCode);
        Assert.True(configured.PresentCount > 0);
        Assert.NotNull(configured.LastPresented);
        var img = configured.LastPresented!;
        Assert.Equal(0xffff0000u, img.GetRgba(0, 0));      // red background
        Assert.Equal(0xff0000ffu, img.GetRgba(32, 24));    // blue filled ellipse centre
        Assert.Equal(0xffff0000u, img.GetRgba(63, 47));    // outside ellipse stays red

        bool sawWhite = false;
        for (int y = 0; y < 16 && !sawWhite; y++)
            for (int x = 0; x < 32 && !sawWhite; x++)
                if (img.GetRgba(x, y) == 0xffffffffu) sawWhite = true;
        Assert.True(sawWhite, "font text should have drawn white pixels");
    }

    [Theory]
    [InlineData(WordSize.Bits32, "geomtest32.dis")]
    [InlineData(WordSize.Bits64, "geomtest64.dis")]
    public void Draw_geometry_methods_answer_from_limbo(WordSize wordSize, string fixture)
    {
        var output = new StringWriter();
        var vm = new DisVm(wordSize, output);
        vm.RegisterNativeModule(SysNative.Create(output, Path.GetTempPath()));
        var draw = DrawNative.Create(vm);
        draw.FontPath = Path.Combine(FixtureRoot, "fonts", "ascii.6x10.font");
        vm.RegisterNativeModule(draw.Module);

        var module = DisModule.Load(Path.Combine(FixtureRoot, "draw", fixture), wordSize);
        var result = vm.Run(module, 100_000, new[] { "geomtest" });

        Assert.True(result.ExitCode == 0, result.ExitMessage + output.ToString());
        Assert.Equal("geom-ok\n", output.ToString());
    }

    [Fact]
    public void Host_events_are_queued_in_order()
    {
        var vm = new DisVm(WordSize.Bits64);
        var draw = DrawNative.Create(vm, new HeadlessDisplayHost());
        draw.PostEvent(new DrawMouseEvent(1, 2, 1, 0, 10));
        draw.PostEvent(new DrawMouseEvent(3, 4, 0, 0, 11));
        draw.PostEvent(new DrawKeyEvent('a', true, 12));
        draw.PostEvent(new DrawCloseEvent(13));

        var e = draw.InputEvents.ToArray();
        Assert.Equal(4, e.Length);
        Assert.Equal(new DrawMouseEvent(1, 2, 1, 0, 10), e[0]);
        Assert.Equal(new DrawMouseEvent(3, 4, 0, 0, 11), e[1]);
        Assert.Equal(new DrawKeyEvent('a', true, 12), e[2]);
        Assert.IsType<DrawCloseEvent>(e[3]);
    }

    [Fact]
    public void Unsupported_Draw_function_faults_with_its_name()
    {
        var b = new TestModuleBuilder(WordSize.Bits64);
        int w = b.Word;
        int data = b.AddType(w, 0x80);
        int entry = b.AddFrameType(1);
        b.AddDefS("Draw", 0);
        int group = b.AddLinkage("Image.arc");
        b.Iload(0, group, b.LocalOffset(0));
        b.Ret();

        var module = DisModule.Load(b.Build(0, entry, dataSize: w), WordSize.Bits64);
        var vm = new DisVm(WordSize.Bits64);
        vm.RegisterNativeModule(DrawNative.Create(vm, new HeadlessDisplayHost()).Module);
        var ex = Assert.Throws<DisRuntimeException>(() => vm.Run(module));
        Assert.Contains("Draw->Image.arc", ex.Message);
        Assert.Contains("not implemented in DisVM v1", ex.Message);
    }
}
