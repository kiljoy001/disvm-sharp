# Hosting DisVM under a kernel

Status: H1 to H7 and H10 implemented and tested (`DisVM.Tests/HostingTests.cs`) for Fog's
Dis slices 1 and 2 and Fog's `load` through the namespace. The rest are listed under Later.

A kernel host runs Dis the way Inferno's emu does: the VM runs the bytecode and the host supplies
`$Sys`. Fog is that host (Fog's `docs/specifications/fog-v1-profiles/Dis.md`, "What disvm-sharp
must provide"). The standalone and browser hosts keep `SysNative` and the defaults below; nothing
here changes how they run.

## H1. Kill from outside

`DisVm.Kill(string status)` may be called from any thread while `Run` or `RunAsync` is running.

* H1.1 The run returns promptly: before the next quantum starts, and at once while it is
  waiting for host I/O (`BlockCurrentOn`) or for a sleeper's wall-clock deadline.
* H1.2 It returns a result, it does not throw. `Killed` is true, `Status` is the given status and
  `ExitCode` is 1.
* H1.3 No Prog runs another instruction and no parked Prog's completion runs after the run
  returns, even when its task completes later.
* H1.4 The first `Kill` wins: a later one does not change the status. A `Kill` before a run
  starts, or after it has returned, does nothing to that or the next run.
* H1.5 A VM runs one run at a time: `Run` or `RunAsync` while a run is going throws
  `InvalidOperationException` and leaves that run alone.

## H2. The run ends with its last Prog

`DisVm.EndWithLastProg` (default false) chooses when a normal end of the first Prog ends the
run.

* H2.1 False, as now: the first Prog returning from `init` (or `EXIT`) ends the run, and other
  Progs stop with it.
* H2.2 True, as Fog's process does: the first Prog's normal end ends only that Prog; the run
  ends when every Prog has ended.
* H2.3 Either way an uncaught exception in the first Prog ends the run at once, with that
  exception's status (H3); an uncaught exception in another Prog ends only that Prog.
* H2.4 With every remaining Prog blocked and nothing to wake one, the run fails with the
  deadlock error, as it does now.

## H3. Status, as Inferno's sh reads it

`DisExecutionResult.Status` is the run's status as a string, Inferno's convention:

| How the run ended | `Status` |
| --- | --- |
| the first Prog returned (and, with H2, every other Prog ended) | `""` |
| uncaught `"fail:reason"` in the first Prog | `"reason"` |
| any other uncaught string exception in the first Prog | the exception's text |
| `Kill(status)` | `status` |
| the host extension `Sys->exit(why)` | as an uncaught exception of `why`; `""` for nil or `""` |

`ExitCode` and `ExitMessage` keep their present meaning.

## H4. Sys building blocks for a host's own `$Sys`

A host that implements `$Sys` itself needs sys.m's signatures and the functions that need no
kernel, without copying `SysNative`'s internals.

* H4.1 `SysNative.Signatures` maps every Sys function name `SysNative` exports with a
  signature to that signature, the values in `libinterp/sysmod.h`. A host exporting a name with
  this signature links where `SysNative`'s export links.
* H4.2 `SysNative.AddPure(DisNativeModule)` exports onto the host's module, with those
  signatures, the functions that need no kernel: `sprint`, `aprint`, `byte2char`, `char2byte`,
  `utfbytes` and `tokenize`. They behave exactly as `SysNative`'s.
* H4.3 `SysNative.Format(DisVm, DisFrame, string format, int firstArg)` returns the text
  `print`, `fprint` and `sprint` produce for that format with the arguments from argument
  `firstArg` on; `%r` is `DisVm.LastError`. A host's `print` writes it to its own descriptor 1.
* H4.4 `utfbytes` reads a slice of an array (`a[i:]`) at the slice's own offset, as
  `byte2char` and every other array argument is read.

## H5. Print verbs, as Inferno's

`sys->print`, `fprint`, `sprint` and `SysNative.Format` format as `libinterp/runt.c`'s `xprint` over
`lib9`'s fmt (`dofmt.c`, `fmt.c`, `fmtquote.c`) and `libmath`'s `gfltconv.c`, `g_fmt.c` and `dtoa.c`.
The expected outputs in `DisVM.Tests/fixtures/sys/fmtverbs.expected` were produced by Inferno's own
emu (purgatorio-64) running `fmtverbs.b`.

* H5.1 Spec. Between `%` and the verb come flags `-` `+` `#` `,` `u` `b` and space, a width, `.` and a
  precision, each width or precision a decimal number or `*` (an int argument, consumed in order; a
  negative `*` width is `-` and its absolute value, as xprint writes it into the format). Parsed as
  `_fmtdispatch`: `0` before any width is the zero flag, `.` starts the precision, `b` makes the
  integer argument a big (64-bit).
* H5.2 Verbs. `%%` writes `%` (width ignored). `%d %o %x %X` format a word, or a big with `b`; `u`
  makes it unsigned (`%ud` of -1 is 4294967295, `%ubd` 18446744073709551615). Signed `%x %X %o` of a
  negative value print a minus sign and the magnitude, as `_ifmt` does (`%x` of -1 is `-1`). `_ifmt`'s
  flags: `+` sign, `#` prefix (`0x`, `0X`, `0` for octal unless it already starts with 0), `,` comma
  every three digits, precision as a minimum digit count, `0` zero pad to the width unless `-`, `-`
  left-justify; its digit buffer limits zero padding exactly as `_ifmt`'s `p > buf+3` does.
  `%c` writes the rune, padded to the width, precision ignored.
  `%s` writes the string (nil is empty, not `(nil)`), precision a rune count, width in runes.
  `%q` writes the string quoted as `fmtquote.c` does: unquoted unless empty (or nil) or it holds a
  rune <= space or a `'`; quoted it is wrapped in `'` with each `'` doubled; `#` always quotes;
  precision is ignored; width counts the output runes. `%r` is `DisVm.LastError`, flags ignored.
* H5.3 Reals. `%e %E %f %g %G` take a real as `gfltconv` does: precision defaults to 6 and is capped
  at 20; digits come from dtoa (mode 0 shortest, 2 significant digits, 3 digits after the point),
  correctly rounded half to even on the exact binary value; `%g` without width or precision is
  `g_fmt` (`0.1` is `.1`, `1e10` is `1e+10`, `100000` is `100000`, `1e6` is `1e+06`); `%g` trims
  trailing zeros unless `#`; the exponent has at least two digits; `+` sign; width pads with spaces
  (the zero flag is ignored for reals, `-` left-justifies); infinity is `Infinity` or `-Infinity` and
  NaN `NaN` with the sign bit as a minus (`-NaN` for 0/0 on x86), width applies.
* H5.4 Not Inferno's: `%Q`, `%S`, `%C` and a space flag are rejected by Limbo's compiler, and
  `%H` prints a reference count and type pointer; none is implemented. An unrecognised verb writes
  the text from `%` through it and consumes no argument. The formatter raises nothing but Dis
  exceptions: a width, precision or digit count that overflows an int, or output over 16 MiB, raises
  `"out of memory: main"` (`exNomem`).
* H5.5 Test: `fmtverbs` (both compilers, both word sizes) prints every verb with the widths, flags
  and precisions of H5.1 to H5.3 and its output equals `fmtverbs.expected` exactly; a property test
  checks `%d %x %o %X` with width and `-`/`0` flags against a model written from `_ifmt`.

## H6. Runtime exceptions, as Inferno's

A runtime fault Inferno raises with `error(exXxx)` is a Dis exception here too: a Limbo
`exception e { "text" => ... }` or `"prefix*"` handler catches it, and unhandled it ends the first
Prog with the text as its status (H3), not a .NET exception out of `Run`. Texts are `libinterp/raise.c`'s.

* H6.1 `"array bounds error"`: an index (`INDX` family) of a nil array or not below the length,
  compared unsigned; a slice (`SLICEA`, `SLICELA`) or string slice, index or insert (`SLICEC`,
  `INDC`, `INSC`) out of range; `Sys->byte2char` and `char2byte` out of range.
* H6.2 `"dereference of nil"`: slicing a nil array to a non-empty range, a nil list's head or tail,
  assigning a slice into a nil array, and a nil base in indirect addressing.
* H6.3 `"zero divide"`: `DIV` and `MOD` of every width by zero.
* H6.4 `"negative array size"`: `NEWA` with a negative length.
* H6.5 Test: `boundstest` catches each of the above by its exact text, and `"array*"` by prefix;
  `boundsfail` ends with status `"array bounds error"` and its output so far.

## H10. Word-size detection

A host may be handed a .dis image without being told which ABI it was compiled for.
`DisModule.DetectWordSize(byte[] image)` returns `WordSize.Bits32` when the image proves it,
`WordSize.Bits64` when it is consistent with the 64-bit ABI, and throws
`DisFormatException` when the image is malformed or its signals contradict.

Two independent signals prove Bits32:

* A type descriptor's pointer map has a bit at word `w` with `(w + 1) * 8 > Size`. In a
  64-bit image every marked word lies inside the descriptor at 8-byte strides.
* A top-level module-data pointer item (`DEFS` or `DEFA`) has an mp target offset
  `= 4 (mod 8)`. A 64-bit image places every pointer item at an 8-byte boundary.

An image with neither signal is returned as Bits64. That is the residual ambiguity: a
32-bit image whose descriptors and data happen to need no proof is indistinguishable
from a 64-bit image, and no signal from the image itself proves 64-bit. A signal that a
pointer bit lies beyond even the 4-byte extent, while another signal proves Bits32, is
a contradiction and raises `DisFormatException`.

Measured over the test fixtures, the first signal proves all 230 32-bit modules and none of
the 64-bit modules; the second proves 228 of the 230 (two sweep32 images have no misaligned
top-level pointer item). Neither produces a false Bits32 on any 64-bit fixture.

`DisModule.Load(byte[] image, string source)` detects the size and then loads the image
with `Load(image, size, source)`.

## H7. A module source

`DisVm.ModuleSource` (`Func<string, Task<byte[]>>?`, default null) lets the host supply the bytes
of every module a program loads by path, as Inferno's `readmod` reads them with `kopen` through
the loading Prog's namespace. A kernel host sets it so that `load` can reach only what the
program's namespace holds. With no source, `load` reads `ModuleRoot` or the host's disk as
before, which only the standalone hosts rely on.

With a source set:

* H7.1 `load` of a path that is not a registered native module or a module the host registered
  calls the source once with that path, exactly as the program wrote it, and parks the Prog until
  the source's task completes, as `BlockCurrentOn` parks a native. `ModuleRoot` and the host's
  disk are never read.
* H7.2 The bytes are parsed in the VM's word size and linked against the loading module's
  imports as any loaded module is; `load` gives a new module reference to it.
* H7.3 A load that cannot be completed returns nil and sets `LastError`, and the Prog goes on,
  as Inferno's `load` returns nil and sets the error string:

  | Why | `LastError` |
  | --- | --- |
  | the source throws, or its task fails | the exception's message |
  | the source's task is cancelled | `load cancelled` |
  | the bytes cannot be parsed as a Dis module in the VM's word size | the parse error's message |
  | an import the module does not export | `link failed fn M->f() not implemented` |
  | an import whose signature differs | `link typecheck M->f() exported/imported` |
  | an export whose frame type the module lacks | `link f has no frame type` |

  The variable `load` assigns holds nil afterwards even when it held a module before.

  `M` is the loaded module's declared name, `f` the import's, and the signatures are lowercase
  hex without a prefix, as `link.c`'s `linkm` prints them.
* H7.4 A `$` name that is not a registered native module is not given to the source: `load`
  returns nil with `LastError` `module not built-in`, as `readmod` does.
* H7.5 Nothing the source returns is kept by path: every `load` asks the source again, because
  the same path can name a different file, or no file, in another Prog's namespace.
* H7.6 A kill while a load is parked ends the run as H1 says, and the load's completion never
  runs.

Loading a native module is unchanged by H7: an import a native does not export still ends the
run with `not implemented in DisVM v1`.

Test: `fixtures/sys/loadtest.b` and `greet.b`, compiled by purgatorio's 32-bit and
purgatorio-64's 64-bit `limbo`, on a host `$Sys` with a source, one test per requirement in both
word sizes.

## H8. An FD finalizer

`DisVm.FdUnreachable` (`Action<DisFd>?`) is told of each `ref FD` a collection sweeps, as
Inferno's FD destructor closes the descriptor when its last reference goes; `DisFd.Host` keeps
what the host needs to close it, such as the descriptor group it was opened in. Inferno counts
references and closes at once; DisVM collects, so with a finalizer set a run that is about to
wait for host I/O, and has allocated since its last collection, collects first once no I/O has
completed within `FdCollectDelay` (2 ms by default). A pipe's reader waiting for its writer's
close is such a wait. Without a finalizer nothing collects on a wait.

Test: `HostingTests` H8, in both word sizes and both run loops.

## H11. A Prog's own state

Inferno keeps each Prog's environment and error strings in its `Osenv`; a kernel host keeps
what it needs per Prog in the VM:

* H11.1 `DisVm.ProgHost` (`object?`) is the running Prog's host object, such as its environment.
  The first Prog's is `FirstProgHost` (default null); a Prog made by `spawn` or `mspawn` starts
  with its spawner's. An `IDisProgHost` (H11.3) is shared instead, the first Prog's from
  `FirstProgHost` as if it had spawned it. Outside a Prog it reads null and setting it does nothing.
* H11.2 `LastError` is the running Prog's error string. A spawned Prog's starts empty, as
  `newprog`'s fresh `Osenv` buffers do; the first Prog's starts as whatever `LastError` held
  before the run. Outside a Prog it is the VM's own.
* H11.3 A host object that implements `IDisProgHost` is told of its holder's spawns and end:
  `spawn` gives the new Prog what `Share(id)` returns for the new Prog's id, and a Prog that ends, by returning, by
  `exit`, by an uncaught exception or by a kill (H14), calls `Ended(module, status)` once on what
  it holds, with the running module's name and progexit's `estr`: `""` for a return or `exit`,
  the exception's text, or `"killed"`. A run that ends with Progs still holding objects, by a
  kill of the run or by the first Prog's end without `EndWithLastProg`, tells nothing: the host
  sweeps what it made.
* H11.4 The completion of a Prog parked by `BlockCurrentOn` runs as that Prog: `ProgHost`,
  `LastError` and `CurrentProgId` are the parked Prog's while it runs.

## H12. Prog ids from the host

`DisVm.ProgIds` (`Func<int>?`) gives the id of every Prog of a run, the first included, so a
kernel can number Progs in its own id space; null numbers them 0, 1, 2 and on, as before.
`CurrentProgId` is the running Prog's id, or -1 outside a Prog.

Test: `HostingTests` H11 and H12, in both word sizes.

## H13. Load of `$self`

`load M "$self"`, as `xec.c`'s `iload` gives it, is the running module: its exports are linked
through the import's descriptor, and the new reference shares the running instance's data, so a
global written through one is read through the other. It never asks the module source. Inferno's
sh loads itself so.

Test: `selftest.b`, compiled by both limbos.

## H14. Prog groups and kills

As Inferno's `/prog/n/ctl` takes `kill` and `killgrp`:

* H14.1 Each Prog is in a Prog group: the first Prog's is its id, and a spawned Prog's is its
  spawner's. `NewProgGroup()` makes the running Prog's group its own id, as `pctl(NEWPGRP)` does;
  `CurrentProgGroup` reads it.
* H14.2 `KillProg(id)` and `KillProgGroup(group)` may be called from any thread. The run ends the
  Prog, or every Prog of the group, before its next quantum, or at once while it waits for host
  I/O, a sleep or a channel. A killed Prog leaves every queue it waits in; one parked on the host
  never runs its completion. Its end is told with status `"killed"`.
* H14.3 A kill of the first Prog without `EndWithLastProg` ends the run with status `killed`. A
  kill of an id no running Prog has, or outside a run, does nothing.

Test: `HostingTests` H14, in both word sizes and both run loops.

## H15. One task for many parks

`BlockCurrentOn(task, …)` may be given one task by many Progs, as a host is when it hands out
`Task.CompletedTask`, or when .NET hands two calls that complete at once with the same small result
one cached task. Each park waits on its own, and every Prog parked on the task runs on when it
completes.

Test: `HostingTests` H15, in both word sizes and both run loops.

## H16. A parked native call keeps its arguments

A native function's frame is the one Inferno's runtime tables give it (`libinterp/sysmod.h` and
its kin, which `limbo -t` makes), with its size and pointer map in each word size. So what a call
is given, such as `sys->read(sys->fildes(0), …)`'s FD, which only the call's frame holds, is still
reachable when a collection runs while the call is parked on host I/O (H8), and its finalizer is
not told until the call has returned. `tools/native-frames.sh` makes `DisVM/NativeFrames.cs` from
a 32-bit and a 64-bit Inferno tree for `$Sys`, `$Math`, `$Draw`, `$Crypt`, `$IPints` and
`$Keyring`. A function of variable arguments (size 0, as `print`) has its frame made by the caller
with a type of its own. A function the tables do not have, such as a host's own, gets a frame wide
enough for any call whose arguments a collection does not see: a host that parks in one should not
rely on an argument alone to keep an object alive.

Test: `HostingTests` H16, in both word sizes and both run loops.

## Exceptions across modules

An exception raised in a module a Prog called into, and not caught there, is caught by the
caller's handler with the caller's module data, as `RET` would have restored it: Inferno's `sh`
catches what `std`'s `raise` builtin raises this way.

Test: `HostingTests.AnExceptionRaisedInALoadedModuleIsCaughtByItsCaller`, with purgatorio's
`raisetest` fixture and the output Inferno's emu gives, in both word sizes.

## Later

Each comes with the Fog slice that first needs it (Fog's Dis.md, items 2 to 6):

* H9. Marshaling helpers for lists, tuples and `Sys->Dir` (Fog slice 2).

## Tests

`DisVM.Tests/HostingTests.cs`, by requirement number, in both word sizes where the word size
matters, with modules from `TestModuleBuilder` and the purgatorio fixtures.
