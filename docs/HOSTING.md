# Hosting DisVM under a kernel

Status: H1 to H4 implemented and tested (`DisVM.Tests/HostingTests.cs`) for Fog's Dis slice 1.
H5 onward are listed under Later.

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

## Later

Each comes with the Fog slice that first needs it (Fog's Dis.md, items 2 to 6):

* H5. A per-Prog host slot, given to a spawned Prog from the spawning one (Fog slice 3), and the
  error string kept per Prog with it.
* H6. A Prog id source the host supplies (Fog slice 3).
* H7. A module source: `load` asks the host for a module's bytes by path and parks the Prog
  while the host reads them (Fog slice 4).
* H8. An FD finalizer: the host is told when a `ref FD` becomes unreachable (Fog slice 4).
* H9. Marshaling helpers for lists, tuples and `Sys->Dir` (Fog slice 2).

## Tests

`DisVM.Tests/HostingTests.cs`, by requirement number, in both word sizes where the word size
matters, with modules from `TestModuleBuilder` and the purgatorio fixtures.
