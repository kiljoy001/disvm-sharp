using DisVM;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace DisVM.Tests;

// docs/HOSTING.md H7 as properties: the source sees exactly the path the program loads, and
// whatever bytes it gives, load gives a module or nil with an error and the Prog goes on; the VM
// never faults or throws for them.
public class ModuleSourcePropertyTests
{
    private static string Bits(WordSize ws) => ws == WordSize.Bits64 ? "64" : "32";

    private static string SysPath(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", "sys", name);

    private static readonly Dictionary<WordSize, byte[]> Greets = new()
    {
        [WordSize.Bits32] = File.ReadAllBytes(SysPath("greet32.dis")),
        [WordSize.Bits64] = File.ReadAllBytes(SysPath("greet64.dis")),
    };

    private static readonly Dictionary<WordSize, DisModule> LoadTests = new()
    {
        [WordSize.Bits32] = DisModule.Load(SysPath("loadtest32.dis"), WordSize.Bits32),
        [WordSize.Bits64] = DisModule.Load(SysPath("loadtest64.dis"), WordSize.Bits64),
    };

    private static DisNativeModule HostSys(TextWriter output) => SysNative.AddPure(new DisNativeModule("Sys"))
        .Export("print", SysNative.Signatures["print"], (vm, f) =>
        {
            string s = SysNative.Format(vm, f, vm.ReadArgString(f, 0) ?? "", 1);
            output.Write(s);
            vm.SetReturnWord(f, s.Length);
        });

    private static (DisExecutionResult Result, string Output) Run(WordSize ws, Func<string, Task<byte[]>> source, params string[] pairs)
    {
        var output = new StringWriter();
        var vm = new DisVm(ws) { ModuleSource = source };
        vm.RegisterNativeModule(HostSys(output));
        var r = vm.Run(LoadTests[ws], 10_000_000, ["loadtest", .. pairs]);
        return (r, output.ToString());
    }

    private static Gen<WordSize> WordSizes => Gen.Elements(WordSize.Bits32, WordSize.Bits64);

    // Paths as a program could write them, never naming a built-in.
    private static Gen<string> Paths =>
        Gen.Elements("/", "/dis/lib/greet.dis", "greet.dis", "../x", "/n/remote/a b", "/dis/ünï.dis", "#U/etc")
            .SelectMany(prefix => ArbMap.Default.GeneratorFor<NonNull<string>>()
                .Select(s => prefix + s.Get.Replace("\0", "")))
            .Where(p => p.Length > 0 && p[0] != '$');

    [Property(MaxTest = 200)]
    public Property TheSourceIsAskedForExactlyThePathTheProgramLoads()
        => Prop.ForAll(Arb.From(Gen.Zip(WordSizes, Paths)), t =>
        {
            var (ws, path) = t;
            var asked = new List<string>();
            var (r, output) = Run(ws, p => { asked.Add(p); return Task.FromResult(Greets[ws]); }, "greet", path);
            return r.ExitCode == 0 && output == "hello from greet\n" && asked.Count == 1 && asked[0] == path;
        });

    // The bytes a source might give: anything at all, greet's image cut short, or greet's image
    // with bytes overwritten.
    private static Gen<(WordSize, byte[])> Images =>
        WordSizes.SelectMany(ws => Gen.OneOf(
            ArbMap.Default.GeneratorFor<byte[]>().Where(b => b is not null),
            Gen.Choose(0, Greets[ws].Length).Select(n => Greets[ws][..n]),
            Gen.ListOf(Gen.Zip(Gen.Choose(0, Greets[ws].Length - 1), Gen.Choose(0, 255)))
                .Select(edits =>
                {
                    byte[] image = (byte[])Greets[ws].Clone();
                    foreach (var (at, value) in edits)
                        image[at] = (byte)value;
                    return image;
                }))
            .Select(image => (ws, image)));

    [Property(MaxTest = 500)]
    public Property AnyBytesFromTheSourceGiveAModuleOrNilAndTheProgGoesOn()
        => Prop.ForAll(Arb.From(Images), t =>
        {
            var (ws, image) = t;
            var (r, output) = Run(ws, p => Task.FromResult(p == "/ok" ? Greets[ws] : image), "only", "/fuzz", "greet", "/ok");
            string first = output.Split('\n')[0];
            return (r.ExitCode == 0 && (first == "loaded" || first.StartsWith("nil: ", StringComparison.Ordinal))
                    && output.EndsWith("hello from greet\n", StringComparison.Ordinal))
                .Label($"exit {r.ExitCode} {r.ExitMessage}; output {output}");
        });
}
