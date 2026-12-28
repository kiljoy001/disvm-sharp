# Dis VM / .dis format notes

Primary spec: `/home/scott/Repo/purgatorio-64` (64-bit Dis tree), cross-checked
against the 32-bit `/home/scott/Repo/purgatorio` tree. Items marked TODO have
not been verified and must not be assumed.

## Status

| Area | Done | deliberate v1 gap |
|------|------|-------------------|
| Loader | magic (XMAGIC/SMAGIC skip), header, operands, code, heap types, data records, name, external links, HASLDT import groups, exception table | signature verification; `MUSTCOMPILE` execution |
| Types + heap | descriptor sizes/pointer maps, word/big/real/string/array/list/adt/module values, copy semantics, precise mark/sweep, module-data initialisation, Prog-rooted GC | no exception object type |
| Interpreter | arithmetic/logic/conversion/branch, loads/stores, frames/calls/returns, module linkage, addresses/indices, lists/strings, allocation | opcode families in §10; `RAISE` stops the Prog but handler tables are parsed, not dispatched |
| Scheduler + channels | spawn, FIFO run queue, rendezvous/buffered send/recv, sleep queue, Prog fault isolation, ALT *selection helper* | bytecode `IALT`/`INBALT`; `MSPAWN` |
| Sys | subset in §9 with signature-checked links | rest of Sys -> typed link fault; `close`/`exit` are host extensions absent from `sys.m`; Draw/Tk/security/networking |
| Word size | 32/64 slot stride, descriptor sizes, pointer maps, stack/argument ABI, frame layout, native marshalling, mismatch guard | no exhaustive sweep of every module in both trees |

## 1. Container layout

`libinterp/load.c` → `parsemod()` is the authoritative reader. The file is a
single big-endian stream of variable-length operands and fixed sections:

| # | Field | Encoding | Source |
|---|-------|----------|--------|
| 1 | magic | operand | load.c:159 |
| 2 | signature | `SMAGIC` only: length operand + that many bytes | load.c:163-175 |
| 3 | runtime flags (`rt`) | operand | load.c:184 |
| 4 | stack size (`ss`) | operand | load.c:185 |
| 5 | instruction count (`isize`) | operand | load.c:186 |
| 6 | module-data size (`dsize`) | operand | load.c:187 |
| 7 | heap-type count (`hsize`) | operand | load.c:188 |
| 8 | external-link count (`lsize`) | operand | load.c:189 |
| 9 | entry pc (`entry`) | operand | load.c:190 |
| 10 | entry frame type (`entryt`) | operand | load.c:191 |
| 11 | code section | `isize` instructions (see §3) | load.c:198-252 |
| 12 | type descriptors | `hsize` × (id, size, np, map bytes) | load.c:254-279 |
| 13 | module data | TLV records, terminated by a zero byte | load.c:280-378 |
| 14 | module name | NUL-terminated string | load.c:379-390 |
| 15 | external links | `lsize` × (pc, descriptor, 4-byte sig, name) | load.c:392-408 |
| 16 | linkage descriptors | present iff `rt & HASLDT` (0x40) | load.c:410-444 |
| 17 | exception table | present iff `rt & HASEXCEPT` (0x20) | load.c:446-488 |

Magic values (`include/isa.h:188-189`):

* `XMAGIC = 819248` — normal unsigned module.
* `SMAGIC = 923426` — signed module; a signature block follows the magic.

Runtime flags (`include/isa.h:230-236`): `MUSTCOMPILE=1`, `DONTCOMPILE=2`,
`SHAREMP=4`, `DYNMOD=8`, `HASLDT0=16` (obsolete), `HASEXCEPT=32`, `HASLDT=64`.
v1 rejects `HASLDT0` exactly as load.c:410-413 does.

## 2. Operand encoding

`load.c:13-44` (`operand()`), constants in `include/isa.h:191-204`.
An operand is a signed 32-bit value, length selected by the top two bits of
the first byte:

| First byte | Bytes | Value |
|------------|-------|-------|
| `00xxxxxx` | 1 | unsigned 0..63 |
| `01xxxxxx` | 1 | signed 8-bit (`c - 0x80`) |
| `10xxxxxx` | 2 | 14-bit; bit `0x20` sign-extends |
| `11xxxxxx` | 4 | 30-bit; bit `0x20` sign-extends |

The 4-byte form is `(hi << 24) | b1<<16 | b2<<8 | b3`, signed.

## 3. Code section

Each instruction is two bytes (`op`, `add`) followed by operands, exactly as
`load.c:208-251` reads them. Addressing constants are in `isa.h:191-204`;
the opcode numbering is `isa.h:4-182` (INOP=0 … ISELF).

