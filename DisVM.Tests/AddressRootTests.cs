using DisVM;

namespace DisVM.Tests;

// docs/ADDRESSES.md A2: the collector's process roots are p.Mp, p.Channel and
// p.PendingValue, not only the current process's state. Each test isolates one
// root and collects from a different, running Prog.
public class AddressRootTests
{
    private static DisNativeModule Timer() => new DisNativeModule("Timer")
        .Export("nap", (vm, frame) => vm.SleepCurrent(vm.ReadArgWord(frame, 0)));

    private static DisNativeModule Probe() => new DisNativeModule("Probe")
        .Export("collect", (vm, _) => vm.CollectGarbage());

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void A_sleeping_process_keeps_its_module_data_as_a_root(WordSize wordSize)
    {
        int w = (int)wordSize / 8;
        // The child is in module B and its array handle and token live only in
        // B's module data. It sleeps; A's native collection runs while B is not
        // the current Prog. B then stores through the token and reads the array.
        var b = new TestModuleBuilder(wordSize) { ModuleName = "B" };
        b.AddType(4 * b.Word, 0xa0);             // MP: array ptr, token, name, result
        int elem = b.AddWordType();
        int bFrame = b.AddFrameType(8, 5);       // only arr is traced; Timer ref is a word
        b.AddDefS("Timer", 2 * b.Word);
        int bGroup = b.AddLinkage("nap");
        int bArr = b.LocalOffset(0), bIdx = b.LocalOffset(1), bTmp = b.LocalOffset(2),
            bMod = b.LocalOffset(3), bCallee = b.LocalOffset(4), bStale = b.LocalOffset(5),
            bFresh = b.LocalOffset(6), bGot = b.LocalOffset(7);

        b.Newa(elem, 4, bArr);                   // 0
        b.MovwFpToMp(bArr, 0);                   // 1: MP[0] = array
        b.MovwImm(0, bIdx);                      // 2
        b.Indw(bTmp, bArr, bIdx);                // 3
        b.MovwFpToMp(bTmp, b.Word);              // 4: MP[1] = token
        b.MovwImm(-1, bArr);                     // 5: only MP holds the array
        b.MovwImm(0, bTmp);                      // 6: only MP holds the token
        b.Iload(2 * b.Word, bGroup, bMod);       // 7
        b.Mframe(bMod, 0, bCallee);              // 8
        b.MovwImmToFrameIndirect(1000, bCallee, 8 * b.Word); // 9
        b.Mcall(bCallee, 0, bMod);               // 10: sleep; A collects meanwhile
        b.MovwMpToFp(b.Word, bStale);            // 11
        b.MovwImmToIndirect(42, bStale, 0);      // 12: store through the token
        b.MovwMpToFp(0, bArr);                   // 13
        b.Indw(bFresh, bArr, bIdx);              // 14
        b.MovwIndirectToFp(bFresh, 0, bGot);     // 15
        b.MovwFpToMp(bGot, 3 * b.Word);          // 16: MP[3] = 42
        b.Ret();                                 // 17
        b.AddExport("child", 0, bFrame);
        var bModule = DisModule.Load(b.Build(0, bFrame, dataSize: 4 * b.Word), wordSize);

        var a = new TestModuleBuilder(wordSize) { ModuleName = "A" };
        a.AddType(4 * a.Word, 0xe0);             // MP: "B", "Timer", "Probe", spare
        a.AddDefS("B", 0);
        a.AddDefS("Timer", a.Word);
        a.AddDefS("Probe", 2 * a.Word);
        int aFrame = a.AddFrameType(6);          // module refs stay words: no alias to B MP
        int aBGroup = a.AddLinkage("child");
        int aTimerGroup = a.AddLinkage("nap");
        int aProbeGroup = a.AddLinkage("collect");
        int aModB = a.LocalOffset(0), aCallee = a.LocalOffset(1),
            aModT = a.LocalOffset(2), aModP = a.LocalOffset(3);

        a.Iload(0, aBGroup, aModB);              // 0
        a.Imspawn(aModB, 0);                     // 1
        a.MovwImm(-1, aModB);                    // 2: drop the B module ref
        a.Iload(a.Word, aTimerGroup, aModT);     // 3
        a.Mframe(aModT, 0, aCallee);             // 4
        a.MovwImmToFrameIndirect(0, aCallee, 8 * a.Word); // 5
        a.Mcall(aCallee, 0, aModT);              // 6: yield, B runs and sleeps
        a.Iload(2 * a.Word, aProbeGroup, aModP); // 7
        a.Mframe(aModP, 0, aCallee);             // 8
        a.Mcall(aCallee, 0, aModP);              // 9: collect while B sleeps
        a.Ret();                                 // 10
        var aModule = DisModule.Load(a.Build(0, aFrame, dataSize: 4 * a.Word), wordSize);

        var vm = new DisVm(wordSize) { EndWithLastProg = true };
        vm.RegisterModule(bModule);
        vm.RegisterNativeModule(Timer());
        vm.RegisterNativeModule(Probe());
        var result = vm.Run(aModule, instructionBudget: 100_000);

        Assert.Empty(vm.Faults);
        Assert.Equal(0, result.ExitCode);
        var instance = Assert.Single(vm.Instances, i => i.Links.Any(l => l.Name == "child"));
        Assert.Equal(42, vm.Layout.ReadWord(instance.Mp, 3 * w));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void A_channel_held_only_by_a_blocked_process_survives_collection(WordSize wordSize)
    {
        // The channel is in word locals only, so p.Channel is its sole root.
        // The child blocks receiving; the parent collects, then sends 77.
        var b = new TestModuleBuilder(wordSize);
        int w = b.Word;
        b.AddType(3 * w, 0xc0);                  // MP: "Timer", "Probe", result
        int entry = b.AddFrameType(6);           // parent: chan, val, child frame, refs
        int child = b.AddFrameType(2);           // child: chan, received
        b.AddDefS("Timer", 0);
        b.AddDefS("Probe", w);
        int timerGroup = b.AddLinkage("nap");
        int probeGroup = b.AddLinkage("collect");

        int chan = b.LocalOffset(0), val = b.LocalOffset(1), childFrame = b.LocalOffset(2),
            modT = b.LocalOffset(3), modP = b.LocalOffset(4), callee = b.LocalOffset(5);
        int childChan = b.LocalOffset(0), childGot = b.LocalOffset(1);

        b.Newcw(0, chan);                        // 0
        b.Frame(child, childFrame);              // 1
        b.MovwFpToIndirect(chan, childFrame, childChan); // 2
        b.Spawn(childFrame, 14);                 // 3
        b.Iload(0, timerGroup, modT);            // 4
        b.Mframe(modT, 0, callee);               // 5
        b.MovwImmToFrameIndirect(0, callee, 8 * w); // 6
        b.Mcall(callee, 0, modT);                // 7: yield, child blocks on recv
        b.Iload(w, probeGroup, modP);            // 8
        b.Mframe(modP, 0, callee);               // 9
        b.Mcall(callee, 0, modP);                // 10: collect; only p.Channel holds the channel
        b.MovwImm(77, val);                      // 11
        b.Send(val, chan);                       // 12: wakes the child
        b.Ret();                                 // 13
        b.Recv(childChan, childGot);             // 14
        b.MovwFpToMp(childGot, 2 * w);           // 15: MP[2] = 77
        b.Ret();                                 // 16

        var module = DisModule.Load(b.Build(0, entry, dataSize: 3 * w), wordSize);
        var vm = new DisVm(wordSize) { EndWithLastProg = true };
        vm.RegisterNativeModule(Timer());
        vm.RegisterNativeModule(Probe());
        var result = vm.Run(module, instructionBudget: 100_000);

        Assert.Empty(vm.Faults);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(77, vm.Layout.ReadWord(result.ModuleData, 2 * w));
    }

    [Theory]
    [InlineData(WordSize.Bits32)]
    [InlineData(WordSize.Bits64)]
    public void A_blocked_senders_pending_value_keeps_its_token_alive(WordSize wordSize)
    {
        // The child puts a token in its pending send value, clears every other
        // copy and blocks. The parent clears the shared MP word, collects, then
        // receives the token and stores through it into the still-live array.
        var b = new TestModuleBuilder(wordSize);
        int w = b.Word;
        b.AddType(4 * w, 0xb0);                  // MP: array ptr, token, "Timer", "Probe"
        int entry = b.AddFrameType(9);           // parent: chan, idx, child frame, refs, got...
        int child = b.AddFrameType(4);           // child: chan, arr, idx, tmp
        b.AddDefS("Timer", 2 * w);
        b.AddDefS("Probe", 3 * w);
        int timerGroup = b.AddLinkage("nap");
        int probeGroup = b.AddLinkage("collect");

        int chan = b.LocalOffset(0), idx = b.LocalOffset(1), childFrame = b.LocalOffset(2),
            modT = b.LocalOffset(3), modP = b.LocalOffset(4), callee = b.LocalOffset(5),
            got = b.LocalOffset(6), fresh = b.LocalOffset(7), arr = b.LocalOffset(8);
        int childChan = b.LocalOffset(0), childArr = b.LocalOffset(1),
            childIdx = b.LocalOffset(2), childTmp = b.LocalOffset(3);

        b.Newcw(0, chan);                        // 0
        b.Frame(child, childFrame);              // 1
        b.MovwFpToIndirect(chan, childFrame, childChan); // 2
        b.Spawn(childFrame, 20);                 // 3
        b.MovwImm(0, idx);                       // 4
        b.Iload(2 * w, timerGroup, modT);        // 5
        b.Mframe(modT, 0, callee);               // 6
        b.MovwImmToFrameIndirect(0, callee, 8 * w); // 7
        b.Mcall(callee, 0, modT);                // 8: yield; child sends and blocks
        b.MovwImmToMp(0, w);                     // 9: clear MP[1], pending value is the only copy
        b.Iload(3 * w, probeGroup, modP);        // 10
        b.Mframe(modP, 0, callee);               // 11
        b.Mcall(callee, 0, modP);                // 12: collect
        b.Recv(chan, got);                       // 13: receives the token
        b.MovwImmToIndirect(42, got, 0);         // 14: array[0] = 42 through it
        b.MovwMpToFp(0, arr);                    // 15
        b.Indw(fresh, arr, idx);                 // 16
        b.MovwIndirectToFp(fresh, 0, got);       // 17
        b.MovwFpToMp(got, w);                    // 18: MP[1] = 42
        b.Ret();                                 // 19
        b.Newa(b.AddWordType(), 4, childArr);    // 20: child allocates
        b.MovwFpToMp(childArr, 0);               // 21: MP[0] = array
        b.MovwImm(0, childIdx);                  // 22
        b.Indw(childTmp, childArr, childIdx);    // 23: token
        b.MovwFpToMp(childTmp, w);               // 24: MP[1] = token
        b.MovwImm(0, childTmp);                  // 25: clear the frame copy
        b.MovwImm(-1, childArr);                 // 26: clear the frame copy
        b.SendMp(w, childChan);                  // 27: blocks; token is only in the pending value
        b.Ret();                                 // 28

        var module = DisModule.Load(b.Build(0, entry, dataSize: 4 * w), wordSize);
        var vm = new DisVm(wordSize) { EndWithLastProg = true };
        vm.RegisterNativeModule(Timer());
        vm.RegisterNativeModule(Probe());
        var result = vm.Run(module, instructionBudget: 100_000);

        Assert.Empty(vm.Faults);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(42, vm.Layout.ReadWord(result.ModuleData, w));
    }
}
