using DisVM;

namespace DisVM.Tests;

public sealed class AddressGcSoakTests
{
    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void Lea_soak_loop_prunes_dead_addresses_to_bounded_vm_space(WordSize ws)
    {
        var b = new TestModuleBuilder(ws);
        int w = b.Word;
        int mpType = b.AddType(w, 0x00);
        int fType = b.AddFrameType(4, 0x00); // slot 0=counter, 1=addr token, 2=target, 3=step
        int L(int i) => b.LocalOffset(i);

        b.MovwImm(150_000, L(0));
        b.MovwImm(42, L(2));
        int loopPc = b.InstructionCount;
        b.Emit(Opcode.ILEA, VmOp.Add(VmOp.AXNON, VmOp.AFP, VmOp.AFP), L(2), L(1));
        b.AddwImm(L(0), -1, L(0));
        b.BgtwImm(0, L(0), loopPc);
        b.Ret();

        var vm = new DisVm(ws);
        vm.Run(DisModule.Load(b.Build(mpType, fType, w), ws), instructionBudget: 2_000_000);

        Assert.True(vm.Heap.CollectionCount >= 2, $"Expected automatic address-table GC, got {vm.Heap.CollectionCount}");
        Assert.True(vm.AddressCount < 65_536, $"Expected bounded address table, got {vm.AddressCount}");
        vm.CollectGarbage();
        Assert.InRange(vm.AddressCount, 0, 4);
    }
}