* middle operand: present when `add & 0xC0` is `AXIMM (0x40)`,
  `AXINF (0x80)` or `AXINM (0xC0)`.
* source: `USRC = (add >> 3) & 7`. `AMP=0`, `AFP=1`, `AIMM=2` take one
  operand; `AIND|AMP=4` and `AIND|AFP=5` take two (indirection offset then
  displacement).
* destination: `UDST = add & 7`, same shape, plus `AIMM=2`. `AIND|AIMM=6`
  is not decoded by load.c and is not accepted by this loader.

Operands are retained in `DisInstruction`; no address is resolved until the
interpreter slice.

## 4. Type descriptors and data records

Type descriptor: `id` (operand), byte `size` (operand), pointer-map byte
count `np` (operand), then `np` raw map bytes (`load.c:260-279`,
`heap.c:242-256`). The map treats each byte as 8 pointer slots, so `np` is
the number of pointer-sized slot groups, not a byte count of object size.
The loader stores `size`/`np`/map verbatim.

Data records (`load.c:292-378`), byte `sm = (kind << 4) | len`:

| Kind | Name | Payload |
|------|------|---------|
| 1 | `DEFB` | `len` bytes |
| 2 | `DEFW` | `len` × 4-byte Dis word |
| 3 | `DEFS` | `len` UTF-8 bytes, interned as a string |
| 4 | `DEFF` | `len` × 8 bytes (two 4-byte words) |
| 5 | `DEFA` | 4-byte type index + 4-byte element count |
| 6 | `DIND` | 4-byte array index |
| 7 | `DAPOP` | none |
| 8 | `DEFL` | `len` × 8 bytes (two 4-byte words) |

`len == 0` means an extended operand follows. A zero `sm` terminates the
section. `DIND`/`DAPOP` drive the loader's 4-deep array-address stack
(`DADEPTH`, isa.h:217).

## 5. 32-bit vs 64-bit: confirmed differences

The .dis *container* has **no word-size field**, but the bytes it carries are
**ABI-specific**. The compiler emits type sizes, pointer maps and stack sizes
for the target word size (`IBY2WD`), so a module built by 32-bit Limbo must be
run by a 32-bit VM and a module built by 64-bit Limbo by a 64-bit VM. This was
confirmed against both real trees:

| File | 32-bit tree (`purgatorio/dis`) | 64-bit tree (`purgatorio-64/dis`) |
|------|-------------------------------|-----------------------------------|
| `cat.dis` stack size | 640 | 1280 |
| `cat.dis` type 0 size / map | 48 / `ff f0` | 96 / `ff f0` |
| `cat.dis` type 2 size | 40 | 80 |
| `seq.dis` type 0 size / map | 96 / `f0 07 ff` | 176 / `f0 1f fc` |
| `cp.dis` type 0 size / map | 208 / `ff 00 00 7f ff db c0` | 408 / `ff 00 00 ff ff b7 80` |

The pointer maps have the same *shape* but the object sizes and some byte
offsets scale with `sizeof(void*)` (non-pointer `int`/`byte` fields do not, so
`cp` is not a clean 2×). `.ref/infernode-bin` turned out to be a 64-bit
x86-64 build (`file` on its `emu`/`limbo`), not a 32-bit fixture; the genuine
32-bit fixtures are `purgatorio/dis`, `inferno-os/dis` etc. (`IBY2WD = 4`).

| Item | 32-bit | 64-bit | How tested |
|------|--------|--------|------------|
| Magic / header field layout | same | same | `LoaderTests` over both fixture trees |
| Operand encoding | same | same | `LoaderTests`; assembler-built programs |
| `DEFW`/link-signature storage on disk | 4 bytes | 4 bytes | `LoaderTests`, `SysTests` real links |
| `WORD` in memory (`IBY2WD`) | 4 bytes | 8 bytes | `WordSizeSemanticsTests`, `WordSizeBranchCoverageTests` |
| Stack size (`ss`) | 4-byte-slot build | 8-byte-slot build | `Real_32_and_64_bit_builds_encode_different_type_layouts` |
| Type `size` bytes on disk | ABI-specific | ABI-specific | same test; `WordSizeBranchCoverageTests` (12*WORD) |
| Pointer-slot stride in map | 4-byte stride | 8-byte stride | `HeapTests`, `WordSizeSemanticsTests`, branch coverage |
| `int` (Dis `w`) | 32-bit sign-extended into slot | same | `WordSizeSemanticsTests`, arithmetic in both modes |
| `big` (`l`) / `real` (`f`) / `byte` | 64 / 64 / 8 bits | 64 / 64 / 8 bits | `WordSizeBranchCoverageTests` |
| Frame register area / locals | 7*4 bytes for 2 locals | 7*8 bytes | `Frame_register_area_scales_with_mode`; call tests both modes |
| Native arg ABI | args at `8*WORD`, temps 12 bytes | args at `8*WORD`, temps 24 bytes | `ProgLifecycleTests` in both modes; cat/echo capstones |
| Channel element size / queue tracing | WORD | WORD | `WordSizeBranchCoverageTests`, producer/consumer both |
| Module-data string init | pointer slot at 4-byte stride | 8-byte stride | `Module_data_string_initialisation_and_pointer_map_follow_mode` |
| End-to-end | `purgatorio/dis` cat+echo | `purgatorio-64/dis` cat+echo | `SysTests` both modes |

