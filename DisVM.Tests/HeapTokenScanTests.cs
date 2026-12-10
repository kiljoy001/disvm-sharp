using DisVM;

namespace DisVM.Tests;

// docs/ADDRESSES.md A2: the sweep scans every kind of object that can hold a
// word, not only arrays. A token stored in any of them must keep its entry.
public class HeapTokenScanTests
{
    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Gather_finds_a_token_in_every_kind_of_object(WordSize wordSize)
    {
        var heap = new DisHeap(wordSize);
        int w = heap.Layout.WordBytes;
        var wordType = new DisTypeDescriptor
        {
            Id = 0, Size = w, PointerMap = Array.Empty<byte>(), FileOffset = 0,
        };
        var byteType = new DisTypeDescriptor
        {
            Id = 1, Size = 1, PointerMap = Array.Empty<byte>(), FileOffset = 0,
        };

        int token = AddressTable.Start;
        var expected = new HashSet<int>();

        var adt = heap.AllocateAdt(wordType);
        heap.Layout.WriteWord(adt.Data, 0, token + 0);
        expected.Add(token + 0);

        var array = heap.AllocateArray(wordType, 1);
        heap.SetArrayWord(array, 0, 0, token + 1);
        expected.Add(token + 1);

        var head = new byte[w];
        heap.Layout.WriteWord(head, 0, token + 2);
        heap.ConsRaw(head, wordType, null);
        expected.Add(token + 2);

        var opaque = heap.NewOpaque(new object(), w);
        heap.Layout.WriteWord(opaque.Data, 0, token + 3);
        expected.Add(token + 3);

        var fd = heap.NewFd(0, readable: true, writable: true);
        heap.Layout.WriteWord(fd.Data, 0, token + 4);
        expected.Add(token + 4);

        var module = TestModule(wordSize);
        var instance = new ModuleInstance(module, new byte[w], Array.Empty<ModuleLink>());
        heap.Layout.WriteWord(instance.Mp, 0, token + 5);
        heap.NewModuleRef("M", instance);
        expected.Add(token + 5);

        var channel = heap.NewChannel(wordType, 1);
        var buffered = new byte[w];
        heap.Layout.WriteWord(buffered, 0, token + 6);
        channel.Buffer.Add(buffered);
        expected.Add(token + 6);

        var blocked = new DisProcess(0, module, Array.Empty<byte>(),
            new DisFrame(0x20000000, module.GetType(0)!, new byte[module.GetType(0)!.Size], module), 0)
        {
            PendingValue = new byte[w],
        };
        heap.Layout.WriteWord(blocked.PendingValue, 0, token + 7);
        channel.SendQueue.Enqueue(blocked);
        expected.Add(token + 7);

        var live = new HashSet<int>();
        heap.GatherTokenWords(live);

        Assert.Superset(expected, live);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Gather_does_not_read_a_byte_array_as_words(WordSize wordSize)
    {
        var heap = new DisHeap(wordSize);
        var byteType = new DisTypeDescriptor
        {
            Id = 0, Size = 1, PointerMap = Array.Empty<byte>(), FileOffset = 0,
        };
        var bytes = heap.AllocateArray(byteType, 8);
        // The four bytes at offset 0 are a token in little-endian order, but a
        // byte array cannot hold a word store and the scan must not invent one.
        int token = AddressTable.Start;
        for (int i = 0; i < 4; i++)
            bytes.Data[i] = (byte)(token >> (8 * i));

        var live = new HashSet<int>();
        heap.GatherTokenWords(live);

        Assert.DoesNotContain(token, live);
    }

    private static DisModule TestModule(WordSize wordSize)
    {
        var b = new TestModuleBuilder(wordSize);
        int frame = b.AddFrameType(0);
        return DisModule.Load(b.Build(0, frame), wordSize);
    }
}
