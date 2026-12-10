# Address tokens

Status: rules and limits of the word values `LEA`/`INDX` write, and of their
reclamation. Implemented in `DisVM/AddressTable.cs`; tests in
`DisVM.Tests/AddressTableTests.cs`, `DisVM.Tests/AddressTokenTests.cs` and
`DisVM.Tests/AddressTokenPropertyTests.cs`. The heap and frame model this sits
in is FORMAT.md §6 and §7.

The C interpreter puts a raw pointer in the word slot that holds a `ref`/`ptr`.
This VM cannot expose a CLR reference to Dis code, so `ILEA` and the `IIND*`
family write a non-negative integer **address token** into that slot instead.
`AIND` accepts a token, a frame handle or a heap handle; the ranges tell them
apart. The rules below are the contract the interpreter and the collector keep.

## A1. Representation

* A token is an `int` in `[0x10000000, 0x20000000)` (`AddressTable.Start` to
  `AddressTable.Limit`). Heap handles are allocated from 0 and frame handles
  from `0x20000000` (`FirstFrameHandle`), so the three kinds never collide.
* A token names one `(buffer, offset)` pair: a frame, module data, an array's
  storage, an ADT, an opaque or fd's field storage. The buffer is the same
  `byte[]` the Dis operand addressed; the token is not an object handle.
* While a token is live its value is unique. When a sweep proves a token is
  unreachable, its value goes on the free list and may be issued again; A3
  explains why reissuing it cannot be observed by Dis code.
* Tokens are not persisted across runs: the table is reset when a run starts.
  A token is only meaningful to the code and host calls of the run that made it.

## A2. When storage is reclaimed

An entry lives while its token value can be named by live Dis state. At a
collection the VM scans **every word**, not only descriptor pointer slots, of:

* every frame reachable from a non-Done Prog's frame chain (including the
  executing chain while a native calls `CollectGarbage`), and its saved MP;
* each non-Done Prog's module data, blocked sender value and blocked receiver
  buffer;
* every live heap object's Dis storage: arrays at their own extent (root or
  slice), ADTs, list head bytes, opaque and fd field storage, module-instance
  data and channel buffers. A blocked sender's value is the process's
  `PendingValue`, scanned from the process roots above, not from the channel.

The scan is conservative: any word whose value equals a token keeps that entry
alive, including a plain `int`, a `big`'s low word or a real's bytes that happen
to match. Retention can only be over-generous, never unsafe: a false positive
delays a reclaim by one collection, a false negative cannot happen because every
place a Dis instruction or native can write a word is scanned.

An entry whose token does not occur in that set is removed and its value goes on
the free list. The sweep runs at every `DisVm.CollectGarbage()`, and between
quanta when the table reaches its high-water mark, so a program that only
indexes (and never allocates) does not grow the table without bound. It runs
after the heap's mark/sweep and after dead frames are removed, so it sees
exactly the storage of that collection.

## A3. A stale address never resolves to another object

A token that is still present in a live word is **never** reclaimed, even when
the object that owns its buffer has been collected. It therefore always resolves
to the same buffer and offset it was created for. If the owner's handle is gone,
the buffer is an orphan and a store through the token lands in the orphan. It
cannot land in a new object: that would need the same token value while the
token is still live, which A2 rules out.

This is the property that keeps the VM safe against the Limbo compiler's stale
address bug (infernode `d99964657`): a `&a[i]` that outlives `a` can write only
into the old storage, never into whatever object took its handle.

Reissuing a reclaimed value is sound for the same reason. The only way a Dis
instruction obtains a token is by reading a word slot; a reclaimed value occurs
in no live word slot, so no future instruction can read it. Its value may be
handed to a later `LEA`/`INDX`, but the old reference was already gone. Dis code
therefore cannot observe the reuse, and the new entry cannot alias anything the
program can still name.

## A4. Use after reclaim

Normal Dis code cannot use a reclaimed token (A3). A value in the token range
that no entry currently owns raises the defined runtime fault
`stale address token` (`DisRuntimeException`) in `AIND`, and no store happens;
the native return-slot path reports `native call has no valid return address`.
That covers a value kept outside Dis memory (a host bug) and one whose entry
the sweep reclaimed. A token is run-scoped: a host must not carry one across a
`Run`, because the next run resets the table and may issue the same value for
its own storage. These faults are last-resort safety checks, not a normal way
for a program to end.

## A5. No counter overflow

* Allocation never passes `AddressTable.Limit`: `_next` is checked against the
  range and reused values come from the free list, so a token can never enter
  the frame-handle range, become negative, or wrap.
* The only exhaustion is **more than `AddressTable.SlotCount` tokens live at
  once** (268,435,456 by default, the size of the token range). Then
  `ILEA`/`INDX` raise the defined runtime fault `address table exhausted`. It is
  a VM resource fault, not an integer overflow, and it does not accumulate over
  the run: values proven unreachable are reused, so a long run that keeps few
  addresses live never reaches it.


## A6. What the tests check

* `Leak`: two million indexed stores and loads leave the table at its high-water
  mark, not two million entries, and the heap returns to its baseline.
* `Long run`: a 64-value token range survives 10,000 rounds of index, store and
  collect, with the table bounded and no fault; values swept in one round are
  reissued in the next.
* `Collector`: an array that was indexed but whose handle and token are gone is
  released by the CLR after a collection (`WeakReference` to its storage).
* `Aliasing`: an array is indexed, dropped and collected, a new array takes its
  handle, and a store through the stale token leaves the new array untouched
  (the store goes to the orphan).
* `Overflow`: a table with a two-value range faults on the third live address;
  every token it did issue is in range and below the frame-handle range.
* `Table units`: the range constants, free-list reissue, reset, a narrowed
  range, and the word scan's offset/length window (including a `big` whose low
  word matches, which is retained conservatively).
* Properties: random allocate/drop/sweep/resolve sequences keep one entry per
  live token and never resolve a swept token to a reused buffer; random
  `INDX`/store/collect programs match an array model.