Consequence for the API: `DisModule.Load(..., WordSize)` uses one parser, but
`WordSize` is not cosmetic — it selects the slot stride used to walk the
descriptor maps and allocate frames/data. Pairing a 32-bit image with a
64-bit VM is a caller error. The VM catches the common case at run time: a
module entry frame smaller than `10*WORD` cannot hold the register/argument
ABI and is rejected with a word-size diagnostic. The modes are deliberately
tested apart (`HeapTests.Word_size_modes_use_different_slot_stride`,
`WordSizeSemanticsTests`), including a 32-bit image run in a 64-bit VM.

## 6. Heap and type model (slice b)

`DisHeap` is a managed object heap with a precise **mark/sweep** collector
(the same reachability rule as `libinterp/gc.c` / `heap.c` `markheap`,
`scanptrs`, `initmem`). Objects are addressed by pointer-sized handles so one
implementation serves both modes; `-1` is Dis `H` (nil).

* Allocation is descriptor-driven: `DisAdt` data is `Type.Size` bytes;
  `DisArray` storage is `element.Type.Size * length`; a string is a row of
  runes, as in `libinterp/string.c`: ASCII is stored a byte each and anything
  else a 32-bit rune each, and Limbo indexes, slices, measures and compares by
  the rune. UTF-8 is only for `DEFS`, `array of byte` and I/O.
* Pointer slots are set to `-1` on allocation, non-pointer slots to zero,
  matching `heapz()` + `initmem()` (`heap.c:336-399`).
* The collector scans exactly the slots selected by the pointer map, at the
  mode's word stride. A handle written into a non-pointer slot does not retain
  its target (`HeapTests.Gc_follows_only_descriptor_pointer_slots`).
* Arrays are scanned element-by-element with the element descriptor; list
  cells scan tail and a pointer-typed head. Module refs and strings have no
  outgoing edges.
* `WordLayout` provides word/big/real/byte/handle access at either stride.
  Dis `int` is 32-bit and sign-extended into a word slot (`xec.c:30-35`);
  `big` and `real` are always 8 bytes.

## 7. Interpreter core (slice c)

### Process and frame model (SP-less)

The C interpreter keeps a contiguous stack with `SP`/`TS`/`EX`
(`interp.h:214-231`). This implementation deliberately simplifies that:
each activation frame is a separate `byte[]` sized by its type descriptor and
registered with a frame handle, so `FP` is a frame handle and the call chain is
`frame.SavedFp`. There is **no SP**; locals are `FP + offset`, frames grow by
descriptor size at `FRAME`/`MFRAME`, and `RET` restores the caller's PC/FP/MP.

All process state (`PC`, `FP`, `MP`, module, block/sleep state) lives in
`DisProcess`, not on the .NET call stack, so a Prog is pausable at any
instruction boundary and spawn is cooperative rather than one .NET thread per
Prog. Native Sys calls execute synchronously and are not preempted; that is the
one non-Dis scheduling simplification in v1.

Frame slots: 0-3 are `REGLINK/REGFRAME/REGMOD/REGTYPE`, slot 4 is `REGRET`
(return-address token), the fixed temps area follows, and native arguments
start at `8*WORD` (§9).

### Entry order and faults

`Run` first materialises MP from the loader's data records (pointer slots set
to `H`), then allocates the entry frame from `entryt`, installs the argv
`DisList`, and starts at `entry`. The entry body is the module's exported
`init`; there is no separate initialisation pass. Imported module data is
created at `ILOAD`, but an imported library's init function runs only if Limbo
calls it.

Runtime faults raise `DisRuntimeException`. An unknown or unimplemented opcode
raises `DisExecutionException` carrying the instruction index and opcode byte
(`pc`, `opcode`), never a silent nop. `RAISE` stops the Prog with its string;
handler tables are parsed but not dispatched until a later slice.

