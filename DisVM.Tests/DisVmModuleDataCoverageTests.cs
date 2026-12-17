using DisVM;

namespace DisVM.Tests;

public sealed class DisVmModuleDataCoverageTests
{
    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Multi_value_data_records_write_each_slot(WordSize ws)
    {
        int w = (int)ws / 8;
        var b = new TestModuleBuilder(ws);
        b.AddType(64);
        b.AddDefWValues(new[] { 0x11223344, 0x55667788 }, 0);
        b.AddDefLValues(new[] { 0x1122334455667788L, -3L }, 16);
        b.AddDefFValues(new[] { 1.5, -2.25 }, 32);
        var m = DisModule.Load(b.Build(0, -1, 64), ws);
        var vm = new DisVm(ws);
        var mp = vm.CreateModuleData(m);
        Assert.Equal(0x11223344, vm.Layout.ReadWord(mp, 0));
        Assert.Equal(0x55667788, vm.Layout.ReadWord(mp, w));
        Assert.Equal(0x1122334455667788L, vm.Layout.ReadBig(mp, 16));
        Assert.Equal(-3L, vm.Layout.ReadBig(mp, 24));
        Assert.Equal(1.5, vm.Layout.ReadReal(mp, 32));
        Assert.Equal(-2.25, vm.Layout.ReadReal(mp, 40));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Data_record_bounds_and_descriptor_errors(WordSize ws)
    {
        int w = (int)ws / 8;
        foreach (Action<TestModuleBuilder> bad in new Action<TestModuleBuilder>[]
        {
            x => x.AddDefW(1, 100),
            x => x.AddDefL(1, 100),
            x => x.AddDefF(1, 100),
            x => x.AddDefA(1, 1, 100),
        })
        {
            var b = new TestModuleBuilder(ws);
            b.AddType(32);
            b.AddType(w);
            bad(b);
            var m = DisModule.Load(b.Build(0, -1, 32), ws);
            var ex = Assert.Throws<DisFormatException>(() => new DisVm(ws).CreateModuleData(m));
            Assert.Equal("module data initialiser out of range", ex.Message);
        }

        // DEFA unknown type.
        var ub = new TestModuleBuilder(ws);
        ub.AddType(w, 0x80);
        ub.AddDefA(99, 1, 0);
        var um = DisModule.Load(ub.Build(0, -1, w), ws);
        var uex = Assert.Throws<DisFormatException>(() => new DisVm(ws).CreateModuleData(um));
        Assert.Equal("DEFA unknown type 99", uex.Message);

        // DIND on a non-array.
        var sb = new TestModuleBuilder(ws);
        sb.AddType(w, 0x80);
        sb.AddDefS("x", 0);
        sb.AddDefDind(0);
        var sm = DisModule.Load(sb.Build(0, -1, w), ws);
        var sex = Assert.Throws<DisFormatException>(() => new DisVm(ws).CreateModuleData(sm));
        Assert.Equal("DIND does not reference an array", sex.Message);

        // DAPOP with empty stack.
        var eb = new TestModuleBuilder(ws);
        eb.AddType(w);
        eb.AddDefDapop();
        var em = DisModule.Load(eb.Build(0, -1, w), ws);
        var eex = Assert.Throws<DisFormatException>(() => new DisVm(ws).CreateModuleData(em));
        Assert.Equal("DAPOP with empty address stack", eex.Message);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Defa_writes_nonzero_handle_and_dind_dapop_targets_array(WordSize ws)
    {
        int w = (int)ws / 8;
        var b = new TestModuleBuilder(ws);
        b.AddType(3 * w, 0xC0); // slots 0 and 1 are pointers
        int wordType = b.AddType(w);
        b.AddDefS("s", 0);
        b.AddDefA(wordType, 2, w);
        // Write 0x1234 into MP slot 2, and into array element 1 through DIND/DAPOP.
        b.AddDefW(0x1234, 2 * w);
        b.AddDefDind(1, w);
        b.AddDefW(0x5678, 0);
        b.AddDefDapop();
        b.AddDefW(0x9abc, 2 * w); // after DAPOP this targets MP again
        var m = DisModule.Load(b.Build(0, -1, 3 * w), ws);
        var vm = new DisVm(ws);
        var mp = vm.CreateModuleData(m);
        int strHandle = vm.Layout.ReadHandle(mp, 0);
        Assert.Equal(0, strHandle);
        int arrHandle = vm.Layout.ReadHandle(mp, w);
        Assert.True(arrHandle > 0);
        var arr = Assert.IsType<DisArray>(vm.Heap.Resolve(arrHandle));
        Assert.Equal(2, arr.Length);
        Assert.Equal(0x5678, vm.Layout.ReadWord(arr.Data, w));
        Assert.Equal(0x9abc, vm.Layout.ReadWord(mp, 2 * w));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Allocate_frame_too_small_error_and_invalid_native_return_token(WordSize ws)
    {
        var b = new TestModuleBuilder(ws);
        int smallType = b.AddType(4 * (int)ws / 8, 0);
        b.Ret();
        var m = DisModule.Load(b.Build(0, smallType), ws);
        var ex = Assert.Throws<DisRuntimeException>(() => new DisVm(ws).Run(m));
        Assert.Equal($"frame type {smallType} is smaller than the register area", ex.Message);

        var outWriter = new StringWriter();
        var n = new NativeInvoker(SysNative.Create(outWriter, Path.GetTempPath(), new MemoryStream()), ws, outWriter);
        n.Vm.Layout.WriteWord(n.Frame.Data, 4 * n.Vm.Layout.WordBytes, 12345);
        n.String(0, "x");
        var nex = Assert.Throws<DisRuntimeException>(() => n.Invoke("sprint"));
        Assert.Equal("native call has no valid return address", nex.Message);
    }
}
