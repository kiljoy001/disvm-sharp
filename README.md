# DisVM (C#)

A C# implementation of the Dis virtual machine, the bytecode machine of Inferno and Limbo. It
loads and runs **real, unmodified `.dis` modules** compiled by Inferno's `limbo`, in 32-bit or
64-bit word mode: header, code, heap type descriptors, data initialisers, import and export
linkage, and native modules bound by name and signature.

DisVM is the VM only, the part of Inferno that libinterp is. It does not emulate an Inferno
kernel: the host supplies what emu supplied (files, namespaces, devices, network) through the
native modules it registers. A stand-alone host uses the bundled `SysNative` over a sandboxed
host directory and 9P mounts; a kernel such as Fog supplies `$Sys` itself.

## What runs

* **Every Dis opcode in `isa.h` has a handler**, including `ALT`/`NBALT` over channel arrays,
  `CASE`/`CASEL`/`CASEC` tables, slicing, list and wide-math operations. An opcode outside
  the table faults with `DisExecutionException`, naming the pc and opcode.
* **Exceptions** are dispatched: a module's handler table is parsed and a string exception
  unwinds to the frame whose handler matches it by name or default.
* **Progs and channels**: `spawn`, cooperative scheduling, `SEND`/`RECV`/`ALT`, virtual-time
  `sleep`, and Prog faults reported per Prog without ending its siblings.
* **Async host calls**: a native can park the calling Prog on a .NET task
  (`DisVm.BlockCurrentOn`); the scheduler awaits it without spinning and other Progs run.
* **Real programs**: purgatorio's `cat` and `echo` run byte for byte in both word sizes, and
  Vaultfall, a Limbo game, runs unchanged in a browser.

## Native modules

| Module | Contents |
|---|---|
| `Sys` (`SysNative`) | `fildes`, `print`/`fprint`/`sprint`/`aprint`, `open`/`create`/`read`/`readn`/`pread`/`write`/`pwrite`/`seek`, `dup`, `pipe`, `stat`/`fstat`/`dirread`, `bind`/`unmount`, `chdir`/`remove`, `fd2path`, `iounit`, `fversion`, `pctl`, `sleep`/`millisec`, `byte2char`/`char2byte`/`utfbytes`, `tokenize`, `werrstr`, plus the host extensions `close` and `exit` |
| `$Math` | trigonometric, hyperbolic, exponential, logarithmic, rounding and bit-conversion functions, `dot`, `norm1`, `norm2`, `iamax` |
| `$IPints` | big integers over `BigInteger`: conversions, arithmetic, compare, shifts, bitwise, `expmod`, modular inverse |
| `$Crypt` | SHA1, MD5 and MD4 digests with incremental state, HMAC, RC4, AES and DES with CBC chaining |
| `$Keyring` | the half Keyring shares with `$Crypt` and `$IPints` |
| `Draw` (`DrawNative`) | Inferno's Draw pixel model over a display host (below) |
| `Tk` (`DisVM.Gui`) | a subset of the tk.m command surface on Avalonia |

Signatures come from purgatorio's `libinterp/*mod.h` and are checked at link time. A module
that imports a function no native exports fails at `load` with
`Sys->name(): not implemented in DisVM v1`, never silently. In `SysNative`, `mount`, `export`,
`wstat`, `fwstat` and `stream` are bound but return -1; `dial`, `announce`, `listen`, `fauth`
and `file2chan` are not bound.

## Build and test

```sh
dotnet test DisVM.slnx
```

Target framework `net10.0`. The 9P mount support uses NinePSharp's client.
`DisVM.Coyote.Tests` runs the scheduler, channel, and async-host concurrency paths under
Coyote systematic testing; its build target restores the local `coyote` tool and rewrites the
test and `DisVM` assemblies before testing.

## Minimal host

The executable form of this example is `DisVM.Tests/HostApiTests.cs`.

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

A module must be compiled for the word size given to `DisVm` and `DisModule.Load`: the `.dis`
container has no word-size tag, but its type sizes and pointer maps are ABI-specific, and a
32-bit module whose entry frame cannot hold the 64-bit layout is rejected.

An unhandled `raise "fail:..."` gives `ExitCode = 1` and `ExitMessage`; a normal return gives
`ExitCode = 0`.

## 9P mounts and async hosts