`DisVm` runs the parsed instruction stream. Frames and MP are byte arrays;
operands are byte offsets. Frame slots 0-4 are `REGLINK`, `REGFRAME`,
`REGMOD`, `REGTYPE`, `REGRET` (`isa.h:219-224`); locals follow. Direct
addressing (`AMP`, `AFP`, `AIMM`) and `AIND|AMP`/`AIND|AFP` indirection into
arrays/adts are implemented; absent operands use `AXXX` (3) exactly as dec.c
expects. `AXNON` aliases middle to destination, `AXIMM` uses an immediate
scratch slot, `AXINF`/`AXINM` address the current frame / module data.

Implemented families (semantics at family level, cited in `DisVm.cs`):
loads/stores/moves, byte/word/big/real arithmetic and bitwise/shift/logic,
conversions, all integer/real/string branches, `JMP`, `FRAME`/`CALL`/`RET`,
`SPAWN`, `ILOAD`/`IMFRAME`/`MCALL`, `LEA`/`IND*`, `NEW*`/`NEWA*`,
`LENA`/`LENC`/`LENL`, `EXIT`, list `CONSP`/`HEAD*`/`TAIL`, strings
`ADDC`/`INSC`/`INDC`/`CVTCA`/`CVTAC`, channels `NEWC*`/`SEND`/`RECV`, and
`RAISE` (throws). Module data is materialised from the loader's data records
(`DEFB/W/S/F/L`, `DEFA`/`DIND`/`DAPOP`), with pointer slots initialised to `H`
first.

Unimplemented opcodes are typed `DisRuntimeException`s, never silent; §10 lists
the exact families.

## 8. Scheduler and channels (slice d)

Dis processes are cooperative. The run queue is FIFO and a process runs until
it blocks, exits, or exhausts `Quantum` instructions (default 2048, `PQUANTA`
in interp.h), then it goes to the tail. This matches the observable C rule; the
one simplification is that native Sys calls run synchronously and are not
preempted mid-call.

`SPAWN` copies the source frame (stack.c:10-46 `newstack`), gives the child a
fresh process record, and starts it at the branch target. `RET` and `EXIT` end
the *current* Prog: a spawned Prog becomes `Done`, while the initial Prog ends
the VM. A spawned Prog that faults is reported through
`DisVm.ProgFaulted`/`DisVm.Faults` and terminated; sibling Progs continue. A
fault in the initial Prog is reported and then rethrown.

`ISEND`/`IRECV` operate on typed channels (`include/interp.h` Channel):

* capacity 0 is a rendezvous; a sender blocks until a receiver takes the value;
* capacity n buffers n copies of the element descriptor's `size` bytes;
* blocked senders/receivers are woken FIFO, and a freed buffer slot admits the
  oldest blocked sender;
* values are copied by descriptor size, so pointer values remain heap handles.

Dis has **no channel close operation**; there is no "closed/exhausted" state.
An empty channel blocks receivers, a full unbuffered channel blocks senders,
and a nil channel reference is a typed fault.

`NEWCB/W/L/F/P` create built-in typed channels, `NEWCM/NEWCMP` dynamic and
module-typed ones. ALT selection picks the first *ready* case in declaration
order and consumes nothing from unready cases. The rule is implemented by
`DisVm.TrySelectReceive`; bytecode `IALT`/`INBALT` are still unimplemented and
fault with `DisExecutionException` (the compiler Alt-table layout is the
remaining work, not `LEA`, which is implemented).

GC roots include every non-Done Prog's frame chain, module data, blocked
channel, channel buffers and blocked senders' pending values;
`DisVm.CollectGarbage()` performs a full collection with those roots.

Sleeping is a virtual-time queue (`SleepCurrent` + `AdvanceClock`). One tick is
one virtual millisecond; the scheduler advances the clock only when no Prog is
runnable, so a sleeping Prog consumes no instructions and tests never depend on
wall-clock time. Limbo reaches sleep through `Sys->sleep`, which drives this
queue.

## 9. Native Sys and module linkage (slice e)

`ILOAD`/`IMFRAME`/`MCALL` are implemented against the real loader tables:

* `ILOAD name, group` resolves the name (`$Sys` and `Sys` both work) and binds
  each `DisImport` in `LinkageDescriptors[group]` to an exported link
  (load.c:410-444, link.c:63-119). Dis modules bind to their external link pc;
  native modules bind to a host delegate.
* `IMFRAME` allocates the frame advertised by the link; `MCALL` either calls a
  native delegate with the frame or switches PC/MP into the Dis callee, with
  `RET` restoring the caller's MP/module.
* `LEA`/`INDX` store addresses in word slots. The C VM stores raw pointers; the
  managed VM stores tagged address tokens because slots otherwise hold heap
  handles. `AIND` decodes both handles and address tokens.

The v1 native Sys subset is `DisVM.SysNative`:

