using System.Reflection;
using DisVM;

namespace DisVM.Tests;

public sealed class DisVmIndirectCoverageTests
{
    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Lea_invalid_address_and_indirect_variants(WordSize ws)
    {
        var vm = new DisVm(ws);
        int w = (int)ws / 8;
        var addrType = typeof(DisVm).GetNestedType("Addr", BindingFlags.NonPublic)!;
        var encode = typeof(DisVm).GetMethod("EncodeAddress", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var indirect = typeof(DisVm).GetMethod("Indirect", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var invalid = Activator.CreateInstance(addrType)!;
        var tie = Assert.Throws<TargetInvocationException>(() => encode.Invoke(vm, [invalid]));
        var iex = Assert.IsType<DisRuntimeException>(tie.InnerException);
        Assert.Equal("LEA of an invalid address", iex.Message);

        // Encoded address plus displacement.
        var buffer = new byte[4 * w];
        int token = (int)encode.Invoke(vm, [Activator.CreateInstance(addrType, buffer, 2 * w)!])!;
        var slot = new byte[w];
        vm.Layout.WriteHandle(slot, 0, token);
        var addr = indirect.Invoke(vm, [slot, 0, w])!;
        Assert.Same(buffer, addrType.GetProperty("Buffer")!.GetValue(addr));
        Assert.Equal(3 * w, (int)addrType.GetProperty("Offset")!.GetValue(addr)!);

        // Nonempty opaque storage is addressable; empty opaque falls through to the type error.
        var nonEmpty = vm.Heap.NewOpaque("x", 2 * w);
        vm.Layout.WriteHandle(slot, 0, nonEmpty.Handle);
        var opaqueAddr = indirect.Invoke(vm, [slot, 0, w])!;
        Assert.Same(nonEmpty.Data, addrType.GetProperty("Buffer")!.GetValue(opaqueAddr));
        Assert.Equal(w, (int)addrType.GetProperty("Offset")!.GetValue(opaqueAddr)!);

        var empty = vm.Heap.NewOpaque("y", 0);
        vm.Layout.WriteHandle(slot, 0, empty.Handle);
        var etie = Assert.Throws<TargetInvocationException>(() => indirect.Invoke(vm, [slot, 0, 0]));
        var eex = Assert.IsType<DisRuntimeException>(etie.InnerException);
        Assert.Equal("indirect addressing requires array/adt (got DisOpaque at pc -1)", eex.Message);

        // Stale positive handle error.
        vm.Layout.WriteHandle(slot, 0, 999);
        var stie = Assert.Throws<TargetInvocationException>(() => indirect.Invoke(vm, [slot, 0, 0]));
        var sex = Assert.IsType<DisRuntimeException>(stie.InnerException);
        Assert.Equal("stale heap handle 999", sex.Message);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void IMFRAME_non_module_operand_and_NEWA_unknown_type_errors(WordSize ws)
    {
        var b = new TestModuleBuilder(ws);
        int w = b.Word;
        b.AddType(w, 0x80);
        int f = b.AddFrameType(4);
        int O(int i) => b.LocalOffset(i);
        b.MovwImm(-1, O(0));
        b.Emit(Opcode.IMFRAME, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 0, O(0), O(1));
        b.Ret();
        var ex = Assert.Throws<DisRuntimeException>(() =>
            new DisVm(ws).Run(DisModule.Load(b.Build(0, f, w), ws)));
        Assert.Equal("operand is not a module reference", ex.Message);

        var nb = new TestModuleBuilder(ws);
        int nf = nb.AddFrameType(4);
        int N(int i) => nb.LocalOffset(i);
        nb.MovwImm(1, N(0));
        nb.Emit(Opcode.INEWA, VmOp.Add(VmOp.AXIMM, VmOp.AFP, VmOp.AFP), 99, N(0), N(1));
        nb.Ret();
        var nex = Assert.Throws<DisRuntimeException>(() =>
            new DisVm(ws).Run(DisModule.Load(nb.Build(0, nf, 0), ws)));
        Assert.Equal("NEWA unknown type 99", nex.Message);
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void ModuleRoot_does_not_apply_to_relative_names(WordSize ws)
    {
        string root = Directory.CreateTempSubdirectory("disvm-modrel-").FullName;
        try
        {
            int w = (int)ws / 8;
            var t = DisVmLinkageCoverageTests_Helper.Target(ws);
            File.WriteAllBytes(Path.Combine(root, "Target"), t.Build(0, 1, w));
            var vm = new DisVm(ws) { ModuleRoot = root };
            var c = new TestModuleBuilder(ws);
            c.AddType(w, 0x80);
            c.AddDefS("Target", 0);
            int f = c.AddFrameType(3);
            c.AddLinkage("run");
            c.Iload(0, 0, c.LocalOffset(0));
            c.Ret();
            var m = DisModule.Load(c.Build(0, f, w), ws);
            Assert.Throws<FileNotFoundException>(() => vm.Run(m));
        }
        finally { Directory.Delete(root, true); }
    }
}

internal static class DisVmLinkageCoverageTests_Helper
{
    public static TestModuleBuilder Target(WordSize ws)
    {
        int w = (int)ws / 8;
        var t = new TestModuleBuilder(ws);
        t.AddType(w, 0x80);
        t.AddDefS("fail:target", 0);
        int frameType = t.AddFrameType(2);
        t.MovwMpToFp(0, t.LocalOffset(0));
        t.Raise(t.LocalOffset(0));
        t.AddExternalLink(0, frameType, 0x13579bdf, "run");
        return t;
    }
}
