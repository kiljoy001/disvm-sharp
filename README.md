# DisVM (C#)

A C# implementation of the Dis virtual machine used by Inferno/Limbo. It loads
and executes **real, unmodified `.dis` modules** — header, opcode stream, heap
type descriptors, module data initialisers, import/export linkage and native
module binding — in either 32-bit or 64-bit word mode.

This is not an Inferno emulator. There is no JIT, no Draw/Tk, no networking and
no security module in v1. The VM is an interpreter with a minimal Sys module so
real command-line Limbo programs can run end to end.

## Build and test

```sh
dotnet test DisVM.slnx
```

Target framework: `net10.0`. The only test dependencies are xUnit and the
standard .NET test SDK.

## Minimal host example

The following is the host API contract. An equivalent, executable copy lives in
`DisVM.Tests/HostApiTests.cs`, so this snippet is compiled and run by the suite.

```csharp
using DisVM;

var output = new StringWriter();
var vm = new DisVm(WordSize.Bits64, output);
vm.RegisterNativeModule(SysNative.Create(output, "/tmp/disvm-sandbox"));

var module = DisModule.Load("/path/to/cat.dis", WordSize.Bits64);
var result = vm.Run(module, instructionBudget: 100_000,
                    args: new[] { "cat", "/input.txt" });

Console.WriteLine($"exit={result.ExitCode} message={result.ExitMessage}");
Console.Write(output.ToString());
```

The module must have been compiled for the same word size passed to
`DisVm`/`DisModule.Load`: the `.dis` container has no word-size tag, but its
type sizes and pointer maps are ABI-specific. Loading a 32-bit module into a
64-bit VM is rejected when the entry frame cannot hold the 64-bit
register/argument layout.

## Supported Sys subset

Bind with `SysNative.Create(output, sandboxRoot)`.

| Function | Behaviour |
|---|---|
| `fildes` | 0/1/2 map to stdin/stdout/stderr (required by every real command) |
| `print`, `fprint` | `%s %d %ud %bd %c %r %%` to a host `TextWriter` |
| `sleep` | virtual-time sleep queue |
| `open`, `create` | host files under a sandbox root; `..` escapes rejected |
| `read`, `write` | byte arrays (`DisArray`) |
| `close` | host extension (not in `module/sys.m`); disposes the FD |
| `exit` | host extension (not in `module/sys.m`); sets host status/message |

Signatures are transcribed from `libinterp/sysmod.h` (generated from
`module/sys.m`) and checked at link time. Any other Sys function requested by
a module fails at `ILOAD` with `Sys->name(): not implemented in DisVM v1`,
never silently.

Unhandled `raise "fail:..."` is surfaced as `ExitCode = 1` and
`DisExecutionResult.ExitMessage`; a normal return is `ExitCode = 0`.

## Draw core (headless)

`DisVM/Draw` implements the Draw pixel model without Avalonia: `DisDisplay`
(memory display), `DisImage` pixel buffers, `DrawChans`, `DPoint`/`DRect`,
`DisFont` from Inferno font files, and a software rasterizer for draw/fill/
line/ellipse/polygon/border/text. Tests assert exact pixels, clipping,
compositing, font metrics and glyph masks. The Avalonia host is a later,
separate package; core stays UI-free.

## Embedding Draw with Avalonia

Core never references Avalonia. The GUI host lives in `DisVM.Gui`:

```csharp
using DisVM;
using DisVM.Draw;
using DisVM.Gui;

var vm = new DisVm(WordSize.Bits64);
vm.RegisterNativeModule(SysNative.Create(Console.Out, "/tmp/sandbox"));
var draw = DrawNative.Create(vm, new AvaloniaDisplayHost());
draw.Width = 640;
draw.Height = 480;
draw.FontPath = "/fonts/misc/ascii.6x10.font";
vm.RegisterNativeModule(draw.Module);
var module = DisModule.Load("drawtest.dis", WordSize.Bits64);
var result = vm.Run(module);
```

The same `DrawNative` host is driven headlessly by
`DrawNativeTests.Real_drawtest_program_renders_exact_pixels_headless`
(`HeadlessDisplayHost`), which is the executable form of this example.

