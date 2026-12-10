using System.Runtime.CompilerServices;
using DisVM;

namespace DisVM.Tests;

// docs/ADDRESSES.md: the word slots LEA/INDX write must be reclaimed, must not
// pin storage the Dis collector freed, must never alias a new object, and must
// never leave the token range.
public class AddressTokenTests
{
    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Two_million_indexed_stores_leave_the_table_bounded(WordSize wordSize)
    {
        const int Stores = 2_000_000;
        var b = new TestModuleBuilder(wordSize);
        int elem = b.AddWordType();
        int frame = b.AddFrameType(5, 5);        // local arr is a ref
        int arr = b.LocalOffset(0), addr = b.LocalOffset(1), idx = b.LocalOffset(2), counter = b.LocalOffset(3);

        b.Newa(elem, 8, arr);                    // 0: one array, no further allocation
        b.MovwImm(3, idx);                       // 1
        b.MovwImm(Stores, counter);              // 2
        b.Indw(addr, arr, idx);                  // 3: token into arr[3]
        b.MovwImmToIndirect(1, addr, 0);         // 4: arr[3] = 1
        b.SubwImm(counter, 1, counter);          // 5
        b.BgtwImm(0, counter, 3);                // 6
        b.Ret();                                 // 7

        var vm = new DisVm(wordSize);
        var result = vm.Run(DisModule.Load(b.Build(0, frame), wordSize), 12_000_000);

        // The table is swept between quanta: at most one high-water interval of
        // tokens is outstanding, not one per store.
        Assert.InRange(vm.Addresses.Count, 0, 70_000);
        Assert.All(vm.Addresses.Tokens, t => Assert.InRange(t, AddressTable.Start, AddressTable.Limit - 1));

        // Drop the last array handle and the last token, then collect: the heap
        // is back to its baseline.
        vm.Layout.WriteHandle(result.EntryFrame.Data, arr, -1);
        vm.Layout.WriteWord(result.EntryFrame.Data, addr, 0);
        vm.CollectGarbage();
        Assert.Equal(0, vm.Heap.LiveCount);
        Assert.Empty(vm.Addresses.Tokens);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void An_indexed_array_is_released_after_collection(WordSize wordSize)
    {
        var b = new TestModuleBuilder(wordSize);
        int elem = b.AddWordType();
        int frame = b.AddFrameType(3);
        int arr = b.LocalOffset(0), idx = b.LocalOffset(1), addr = b.LocalOffset(2);

        b.Newa(elem, 8, arr);                    // 0
        b.MovwImm(3, idx);                       // 1
        b.Indw(addr, arr, idx);                  // 2: the array is indexed
        b.Ret();                                 // 3

        var vm = new DisVm(wordSize);
        var result = vm.Run(DisModule.Load(b.Build(0, frame), wordSize));

        // Take the weak reference, then drop both the array handle and the token.
        var storage = CaptureArrayStorage(vm, result.EntryFrame.Data, arr);
        vm.Layout.WriteHandle(result.EntryFrame.Data, arr, -1);
        vm.Layout.WriteWord(result.EntryFrame.Data, addr, 0);

        vm.CollectGarbage();
        ReleaseCLR();

        Assert.False(storage.IsAlive, "the address table still pins the indexed array's storage");
        Assert.Equal(0, vm.Heap.LiveCount);
        Assert.Empty(vm.Addresses.Tokens);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void A_stale_token_writes_to_the_orphan_not_a_new_array(WordSize wordSize)
    {
        var b = new TestModuleBuilder(wordSize);
        b.AddType(2 * b.Word, 0xc0);             // module data: name + spare
        int elem = b.AddWordType();
        int frame = b.AddFrameType(8, 5, 6, 5 + 2, 5 + 5); // mod, callee frame, a, a2
        b.AddDefS("Probe", 0);
        int group = b.AddLinkage("collect");

        int mod = b.LocalOffset(0), callee = b.LocalOffset(1), a = b.LocalOffset(2),
            idx = b.LocalOffset(3), addr = b.LocalOffset(4), a2 = b.LocalOffset(5),
            addr2 = b.LocalOffset(6), got = b.LocalOffset(7);

        b.Iload(0, group, mod);                  // 0
        b.Mframe(mod, 0, callee);                // 1
        b.Newa(elem, 8, a);                      // 2
        b.MovwImm(3, idx);                       // 3
        b.Indw(addr, a, idx);                    // 4: addr = &a[3]
        b.MovwImm(-1, a);                        // 5: drop a
        b.Mcall(callee, 0, mod);                 // 6: collect; a is freed, addr is stale
        b.Newa(elem, 8, a2);                     // 7: a new array takes a's handle
        b.Indw(addr2, a2, idx);                  // 8
        b.MovwImmToIndirect(7, addr2, 0);        // 9: a2[3] = 7
        b.MovwImmToIndirect(99, addr, 0);        // 10: *addr = 99, into the orphan only
        b.MovwIndirectToFp(addr2, 0, got);       // 11: got = a2[3]
        b.Ret();                                 // 12

        var vm = new DisVm(wordSize);
        vm.RegisterNativeModule(new DisNativeModule("Probe")
            .Export("collect", (v, _) => v.CollectGarbage()));
        var result = vm.Run(DisModule.Load(b.Build(0, frame, dataSize: 2 * b.Word), wordSize));

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(7, vm.Layout.ReadWord(result.EntryFrame.Data, got));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void A_full_token_range_faults_instead_of_wrapping(WordSize wordSize)
    {
        var b = new TestModuleBuilder(wordSize);
        int elem = b.AddWordType();
        int frame = b.AddFrameType(7);
        int arr = b.LocalOffset(0), idx = b.LocalOffset(1);
        int t0 = b.LocalOffset(2), t1 = b.LocalOffset(3), t2 = b.LocalOffset(4);

        b.Newa(elem, 4, arr);                    // 0
        b.MovwImm(0, idx);                       // 1
        b.Indw(t0, arr, idx);                    // 2: three live tokens
        b.Indw(t1, arr, idx);                    // 3
        b.Indw(t2, arr, idx);                    // 4
        b.Ret();                                 // 5

        var vm = new DisVm(wordSize);
        int start = AddressTable.Start;
        int limit = start + 2; // room for two live addresses
        vm.SetAddressTokenRange(start, limit);

        var ex = Assert.Throws<DisRuntimeException>(
            () => vm.Run(DisModule.Load(b.Build(0, frame), wordSize)));
        Assert.Contains("address table exhausted", ex.Message, StringComparison.Ordinal);
        Assert.All(vm.Addresses.Tokens, t => Assert.InRange(t, start, limit - 1));
        Assert.True(vm.Addresses.NextSlot <= vm.Addresses.SlotCount);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void A_small_range_survives_more_addresses_than_its_capacity(WordSize wordSize)
    {
        const int Rounds = 10_000;
        var b = new TestModuleBuilder(wordSize);
        b.AddType(2 * b.Word, 0xc0);             // module data: name + spare
        int elem = b.AddWordType();
        int frame = b.AddFrameType(7, 5, 6, 5 + 2); // mod, callee frame, arr
        b.AddDefS("Probe", 0);
        int group = b.AddLinkage("collect");

        int mod = b.LocalOffset(0), callee = b.LocalOffset(1), arr = b.LocalOffset(2),
            idx = b.LocalOffset(3), addr = b.LocalOffset(4), counter = b.LocalOffset(5);

        b.Iload(0, group, mod);                  // 0
        b.Mframe(mod, 0, callee);                // 1
        b.Newa(elem, 8, arr);                    // 2
        b.MovwImm(3, idx);                       // 3
        b.MovwImm(Rounds, counter);              // 4
        b.Indw(addr, arr, idx);                  // 5: loop: a fresh token each round
        b.MovwImmToIndirect(1, addr, 0);         // 6: arr[3] = 1
        b.Mcall(callee, 0, mod);                 // 7: collect, sweeping last round's token
        b.SubwImm(counter, 1, counter);          // 8
        b.BgtwImm(0, counter, 5);                // 9
        b.Ret();                                 // 10

        var vm = new DisVm(wordSize);
        vm.SetAddressTokenRange(AddressTable.Start, AddressTable.Start + 64);
        vm.RegisterNativeModule(new DisNativeModule("Probe")
            .Export("collect", (v, _) => v.CollectGarbage()));
        var result = vm.Run(DisModule.Load(b.Build(0, frame, dataSize: 2 * b.Word), wordSize), 200_000);

        Assert.Equal(0, result.ExitCode);
        Assert.InRange(vm.Addresses.Count, 1, 64); // only the token still in `addr`
        Assert.All(vm.Addresses.Tokens,
            t => Assert.InRange(t, AddressTable.Start, AddressTable.Start + 63));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void A_token_range_value_no_entry_owns_is_a_defined_fault(WordSize wordSize)
    {
        var b = new TestModuleBuilder(wordSize);
        int frame = b.AddFrameType(2);
        int addr = b.LocalOffset(0), got = b.LocalOffset(1);

        b.MovwImm(AddressTable.Start, addr);     // never issued by this table
        b.MovwIndirectToFp(addr, 0, got);        // dereference it
        b.Ret();

        var vm = new DisVm(wordSize);
        var ex = Assert.Throws<DisRuntimeException>(
            () => vm.Run(DisModule.Load(b.Build(0, frame), wordSize)));
        Assert.Contains("stale address token", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void A_token_held_only_in_a_heap_ref_survives_collection(WordSize wordSize)
    {
        var b = new TestModuleBuilder(wordSize);
        b.AddType(2 * b.Word, 0x40);             // module data: token word + name
        int elem = b.AddWordType();
        int frame = b.AddFrameType(8, 5, 6, 7, 10); // mod, callee, a, holder
        b.AddDefS("Probe", b.Word);
        int group = b.AddLinkage("collect");

        int mod = b.LocalOffset(0), callee = b.LocalOffset(1), a = b.LocalOffset(2),
            idx = b.LocalOffset(3), addr = b.LocalOffset(4), holder = b.LocalOffset(5),
            tmp = b.LocalOffset(6), got = b.LocalOffset(7);

        b.Iload(b.Word, group, mod);             // 0
        b.Mframe(mod, 0, callee);                // 1
        b.Newa(elem, 4, a);                      // 2
        b.Newa(elem, 4, holder);                 // 3
        b.MovwImm(0, idx);                       // 4
        b.Indw(addr, a, idx);                    // 5: token into a[0]
        b.Indw(tmp, holder, idx);                // 6
        b.MovwFpToIndirect(addr, tmp, 0);        // 7: holder[0] = token
        b.MovwImm(0, addr);                      // 8: the token now lives only in the heap
        b.Mcall(callee, 0, mod);                 // 9: collect
        b.Indw(tmp, holder, idx);                // 10
        b.MovwIndirectToFp(tmp, 0, addr);        // 11: recover the token
        b.MovwImmToIndirect(42, addr, 0);        // 12: a[0] = 42 through it
        b.Indw(tmp, a, idx);                     // 13
        b.MovwIndirectToFp(tmp, 0, got);         // 14
        b.Ret();                                 // 15

        var vm = new DisVm(wordSize);
        vm.RegisterNativeModule(new DisNativeModule("Probe")
            .Export("collect", (v, _) => v.CollectGarbage()));
        var result = vm.Run(DisModule.Load(b.Build(0, frame, dataSize: 2 * b.Word), wordSize));

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(42, vm.Layout.ReadWord(result.EntryFrame.Data, got));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void A_token_held_only_in_module_data_survives_collection(WordSize wordSize)
    {
        var b = new TestModuleBuilder(wordSize);
        b.AddType(2 * b.Word, 0x40);             // module data: token word + name
        int elem = b.AddWordType();
        int frame = b.AddFrameType(8, 5, 6, 7);  // mod, callee, a
        b.AddDefS("Probe", b.Word);
        int group = b.AddLinkage("collect");

        int mod = b.LocalOffset(0), callee = b.LocalOffset(1), a = b.LocalOffset(2),
            idx = b.LocalOffset(3), addr = b.LocalOffset(4), tmp = b.LocalOffset(5),
            got = b.LocalOffset(6);

        b.Iload(b.Word, group, mod);             // 0
        b.Mframe(mod, 0, callee);                // 1
        b.Newa(elem, 4, a);                      // 2
        b.MovwImm(0, idx);                       // 3
        b.Indw(addr, a, idx);                    // 4: token into a[0]
        b.MovwFpToMp(addr, 0);                   // 5: token now lives only in module data
        b.MovwImm(0, addr);                      // 6
        b.Mcall(callee, 0, mod);                 // 7: collect
        b.MovwMpToFp(0, addr);                   // 8: recover the token
        b.MovwImmToIndirect(42, addr, 0);        // 9: a[0] = 42
        b.Indw(tmp, a, idx);                     // 10
        b.MovwIndirectToFp(tmp, 0, got);         // 11
        b.Ret();                                 // 12

        var vm = new DisVm(wordSize);
        vm.RegisterNativeModule(new DisNativeModule("Probe")
            .Export("collect", (v, _) => v.CollectGarbage()));
        var result = vm.Run(DisModule.Load(b.Build(0, frame, dataSize: 2 * b.Word), wordSize));

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(42, vm.Layout.ReadWord(result.EntryFrame.Data, got));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CaptureArrayStorage(DisVm vm, byte[] frameData, int slotOffset)
    {
        var array = (DisArray)vm.Heap.Resolve(vm.Layout.ReadHandle(frameData, slotOffset))!;
        return new WeakReference(array.Data);
    }

    private static void ReleaseCLR()
    {
        for (int i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }
}