| Function | v1 behaviour |
|----------|--------------|
| `fildes` | 0/1/2 map to stdin/stdout/stderr (real Sys function; needed by commands) |
| `print`, `fprint` | `%s %d %ud %bd %c %r %%`, host `TextWriter` |
| `sleep` | virtual-time sleep queue (`SleepCurrent`) |
| `open`, `create` | host files under a sandbox root; `..` escapes rejected |
| `read`, `write` | byte arrays (`DisArray`) |
| `close` | host extension (absent from `module/sys.m`); disposes the FD |
| `exit` | host extension (absent from `module/sys.m`); status/message |

Signatures for the real functions are transcribed from
`/home/scott/Repo/purgatorio-64/libinterp/sysmod.h` (`Runtab`, generated from
`module/sys.m`): fildes `1478f993`, print `ac849033`, fprint `f46486c8`,
sleep `e67bf126`, open `8f477f99`, create `54db77d9`, read/write `7cfef557`.
`ILOAD` compares the caller's `DisImport.Signature` with the native export,
mirroring `link.c linkm`; a mismatch is a typed link fault. Unknown functions
fault with `Sys->name(): not implemented in DisVM v1`.

Unhandled `raise "fail:..."` stops the initial Prog with `ExitCode=1` and
`ExitMessage` in `DisExecutionResult`; ordinary return is 0. The optional
`Sys->exit` extension propagates its string the same way.

Native frame ABI (libinterp/runt.h): `NREG-1` saved words, the return-address
word at `4*WORD`, then the temps area. The purgatorio 32-bit runtime uses
`temps[12]`, the 64-bit one `temps[24]`, so arguments begin at `8*WORD` in
both modes. The return-address word is a tagged address token written by
`LEA`; native functions write their result through it.

Entry arguments: Limbo `init(nil: ref Draw->Context, args: list of string)`
receives a `DisList` of `DisString`s; the list is installed at the
compiler's pointer-parameter slots (slot 8 onward). Directories for file I/O
are virtualized under the sandbox root.

Capstone evidence: the simplest suitable program is real `echo.dis`, whose
Sys imports are exactly `fildes`, `fprint`, `write`; run as
`echo hello world` it must produce `"hello world\n"`. The file-I/O capstone is
real `cat.dis`, imports `fildes`, `fprint`, `open`, `read`, `write`; it copies
a sandboxed file byte-for-byte. Both come from `purgatorio-64/dis` and
`purgatorio/dis` (32-bit) and are tested in their matching word modes. Oracle:
the independently specified CLI behaviour and input file, not output copied
from this VM; the host `emu` binary was not used.

## 10. Out of scope for v1

* **No JIT**: interpreter only. `MUSTCOMPILE` modules are parsed but cannot run
  until a compiler exists.
* **Unimplemented opcode families** (each faults with `DisRuntimeException`):
  * alt/case: `IALT`, `INBALT`, `IGOTO`, `ICASE`, `ICASEC`, `ICASEL`
  * module/process extras: `IMSPAWN`, `IMNEWZ`, `IRUNT`
  * case/move helpers: `ITCMP`, `IMOVPC`, `IECLR`, `ISELF`
  * slices: `ISLICEA`, `ISLICELA`, `ISLICEC`
  * memory copies: `IMOVMP`
  * lists: `ICONSB`, `ICONSW`, `ICONSF`, `ICONSM`, `ICONSMP`, `IHEADM`,
    `IHEADMP`
  * strings/conversions: `ICVTWC`, `ICVTCW`, `ICVTLC`, `ICVTCL`
  * wide math: `IMULX`, `IDIVX`, `ICVTXX`, `IMULX0`, `IDIVX0`, `ICVTXX0`,
    `IMULX1`, `IDIVX1`, `ICVTXX1`, `ICVTFX`, `ICVTXF`, `IEXPW`, `IEXPL`,
    `IEXPF`
* **Exceptions**: handler tables are parsed but not dispatched; `RAISE` throws.
* **Signature verification**: `SMAGIC` files are parsed and flagged
  `IsSigned`, with the signature bytes skipped.
* **Modules**: Draw/Tk/security/networking are not provided; an import not
  exported by the native Sys subset fails at link time.

## 11. Draw core (slice g, headless)

`DisVM.Draw` is a UI-free software rasterizer for the Draw interface in
`/home/scott/Repo/purgatorio-64/module/draw.m` (cross-checked against
`inferno-os`; the interface is the same). It does not use Avalonia and runs
headless in the core library.

Implemented:

* `DrawChans` descriptors: GREY1/2/4/8, CMAP8 (declared; no palette map yet),
  RGB24, RGBA32, ARGB32, XRGB32; `depth` is total bits per pixel and
  `bytesperline` follows libdraw/bytesperline.c.
