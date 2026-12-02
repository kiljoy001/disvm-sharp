# Dis VM / .dis format notes

Primary spec: `/home/scott/Repo/purgatorio-64` (64-bit Dis tree).
This file records only what the slice-(a) loader has confirmed. Items marked
TODO have not been verified yet and must not be assumed.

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

The .dis *container* has **no word-size field**. The same bytes are accepted
by the 32-bit and 64-bit trees; the VM's `WordSize` API argument selects the
runtime layout. This was confirmed by parsing `cat.dis` from
`purgatorio-64/dis` (64-bit tree) and `.ref/infernode-bin/dis` (32-bit
binaries): both have `isize=92`, `dsize=96`, `hsize=6`, `lsize=1`,
`entry=0`, `entryt=5`, the same type sizes (96/80/88/128/…) and the same
pointer maps. They differ only in `rt` (`0x40` vs `0xC0`, i.e. HASEXCEPT)
and the signature/trailing bytes.

| Item | 32-bit | 64-bit | Status |
|------|--------|--------|--------|
| Magic / header fields | same | same | confirmed, load.c:159-196 |
| Operand encoding | same | same | confirmed, load.c:13-44 |
| `DEFW`/link-signature storage on disk | 4 bytes | 4 bytes | confirmed, load.c:46-60 |
| `WORD` in memory (`IBY2WD`) | 4 bytes | 8 bytes | confirmed, isa.h:226 |
| Type `size`/`np` bytes on disk | same bytes | same bytes | confirmed only for `cat.dis`; wider survey TODO |
| Pointer-field offsets in descriptors | 4-byte stride | 8-byte stride | TODO: verify against a module with pointer-bearing structs |
| `int` (Dis `w`) semantics | 32-bit, sign-extended into slot | same | confirmed by xec.c:30-35 `CW()`; runtime tests TODO |
| `big` (`l`) | 64-bit | 64-bit | confirmed, interp.h:7 |
| `real` (`f`) | 64-bit IEEE | 64-bit IEEE | confirmed, interp.h:9 |
| Stack/frame alignment | word-sized | word-sized | TODO |

Consequence for the API: `DisModule.Load(..., WordSize)` parses one format;
`WordSize` is carried on the module for the later loader/heap/interpreter
slices, not used to choose between two incompatible parsers. If a future
fixture shows type layouts encoded differently per tree, that becomes a
loader variant and will be documented here before code changes.

## 6. Out of scope for v1

* No JIT: interpreter only. `MUSTCOMPILE` modules are parsed but cannot run
  until a compiler exists; this is a documented v1 limitation.
* Signature verification is not implemented; `SMAGIC` files are parsed and
  flagged `IsSigned`, with the signature bytes skipped.
* Draw/Tk/security/networking modules are not provided.
