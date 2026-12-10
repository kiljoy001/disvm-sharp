using DisVM;
using FsCheck.Xunit;

namespace DisVM.Tests;

// docs/ADDRESSES.md A2/A3/A5: random allocate/drop/sweep/resolve sequences keep
// one entry per live token and never repoint a live or unswept stale token.
public class AddressTokenPropertyTests
{
    private static readonly WordSize[] WordSizes = [WordSize.Bits32, WordSize.Bits64];

    [Property(MaxTest = 200)]
    public bool A_sweep_keeps_only_live_values_and_never_repoints_them(int[] raw)
    {
        var table = new AddressTable();
        var storage = new byte[8][];
        for (int i = 0; i < storage.Length; i++)
            storage[i] = new byte[8];

        // The table's live set (what the program can still name), and tokens
        // dropped from it but not yet swept (the orphan case).
        var live = new Dictionary<int, (byte[] Buffer, int Offset)>();
        var orphans = new List<(int Token, byte[] Buffer, int Offset)>();

        int step = 0;
        foreach (int n in raw)
        {
            if (++step > 64) break;
            switch ((uint)n % 4)
            {
                case 0:
                case 1:
                {
                    if (live.Count >= storage.Length) break;
                    var buffer = storage[(uint)(n >> 3) % storage.Length];
                    int offset = (int)((uint)(n >> 7) % 8);
                    int token = table.Add(buffer, offset);
                    if (live.ContainsKey(token)) return false;
                    live[token] = (buffer, offset);
                    break;
                }
                case 2:
                {
                    if (live.Count == 0) break;
                    int at = live.Keys.ElementAt((int)((uint)(n >> 5) % live.Count));
                    var entry = live[at];
                    live.Remove(at);
                    orphans.Add((at, entry.Buffer, entry.Offset));
                    break;
                }
                default:
                {
                    // A sweep keeps exactly the live values.
                    table.Sweep(new HashSet<int>(live.Keys));
                    if (table.Count != live.Count) return false;
                    if (!table.Tokens.OrderBy(t => t).SequenceEqual(live.Keys.OrderBy(t => t)))
                        return false;
                    // A swept value resolves to nothing until it is reissued;
                    // an unswept orphan still resolves to its own storage.
                    foreach (var orphan in orphans)
                        if (table.TryResolve(orphan.Token, out _, out _)) return false;
                    orphans.Clear();
                    break;
                }
            }

            if (table.Count > table.SlotCount) return false;
            foreach (var (token, expected) in live)
                if (!table.TryResolve(token, out var buffer, out int offset) ||
                    !ReferenceEquals(buffer, expected.Buffer) || offset != expected.Offset)
                    return false;
            // A token dropped from the live set but not swept keeps its storage:
            // a store through it lands in the orphan, never somewhere new.
            foreach (var orphan in orphans)
                if (!table.TryResolve(orphan.Token, out var buffer, out int offset) ||
                    !ReferenceEquals(buffer, orphan.Buffer) || offset != orphan.Offset)
                    return false;
            foreach (int token in table.Tokens)
                if (token < table.FirstToken || token >= table.TokenLimit) return false;
        }
        return true;
    }

    [Property(MaxTest = 60)]
    public bool Random_index_store_collect_sequences_match_the_array_model(int[] raw)
    {
        foreach (var wordSize in WordSizes)
        {
            var ops = new List<(int Index, int Value)>();
            var model = new int[8];
            for (int i = 0; i + 1 < raw.Length && ops.Count < 16; i += 2)
            {
                int index = (int)((uint)raw[i] % 8);
                int value = (int)((uint)raw[i + 1] % 1000);
                ops.Add((index, value));
                model[index] = value;
            }

            var (vm, module, arrOffset) = BuildIndexProgram(wordSize, ops);
            var result = vm.Run(module, 100_000);
            if (result.ExitCode != 0) return false;
            if (!ArrayMatches(vm, result.EntryFrame.Data, arrOffset, model)) return false;
            foreach (int token in vm.Addresses.Tokens)
                if (token < AddressTable.Start || token >= AddressTable.Limit) return false;
        }
        return true;
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Fuzz_random_index_store_collect_sequences(WordSize wordSize)
    {
        // A fixed-seed deterministic fuzz: 100 programs of up to 32 writes, each
        // followed by a collection in a 24-value token range. It only passes if
        // swept values are reissued; before the fix the 24th write faults.
        var random = new Random(0x5EED);
        for (int caseNo = 0; caseNo < 100; caseNo++)
        {
            int n = random.Next(0, 33);
            var ops = new List<(int Index, int Value)>(n);
            var model = new int[8];
            for (int i = 0; i < n; i++)
            {
                int index = random.Next(8);
                int value = random.Next(1000);
                ops.Add((index, value));
                model[index] = value;
            }

            var (vm, module, arrOffset) = BuildIndexProgram(wordSize, ops);
            vm.SetAddressTokenRange(AddressTable.Start, AddressTable.Start + 24);
            var result = vm.Run(module, 100_000);

            Assert.Equal(0, result.ExitCode);
            Assert.True(ArrayMatches(vm, result.EntryFrame.Data, arrOffset, model),
                $"case {caseNo}: array does not match the model");
            Assert.InRange(vm.Addresses.Count, 0, 24);
        }
    }

    private static bool ArrayMatches(DisVm vm, byte[] frameData, int arrOffset, int[] model)
    {
        int handle = vm.Layout.ReadHandle(frameData, arrOffset);
        if (vm.Heap.Resolve(handle) is not DisArray array) return false;
        for (int i = 0; i < model.Length; i++)
            if (vm.Heap.GetArrayWord(array, i, 0) != model[i]) return false;
        return true;
    }

    // MP0 "Probe", one word-element array in a pointer local, one native frame.
    // Every write takes a fresh INDW token, stores through it, then collects.
    private static (DisVm Vm, DisModule Module, int ArrayOffset) BuildIndexProgram(
        WordSize wordSize, IReadOnlyList<(int Index, int Value)> ops)
    {
        var b = new TestModuleBuilder(wordSize);
        b.AddType(2 * b.Word, 0xc0);             // module data: name + spare
        int elem = b.AddWordType();
        int frame = b.AddFrameType(6, 5, 6, 7);  // mod, callee frame, array
        b.AddDefS("Probe", 0);
        int group = b.AddLinkage("collect");

        int mod = b.LocalOffset(0), callee = b.LocalOffset(1), arr = b.LocalOffset(2),
            idx = b.LocalOffset(3), addr = b.LocalOffset(4), val = b.LocalOffset(5);

        b.Iload(0, group, mod);
        b.Mframe(mod, 0, callee);
        b.Newa(elem, 8, arr);
        foreach (var (index, value) in ops)
        {
            b.MovwImm(index, idx);
            b.Indw(addr, arr, idx);
            b.MovwImm(value, val);
            b.MovwFpToIndirect(val, addr, 0);
            b.Mcall(callee, 0, mod);
        }
        b.Ret();

        var vm = new DisVm(wordSize);
        vm.RegisterNativeModule(new DisNativeModule("Probe")
            .Export("collect", (v, _) => v.CollectGarbage()));
        return (vm, DisModule.Load(b.Build(0, frame, dataSize: 2 * b.Word), wordSize), arr);
    }
}