* `DPoint`, `DRect` with canon/clip/intersect/inset/contains/combine.
* `DisDisplay` (memory display), `DisScreen`, `DisImage` pixel buffers,
  `DisFont`/`DisSubfont` glyph metrics. All derive from `DisHeapObject` and
  are traced by the GC; pixel storage is canonical 0xAARRGGBB, while Draw
  colors enter as 0xRRGGBBAA.
* Ops: `draw` with clipping and 8-bit source-over (`SoverD`), fill/copy `S`,
  `Clear`, filled rect, line (Bresenham + radius brush), filled ellipse,
  ellipse outline, polygon fill/outline, border, text and text extents,
  read/write pixels for RGB24/RGBA32/grey.
* Fonts: `.font` text (libdraw/buildfont.c) plus subfont files that are an
  image followed by n/height/ascent and Fontchar records
  (libmemdraw/openmemsubfont.c). Compressed image blocks use the
  libmemdraw/cload.c run-length decoder. Loaded `fonts/misc/ascii.6x10.font`
  in tests; glyph pixels and advances are asserted exactly.

Deliberate v1 gaps:

* Porter-Duff operators other than SoverD/S/Clear are not implemented; they
  currently fall back to source-over instead of faulting. This must be
  narrowed or completed before claiming faithful Draw compositing.
* CMAP8 palette lookup, RGB15/RGB16 packing, alpha-channel grey formats,
  replicated matte semantics beyond the basic path, arcs/beziers/splines,
  and image name/export/top/bottom/flush are not wired.
* `drawtest.b` is compiled in both modes; see
  `DisVM.Tests/fixtures/draw/README.md` for the exact commands
  (`purgatorio-64/Linux/amd64/bin/limbo` and
  `purgatorio/Linux/386/bin/limbo`, both with the matching `module` include
  path). `drawtest32.dis` (628 bytes) is the 32-bit image; it runs in
  `WordSize.Bits32` with the same exact-pixel assertions as the 64-bit image.
* Draw is not exposed as a native module here; slice (h) adds the host
  presentation and event plumbing.

## 12. Draw native module and Avalonia host (slice h)

