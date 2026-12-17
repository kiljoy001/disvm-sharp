using DisVM;

namespace DisVM.Tests;

internal static class VmOp
{
    public const int AMP = 0, AFP = 1, AIMM = 2, AIND_AMP = 4, AIND_AFP = 5;
    public const int AXNON = 0x00, AXIMM = 0x40, AXINF = 0x80, AXINM = 0xC0;
    public static int Add(int middleMode, int source, int dest) => middleMode | (source << 3) | dest;

    public static void MidSrcDst(TestModuleBuilder b, Opcode op, int midMode, int mid, int srcMode, int src,
        int destMode, int dest)
        => b.Emit(op, Add(midMode, srcMode, destMode), mid, src, dest);

    public static void SrcDst(TestModuleBuilder b, Opcode op, int srcMode, int src, int destMode, int dest)
        => b.Emit(op, Add(AXNON, srcMode, destMode), src, dest);

    public static void MidDst(TestModuleBuilder b, Opcode op, int midMode, int mid, int destMode, int dest)
        => b.Emit(op, Add(midMode, 3, destMode), mid, dest);

    public static void BranchImm(TestModuleBuilder b, Opcode op, int immediate, int srcOffset, int target)
        => b.Emit(op, Add(AXIMM, AFP, AIMM), immediate, srcOffset, target);

    public static void BranchFp(TestModuleBuilder b, Opcode op, int midOffset, int srcOffset, int target)
        => b.Emit(op, Add(AXINF, AFP, AIMM), midOffset, srcOffset, target);

    public static DisExecutionResult Run(TestModuleBuilder b, int entryFrame, int dataSize, WordSize ws,
        DisVm? vm = null, string[]? args = null)
    {
        var module = DisModule.Load(b.Build(0, entryFrame, dataSize), ws);
        vm ??= new DisVm(ws);
        return vm.Run(module, 1_000_000, args);
    }
}
