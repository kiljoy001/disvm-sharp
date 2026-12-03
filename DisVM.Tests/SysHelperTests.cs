using DisVM;

namespace DisVM.Tests;

public class SysHelperTests
{
    [Fact]
    public void Sprint_utfbytes_tokenize_pctl_32bit_applet_exits_clean()
    {
        var vm = new DisVm(WordSize.Bits32);
        vm.RegisterNativeModule(SysNative.Create(TextWriter.Null, Path.GetTempPath(), Stream.Null));
        var module = DisModule.Load(Path.Combine(AppContext.BaseDirectory, "fixtures", "sys", "systest32.dis"), WordSize.Bits32);
        var result = vm.Run(module, 100_000);
        Assert.True(result.ExitCode == 0, result.ExitMessage);
    }
}