Mount a connected NinePSharp client before running, and run asynchronously:

```csharp
var client = new NinePSharp.Client.NinePClient(clientStream);
await vm.Mount9PAsync("/dev", client);
var result = await vm.RunAsync(module);
```

`Sys` calls under a mount go out as 9P (`Twalk`, `Topen`, `Tread`, `Twrite`, `Tcreate`, `Tstat`);
a slow reply parks only the calling Prog. Paths outside every mount use the sandbox.
`RunAsync` is the API for single-threaded hosts such as the browser. This is how Vaultfall
draws: it opens `/dev/draw/new` and writes draw9 batches with plain `Sys` calls to a draw9
device mounted at `/dev` (see [draw9-sharp](../draw9-sharp)).

## Browser test page: jsvm in DisVM

`DisVM.Web` is a Blazor WebAssembly page that runs the Limbo `jsbc` compiler and
`jsvm` interpreter from the sibling `jsvm` tree inside disvm-sharp in the
browser. It uses `SysMemoryNative` (an in-memory `$Sys`) and embeds the built
`jsvm`/`jsbc` modules and `/lib/regexprops` + `/lib/tzdata` data as static
assets, so no host filesystem or browser `eval` is used. The page can run a
Node-style JavaScript program through jsvm, or Purgatorio CLI programs
(`cat`, `echo`) directly on the VM.

The `/9p` page runs the `js9p` 9P2000 server core in the browser, browsing and
editing an in-memory tree through encoded 9P messages and showing the wire
trace. `wwwroot/js9p.js` mirrors `jsvm/js9p/js9p.js`.

The `/draw` page runs `Draw9.NineP`'s `/dev/draw` device inside the browser
WASM host. A `NinePClient` opens `/draw/new`, walks to `/draw/<id>/data`, and
writes draw9 batches over 9P; the rendered surface is presented to the canvas
as damaged bands. Click the surface to write another batch, or animate it.

```sh
dotnet run --project DisVM.Web -c Release --urls http://127.0.0.1:5188
```

The embedded module/data assets under `DisVM.Web/wwwroot/jsvm/` can be
refreshed from a sibling `jsvm` checkout with `jsvm/build.sh` and
`purgatorio-64/dis/lib/daytime.dis`.

## Display

* **Draw core** (`DisVM/Draw`): Inferno's Draw pixel model with no UI dependency: memory
  display, images, channel formats, Inferno font files, and a software rasterizer for
  draw/fill/line/ellipse/polygon/border/text, tested to exact pixels.
* **Avalonia** (`DisVM.Gui`): a desktop display host and the Tk subset.
* **Blazor** (`DisVM.Blazor`): a `<DisDisplay>` component that paints the memory display to a
  canvas and returns pointer and key input.
* **draw9**: the display protocol of Harvey's `draw9d`, served as a 9P device, lives in its own
  repository, [draw9-sharp](../draw9-sharp). A Dis program reaches it through `Sys` file
  calls, so it needs nothing from the VM.

## Gaps

| Area | Status |
|---|---|
| JIT | None. Every module is interpreted; the `MUSTCOMPILE` flag is read and ignored. |
| Signatures | `SMAGIC` modules load with the signature skipped, not verified. |
| Sys | No `dial`/`announce`/`listen`, `fauth`, `file2chan`; `mount`, `export`, `wstat`, `fwstat`, `stream` return -1. A kernel host supplies its own `Sys`. |
| Modules | No `$Mono`, no full `$Keyring` (certificates, authentication); Tk is a subset. |

The compatibility sweep (`DisVM.Tests/CompatibilitySweepTests.cs`) runs every top-level `.dis`
of purgatorio's 32- and 64-bit `dis` trees and writes what runs and what faults to
`sweep-results.tsv`.

## Documentation

* [FORMAT.md](FORMAT.md): the `.dis` container, operand encoding, 32/64-bit differences, heap
  and GC, scheduler and channels, the native module ABI, and the Draw, Tk, Blazor and 9P
  layers. Its status tables were written slice by slice; where they and the code disagree,
  the code and its tests are right.
* `DisVM.Tests/`: loader tests over real 32- and 64-bit `.dis` fixtures, interpreter tests with
  an in-test assembler, scheduler, heap, Sys, 9P mount and Draw tests, and the sweep.

## License

MIT; see [LICENSE](LICENSE).