## Tk subset on Avalonia

`TkNative` implements the tk.m command surface for frame/label/button/entry/
listbox/scrollbar/canvas, Tk-style paths and brace parsing, and button
`-command {send chan value}` events. `AvaloniaTkHost` maps these to Avalonia
controls; tests use `FakeTkHost` (no Avalonia headless platform package).
Canvas is a Draw image surface; canvas items are not implemented. See
`FORMAT.md` §13 for the command/widget coverage table and named gaps.

## Blazor web surface

`DisVM.Blazor` is a Razor class library with a `DisDisplay` component that
implements `IDisplayHost`. It paints the core memory display to a `<canvas>`
via `window.disvm.present` (an `int[]` RGBA payload -> `Uint8ClampedArray` +
`ImageData`, no base64) and
maps DOM pointer/key events to `DrawInputEvent` (buttons 1/2/4, tabindex focus,
disposal closes the host). Embed with:

```razor
<DisDisplay Width="640" Height="480" OnInput="OnDrawInput" />
```

It depends only on core DisVM + ASP.NET Components; Avalonia and DisVM.Gui are
not referenced. Web Tk is future work, and the decided direction is Tk
rendering its own widgets over Draw onto this canvas (command interpreter +
widget raster + `DrawInputEvent` back-channel), not mapping Tk widgets to
Blazor components. The Avalonia Tk backend stays native-control based. See
`FORMAT.md` §14 for the direction and frame-cost notes.

## 9P mounts

Before `Run`, mount a connected NinePSharp client:

```csharp
var client = new NinePSharp.Client.NinePClient(clientStream);
await vm.Mount9PAsync("/dom", client);
var result = await vm.RunAsync(module);
```

`Sys->open/read/write/create` under `/dom` are served by 9P Twalk/Topen/Tread/
Twrite/Tcreate; a delayed Tread parks the Dis Prog and the scheduler awaits
the task (no spin). Use `Mount9PAsync`/`RunAsync` on single-threaded browser
hosts; the synchronous API remains for desktop. Paths outside mounts use the existing sandbox. See
`FORMAT.md` §15 for the test proof and v1 gaps.

## Direction

DisVM ports as much purgatorio as possible without an Inferno kernel
underneath: .NET supplies GC, threads/tasks and host I/O/network; DisVM
implements only the Dis-level contract programs call. Draw/Tk and the
cooperative Dis scheduler stay because their semantics are observable; a
compatibility sweep over the purgatorio 32/64 `.dis` trees tracks what runs
and what is missing. See `FORMAT.md` §16.

## Deliberate v1 gaps

| Area | Status |
|---|---|
| JIT/compiler | Not implemented; `MUSTCOMPILE` modules load but cannot run. |
| Sys | Minimal subset above; Draw/Tk/net/security are absent. |
| Exceptions | `RAISE` throws; handler tables are parsed but not dispatched. |
| Channels | `SEND`/`RECV` work; bytecode `ALT`/`NBALT` is not implemented (use `DisVm.TrySelectReceive`). |
| Control flow | `CASE`/`GOTO` tables and exception-range tables are not executed. |
| Arrays/strings | Slicing and some conversions (`SLICEA/SLICELA/SLICEC`, `CVTLC/CVTCL`, ...) are not implemented. |
| Opcodes | Unimplemented families throw `DisExecutionException` with the `Pc` and `Opcode`; see `FORMAT.md` §10 for the full list. |
| Signatures | `SMAGIC` is parsed and flagged, but not verified. |

## Documentation

* `FORMAT.md` — `.dis` container layout, operand encoding, 32/64 differences,
  heap/GC discipline, scheduler/channels, native Sys ABI, status table.
* `DisVM.Tests/` — loader tests over real `.dis` fixtures from the 32-bit and
  64-bit Inferno trees, interpreter tests with an in-test assembler, scheduler
  tests, and capstone runs of real `cat`/`echo`.

Capstone proof: real `cat.dis` copies a sandboxed file byte-for-byte and real
`echo.dis` prints `hello world\n`, in **both** 32- and 64-bit modes.
