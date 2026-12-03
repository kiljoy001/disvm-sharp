using DisVM;

namespace DisVM.Tests;

/// <summary>
/// Branches inside WordLayout/WordSize get exercised in BOTH modes here.
/// End-to-end coverage (native args, frame layout, returns) comes from the
/// cat/echo capstones, which run in Bits32 and Bits64; this file covers the
/// smaller layout branches directly so a one-mode-only bug cannot hide.
/// </summary>
public class WordSizeBranchCoverageTests
{
    private static string FixtureRoot => Path.Combine(AppContext.BaseDirectory, "fixtures");

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void WordLayout_scalar_and_handle_accessors_roundtrip(WordSize wordSize)
    {
        var layout = new WordLayout(wordSize);
        int w = layout.WordBytes;
        Assert.Equal(wordSize == WordSize.Bits32 ? 4 : 8, w);

        var word = new byte[w];
        layout.WriteWord(word, 0, -1);
        Assert.Equal(-1, layout.ReadWord(word, 0));
        Assert.All(word, b => Assert.Equal(0xff, b)); // sign-extended across the slot

        var big = new byte[8];
        layout.WriteBig(big, 0, 1L << 40);
        Assert.Equal(1L << 40, layout.ReadBig(big, 0));

        var real = new byte[8];
        layout.WriteReal(real, 0, Math.PI);
        Assert.Equal(Math.PI, layout.ReadReal(real, 0));

        var bytes = new byte[2];
        layout.WriteByte(bytes, 1, 0xab);
        Assert.Equal(0xab, layout.ReadByte(bytes, 1));

        var handle = new byte[w];
        layout.WriteHandle(handle, 0, 123);
        Assert.Equal(123, layout.ReadHandle(handle, 0));
        layout.WriteHandle(handle, 0, -1);
        Assert.Equal(-1, layout.ReadHandle(handle, 0));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Typed_channel_element_size_and_queue_trace_follow_mode(WordSize wordSize)
    {
        int w = (int)wordSize / 8;
        var heap = new DisHeap(wordSize);
        var ptr = new DisTypeDescriptor
        {
            Id = 0, Size = w, PointerMap = new byte[] { 0x80 }, FileOffset = 0,
        };
        var channel = heap.NewChannel(ptr, 1);
        Assert.Equal(w, channel.ElementSize);

        var child = heap.NewString("queued");
        var value = new byte[w];
        heap.Layout.WriteHandle(value, 0, child.Handle);
        channel.Buffer.Add(value);

        heap.Collect(channel);
        Assert.True(heap.IsAlive(child));
    }

    [Theory]
    [InlineData(WordSize.Bits32, "purgatorio32")]
    [InlineData(WordSize.Bits64, "purgatorio64")]
    public void Module_data_string_initialisation_and_pointer_map_follow_mode(
        WordSize wordSize, string fixtures)
    {
        var module = DisModule.Load(Path.Combine(FixtureRoot, fixtures, "cat.dis"), wordSize);
        var vm = new DisVm(wordSize);
        var mp = vm.CreateModuleData(module);

        Assert.Equal(vm.Layout.WordBytes * 12, module.Types[0].Size);
        Assert.Equal(12, module.Types[0].Decode(vm.Layout).PointerOffsets.Count);
        var defs = module.DataRecords.First(r => r.Kind == 3);
        int handle = vm.Layout.ReadHandle(mp, defs.TargetOffset);
        var s = Assert.IsType<DisString>(vm.Heap.Resolve(handle));
        Assert.Equal(module.GetDataPayload(defs).ToArray(), s.Bytes);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Full_gc_keeps_values_reachable_from_frames_and_module_data(WordSize wordSize)
    {
        var b = new TestModuleBuilder(wordSize);
        int w = b.Word;
        int data = b.AddType(w, 0x80);       // MP0 string pointer
        int frame = b.AddFrameType(1, 0);    // local 0 is a pointer
        int local = b.LocalOffset(0);
        b.AddDefS("keep", 0);
        b.MovwMpToFp(0, local);
        b.Ret();

        var module = DisModule.Load(b.Build(0, frame, dataSize: w), wordSize);
        var vm = new DisVm(wordSize);
        var result = vm.Run(module);

        int frameHandle = vm.Layout.ReadHandle(result.EntryFrame.Data, local);
        int mpHandle = vm.Layout.ReadHandle(result.ModuleData, 0);
        Assert.IsType<DisString>(vm.Heap.Resolve(frameHandle));
        Assert.IsType<DisString>(vm.Heap.Resolve(mpHandle));

        vm.CollectGarbage();

        Assert.IsType<DisString>(vm.Heap.Resolve(frameHandle));
        Assert.IsType<DisString>(vm.Heap.Resolve(mpHandle));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Frame_register_area_scales_with_mode(WordSize wordSize)
    {
        var b = new TestModuleBuilder(wordSize);
        int w = b.Word;
        int data = b.AddWordType();
        int frame = b.AddFrameType(2);
        b.Ret();

        var module = DisModule.Load(b.Build(0, frame, dataSize: w), wordSize);
        var vm = new DisVm(wordSize);
        var result = vm.Run(module);

        Assert.Equal((5 + 2) * w, result.EntryFrame.Data.Length);
        Assert.Equal(7 * w, result.EntryFrame.Type.Size);
    }
}