`DrawNative` binds the native `"Draw"` module through the same ILOAD name+
signature path as Sys. Limbo-visible Display/Image/Font values are opaque heap
handles; the test program only passes them back to Draw methods, so no field
layout is assumed. Display's standard field block (`image/white/black/opaque/
transparent`) is populated for programs that read `display.white` etc.

Bound (signatures from `libinterp/drawmod.h`):

| Function | Behaviour |
|---|---|
| `Display.allocate` | headless memory display, host `Open` |
| `Display.color` | 1x1 replicated RGBA color image |
| `Display.newimage` | typed memory image |
| `Image.draw` | clip + source-over/matte onto memory image |
| `Image.fillellipse` | filled ellipse from source color |
| `Image.text` | font glyphs onto image, returns Point |
| `Image.flush` | host `Present`, records last image |
| `Font.open` | loads `.font` + subfont via FontLoader |

Everything else exported by Draw faults at link with
`Draw-><name>(): not implemented in DisVM v1` (arc, drawop, gendraw, line,
poly, border, font.build, screen/window ops, image files, ...).

`IDisplayHost` is the core UI-free presentation contract; `HeadlessDisplayHost`
is the null host. `DisVM.Gui/AvaloniaDisplayHost` uses a `WriteableBitmap`
(BGRA8888) and maps pointer buttons to Draw bits 1/2/4 and window coordinates;
all window/bitmap calls are posted to the Avalonia UI thread, never run on the
VM scheduler. Window close emits `DrawCloseEvent`. A Prog fault is reported by
the normal VM fault surface and does not destroy the host window.

v1 gap: host events are queued in `DrawNative.InputEvents`; the Draw
Wmcontext channel (`ptr`/`kbd`/`ctl`) is not yet exposed to Limbo. That is the
remaining piece for real interactive Draw programs and is deferred with the Tk
work.

## 13. Tk-on-Avalonia subset (slice i)

Native `"Tk"` binds `module/tk.m` commands through `TkNative` in DisVM.Gui.
Widgets are mapped to an `ITkHost`; `AvaloniaTkHost` creates Avalonia controls
(native look is intended), while tests use `FakeTkHost` because no Avalonia
headless-platform package is included. Command strings are split with Tcl/Tk
brace rules.

| Surface | Supported |
|---|---|
| widgets | frame, label, button, entry, listbox, scrollbar, canvas |
| toplevel | `toplevel`, `namechan`, `cmd`, `update`, `pack`, `pack propagate` |
| widget commands | `configure -text/-label`, `set`, `invoke`, `dirty` (no-op) |
| events | button `-command {send chan value}` queues the value on the named Tk channel |
| canvas | a Draw `DisImage` surface; `AvaloniaTkHost` presents it in an `Image` |

Named gaps: text widget, menu, scale, image widgets, canvas *items* (canvas is
only a drawable surface), Tk bindings/focus/traversal model, scrollbar
attachment semantics (it exists as a control but not tied to a listbox),
`pointer`/`keyboard` native routing into Tk widgets, and the full Wmclient/
Tkclient/Titlebar stack.

Probe program: `appl/wm/stopwatch.b` (imports Sys, Draw, Tk, Tkclient,
Daytime). We use its widget-tree command subset
(`frame`, `button`, `label`, `pack`, `update`) via the real `tktest.b` fixture
compiled with local limbo. Trimmed: Tkclient/Wmlib/Titlebar window chrome,
Daytime and the timer loop. Button invoke on `.f.b1` delivers `start` to the
`cmd` channel; label configure state is observable; unknown widget returns a
Tk-style error string rather than crashing the VM.

## 14. Blazor web surface (DisVM.Blazor)

`DisVM.Blazor.DisDisplay` (component `DisDisplay`) is the third `IDisplayHost`
surface. It owns a `<canvas>` and forwards DOM pointer/keyboard events as the
same `DrawInputEvent` records as Avalonia (buttons 1/2/4, window coordinates,
tabindex focus on pointer-down, disposal = host close). It does **not** depend
on Avalonia or DisVM.Gui; it references only core DisVM + ASP.NET Components.

Paint mechanism: core `DisImage` canonical 0xAARRGGBB is converted to a
row-major RGBA `int[]` (values 0..255) and passed to
`window.disvm.present(canvas, payload, w, h)`, which wraps it in
`Uint8ClampedArray` and `ImageData` and calls `putImageData`. No base64.
`int[]` is the established browser-interop contract: Blazor marshals it as a
JSON number array, while a `byte[]` path would need its own encoding. Cost:
the payload is marshalled per present (four JSON numbers per pixel, larger
than a binary buffer); present at application frame rate, not per VM
instruction. A future optimization is a shared-memory/Uint8ClampedArray path.

Embedding: `<DisDisplay Width="640" Height="480" OnInput="OnDrawInput" />`;
the app creates `DrawNative.Create(vm, componentRef)` after render. Component
parameters: `Width`, `Height`, `OnInput` (`EventCallback<DrawInputEvent>`).
Tests use bUnit + fake JSInterop to assert the paint call dimensions/byte
length and pointer/key mapping; the real `drawtest.dis` runs against the
component's memory display end-to-end (the JS paint call itself is the only
untested seam).

Web Tk is **not** included in this step, and the decided direction is not a
mapping of Tk widgets to Blazor components. Following the web-Tk precedent,
the future web Tk for DisVM renders its own widget tree: a Tk command
interpreter and widget layout/rasterizer over the Draw primitives, presented
through the same `DisVM.Blazor` canvas (`DisDisplay`) and fed by the same
`DrawInputEvent` back-channel. The browser supplies only the canvas and DOM
events, exactly as `DisDisplay` already does. The Avalonia Tk host (slice i)
remains the desktop surface with native controls and its expected look; the
web Tk is a second rendering backend sharing the `tk.m` command surface,
widget paths and event-string format with it. The tklib usage patterns probed
in slice (i) (stopwatch widget tree, `send chan value` events) are the
compatibility bar. This is recorded as direction only; no web Tk code is
started.

## 15. 9P mounts for Limbo paths (NinePSharp)

The host can mount a connected NinePSharp 9P2000 client at a Dis namespace
prefix before `Run`:

```csharp
var client = new NinePSharp.Client.NinePClient(clientStream);
vm.Mount9P("/dom", client);   // negotiates Tversion + Tattach
```

`Sys->open`, `read`, `write` and `create` for paths under `/dom` are served by
9P `Twalk`/`Topen`/`Tread`/`Twrite`/`Tcreate`; paths outside the mount keep the
existing sandboxed host-file behaviour. Each open gets its own fid and offset.
`Tread` is asynchronous: the Prog is parked in `ProcessState.Io` and the
scheduler waits on the pending task (no spin); when it completes the native
return value is written and the Prog is re-queued. `Twrite`/`Tcreate` are
issued synchronously on the VM thread in this slice.

Test proof: `TestNinePServer` exposes `/data/text` and `/data/event`; the
32-bit `domtest32.dis` writes `one`, blocks on the event file, then writes
`two`. The test signals the event and asserts writes `[one, two]`, exit 0.
`domcount.b` (`domcount32.dis`) is the resume-site applet: it reads the button
event path and increments the span text path; paths are constants at the top
of the source and default to
`/dom/html/body/div[1]/span[1]/text` and
`/dom/html/body/div[1]/button[1]/event`.

v1 gaps: no `Rstat`/`Rreaddir`/`Tremove`/`Twstat`, and no auth. 9P2000.L
extensions are deliberately out of scope: DisVM targets 9P2000, as Inferno and
9front do, not the Linux dialect.  One attached root per mount remains, and
`Sys->close` clunks the 9P fid only for explicitly closed fds.

## 16. Direction and compatibility sweep

**Project direction (Scott mandate):** DisVM ports as much of purgatorio as
possible *without an entire OS underneath the VM*. The .NET host already
provides what Inferno's kernel provided — GC/heap, threads/tasks, file and
network access. DisVM implements only the Dis-level contract real programs
call; it does not build an Inferno kernel. The Dis-level cooperative
scheduler/channels remain because they are observable Dis semantics; blocking
9P I/O uses .NET tasks to park a Prog without a thread per Prog. Host file I/O
is SysNative; host network is future Sys/9P work.

**Sweep harness:** `CompatibilitySweepTests` loads and runs every top-level
`.dis` copied from `purgatorio/dis` (205) and `purgatorio-64/dis` (179) in the
matching word mode, with SysNative (`stdin` = empty stream), DrawNative (bound
subset), a temp sandbox and a 50,000-instruction budget. Results are written
to `sweep-results.tsv` in the test output.

Current sweep (384 modules):

| Category | Count |
|---|---:|
| clean exit | 22 |
| exit-nonzero | 18 |
| missing import (typed fault names function) | 91 |
| missing native module | 25 |
| I/O fault after linking (host paths absent) | 207 |
| other fault | 18 |
| instruction-budget / deadlock | 3 |

Top missing imports: `pipe` 36, `dirread` 19, `file2chan` 12, `announce` 6,
`readn` 4, `Point.add` 4, `werrstr` 2, `Screen.allocate` 2, `pwrite` 2,
`fauth` 2, `dial` 2.

Clean modules: `B`, `bit2gif`, `canary`, `cat`, `cd`, `echo`, `gif2bit`,
`hello`, `mkdir`, `ms`, `pctltest`, `uuencode`, `whoami` (32-bit) and `B`,
`bit2gif`, `cat`, `cd`, `echo`, `gif2bit`, `mkdir`, `uuencode`, `whoami`
(64-bit).

Missing native modules: `$Keyring` 10, `$Mono` 6, `$Crypt` 3, `$Tk` 2,
`$Math` 2, `$IPints` 2. Other faults are named in `sweep-results.tsv` and are
mostly unimplemented opcodes (`ISLICEA`, `ICASE`, `ICVTWC`), non-command
modules without an entry frame, or nil-list handling.

**What the sweep prompted us to add** (frequency order): `sprint` 65,
`pctl` 28, `fstat` 26 (nil result), `bind` 26 (namespace no-op), `dup` 20,
`mount` 16 (no-op), `dirread` still missing, `chdir` 12 (no-op), `tokenize`
10, `stat` 8 (nil), `seek` 8, `millisec` 7, `aprint` 8, `remove` 4,
`byte2char`/`char2byte`, `export`/`unmount`/`wstat`/`fwstat`/`stream`
(namespace no-ops), `fd2path`, `utfbytes`, `pread`. These lifted clean exits
from 12 to 22; further gains now need `pipe`/`dirread`/file2chan and the
missing native modules rather than cheap Sys stubs, so the sweep stopped.

Host substitutions are deliberate: .NET GC backs host allocations while
`DisHeap` keeps Dis pointer-map tracing; .NET tasks back blocking 9P Tread;
SysNative/9P replace kernel device/namespace machinery. Namespace calls in
the sweep are no-ops rather than a reimplemented namespace.

### Async host API (browser/WASM)

Single-threaded hosts (Blazor WASM) must not block on monitors. Use:

```csharp
await vm.Mount9PAsync("/dom", client);
var run = vm.RunAsync(module, budget, args);
// ...from a click handler:
server.Click();          // completes the delayed event read
var result = await run;  // no Task.GetAwaiter().GetResult(), no spin
```

`Mount9PAsync` awaits Tversion/Tattach; `RunAsync` awaits
`Task.WhenAny(pending 9P tasks)` and resumes the parked Prog, so mount
open/create and Tread/Twrite are awaited cooperatively. The synchronous
`Mount9P`/`Run` API remains for desktop/tests and uses the same pending-IO
mechanism with a blocking wait. The async path is proven by
`Async_mount_and_RunAsync_await_event_on_one_thread`, which runs
`domtest32.dis`, awaits the event read, manually completes it, and observes
`[one, two]` without a thread-per-Prog or monitor wait.
