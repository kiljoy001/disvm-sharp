using System.Collections;
using System.Reflection;
using DisVM;

namespace DisVM.Tests;

public sealed class DisVmCoverageGapTests
{
    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Constructor_output_and_last_error_defaults(WordSize ws)
    {
        var vm = new DisVm(ws);
        Assert.Same(TextWriter.Null, vm.Output);
        Assert.Equal("error", vm.LastError);
        var writer = new StringWriter();
        var withWriter = new DisVm(ws, writer);
        Assert.Same(writer, withWriter.Output);
        withWriter.LastError = "boom";
        Assert.Equal("boom", withWriter.LastError);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Entry_frame_small_with_empty_args_runs(WordSize ws)
    {
        int w = (int)ws / 8;
        var b = new TestModuleBuilder(ws);
        int f = b.AddFrameType(4); // 9 words, enough for the register area but not args
        b.Ret();
        var m = DisModule.Load(b.Build(0, f), ws);
        var r = new DisVm(ws).Run(m, 1000, []);
        Assert.Equal(0, r.ExitCode);
        var ex = Assert.Throws<DisRuntimeException>(() =>
            new DisVm(ws).Run(m, 1000, ["prog"]));
        Assert.StartsWith($"entry frame {9 * w} bytes is too small", ex.Message);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Jump_to_exact_instruction_count_errors(WordSize ws)
    {
        var b = new TestModuleBuilder(ws);
        int f = b.AddFrameType(2);
        b.Jmp(1);
        var m = DisModule.Load(b.Build(0, f), ws);
        var ex = Assert.Throws<DisRuntimeException>(() => new DisVm(ws).Run(m));
        Assert.Equal("pc 1 outside module code", ex.Message);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Multi_value_data_records_out_of_range_throw_format_error(WordSize ws)
    {
        int w = (int)ws / 8;
        {
            var b = new TestModuleBuilder(ws);
            b.AddType(2 * w, 0xC0);
            b.AddDefWValues([1, 2], w);
            var m = DisModule.Load(b.Build(0, -1, 2 * w), ws);
            var ex = Assert.Throws<DisFormatException>(() => new DisVm(ws).CreateModuleData(m));
            Assert.Equal("module data initialiser out of range", ex.Message);
        }
        foreach (bool isLong in new[] { true, false })
        {
            var b = new TestModuleBuilder(ws);
            b.AddType(8);
            if (isLong) b.AddDefLValues([1L, 2L], 0);
            else b.AddDefFValues([1.0, 2.0], 0);
            var m = DisModule.Load(b.Build(0, -1, 8), ws);
            var ex = Assert.Throws<DisFormatException>(() => new DisVm(ws).CreateModuleData(m));
            Assert.Equal("module data initialiser out of range", ex.Message);
        }
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Copy_value_rejects_negative_offset_and_size(WordSize ws)
    {
        var vm = new DisVm(ws);
        var addrType = typeof(DisVm).GetNestedType("Addr", BindingFlags.NonPublic)!;
        var copy = typeof(DisVm).GetMethod("CopyValue", BindingFlags.Static | BindingFlags.NonPublic)!;
        object Addr(byte[] buf, int off) => Activator.CreateInstance(addrType, buf, off)!;
        foreach (var (off, size) in new[] { (-1, 2), (0, -1), (2, 1) })
        {
            var tie = Assert.Throws<TargetInvocationException>(() =>
                copy.Invoke(null, [Addr(new byte[2], off), size]));
            var ex = Assert.IsType<DisRuntimeException>(tie.InnerException);
            Assert.Equal("channel value out of range", ex.Message);
        }
        var ok = (byte[])copy.Invoke(null, [Addr(new byte[] { 1, 2, 3, 4 }, 1), 2])!;
        Assert.Equal(new byte[] { 2, 3 }, ok);
    }
}

public sealed class DisVmGcCoverageGapTests
{
    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Gc_triggers_at_exact_4096_frames(WordSize ws)
    {
        int w = (int)ws / 8;
        var b = new TestModuleBuilder(ws);
        b.AddType(w, 0x80);
        b.AddDefS("Host", 0);
        int entry = b.AddFrameType(4);
        int childType = b.AddFrameType(1);
        int group = b.AddLinkage("fill");
        int E(int i) => b.LocalOffset(i);
        b.Iload(0, group, E(0));
        b.Mframe(E(0), 0, E(1));
        b.Mcall(E(1), 0, E(0));
        b.Ret();
        var module = DisModule.Load(b.Build(0, entry, w), ws);
        var host = new DisNativeModule("Host").Export("fill", (vm, frame) =>
        {
            var frames = (IDictionary)typeof(DisVm).GetField("_frames",
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(vm)!;
            var dt = module.GetType(childType)!;
            int need = 4096 - frames.Count;
            for (int i = 0; i < need; i++)
            {
                int h = 0x30000000 + i;
                frames[h] = new DisFrame(h, dt, new byte[dt.Size], module);
            }
        });
        var vm = new DisVm(ws);
        vm.RegisterNativeModule(host);
        typeof(DisVm).GetField("_nextGcLive", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(vm, int.MaxValue);
        var r = vm.Run(module, 100000, []);
        Assert.Equal(0, r.ExitCode);
        Assert.True(vm.Heap.CollectionCount >= 1);
        Assert.True(r.Frames.Count < 10);
        Assert.True(r.Frames.ContainsKey(r.EntryFrame.Handle));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Gc_scans_frame_slots_marks_raw_roots_and_breaks_on_missing_caller(WordSize ws)
    {
        int w = (int)ws / 8;
        var b = new TestModuleBuilder(ws);
        b.AddFrameType(1);
        b.Ret();
        var module = DisModule.Load(b.Build(0, 0), ws);
        var vm = new DisVm(ws);
        var heap = vm.Heap;
        var mainStr = heap.NewString("main");
        var childStr = heap.NewString("child");
        var deadStr = heap.NewString("dead");
        var map = new byte[] { 0x04 }; // slot 5 is a pointer slot
        var mainType = new DisTypeDescriptor { Id = -1, Size = 7 * w, PointerMap = map, FileOffset = 0 };
        var childType = new DisTypeDescriptor { Id = -1, Size = 6 * w, PointerMap = map, FileOffset = 0 };
        var mainFrame = new DisFrame(0x20000000, mainType, new byte[7 * w], module);
        var childFrame = new DisFrame(0x30000000, childType, new byte[6 * w], module);
        var deadFrame = new DisFrame(0x30000001, childType, new byte[6 * w], module);
        vm.Layout.WriteHandle(mainFrame.Data, 5 * w, mainStr.Handle);
        vm.Layout.WriteHandle(mainFrame.Data, 6 * w, childFrame.Handle);
        vm.Layout.WriteHandle(childFrame.Data, 5 * w, childStr.Handle);
        vm.Layout.WriteHandle(deadFrame.Data, 5 * w, deadStr.Handle);
        mainFrame.SavedFp = 0x30000099; // positive but not present in _frames
        var process = new DisProcess(0, module, Array.Empty<byte>(), mainFrame, 0)
        { State = ProcessState.Running };
        var processes = (IList)typeof(DisVm).GetField("_processes",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(vm)!;
        processes.Add(process);
        var frames = (IDictionary)typeof(DisVm).GetField("_frames",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(vm)!;
        frames[mainFrame.Handle] = mainFrame;
        frames[childFrame.Handle] = childFrame;
        frames[deadFrame.Handle] = deadFrame;

        vm.CollectGarbage();

        Assert.True(heap.IsAlive(mainStr));
        Assert.True(heap.IsAlive(childStr));
        Assert.False(heap.IsAlive(deadStr));
        Assert.True(frames.Contains(mainFrame.Handle));
        Assert.True(frames.Contains(childFrame.Handle));
        Assert.False(frames.Contains(deadFrame.Handle));
    }
}
