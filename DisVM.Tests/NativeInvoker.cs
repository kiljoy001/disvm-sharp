using System.Reflection;
using DisVM;

namespace DisVM.Tests;

/// <summary>Invoke one exported native function with a synthetic frame and inspect its return slot.</summary>
public sealed class NativeInvoker
{
    public DisVm Vm { get; }
    public DisNativeModule Module { get; }
    public DisFrame Frame { get; }
    public byte[] Result { get; } = new byte[1024];
    private int _token = 0x10000001;

    public NativeInvoker(DisNativeModule module, WordSize ws = WordSize.Bits64, TextWriter? output = null)
        : this(new DisVm(ws, output), module)
    {
    }

    public NativeInvoker(DisVm vm, DisNativeModule module)
    {
        Vm = vm;
        Module = module;
        int w = Vm.Layout.WordBytes;
        var type = new DisTypeDescriptor { Id = -1, Size = 256 * w, PointerMap = Array.Empty<byte>(), FileOffset = 0 };
        Frame = new DisFrame(0x20000001, type, new byte[256 * w], null!);
        Array.Fill(Result, (byte)0x5A);
        Vm.Layout.WriteWord(Frame.Data, 4 * w, _token);
        var addresses = typeof(DisVm).GetField("_addresses", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(Vm)!;
        ((System.Collections.IDictionary)addresses)[_token] = (Result, 0);
    }

    public void Word(int slot, int value) => Vm.Layout.WriteWord(Frame.Data, Vm.ArgumentOffset(slot), value);
    public void Big(int slot, long value) => Vm.Layout.WriteBig(Frame.Data, Vm.ArgumentOffset(slot), value);
    public void Real(int slot, double value) => Vm.Layout.WriteReal(Frame.Data, Vm.ArgumentOffset(slot), value);
    public void Handle(int slot, int handle) => Vm.Layout.WriteHandle(Frame.Data, Vm.ArgumentOffset(slot), handle);
    public void Ref(int slot, DisHeapObject? obj) => Handle(slot, obj?.Handle ?? -1);
    public void String(int slot, string? value) => Ref(slot, value is null ? null : Vm.Heap.NewString(value));
    public void NilRef(int slot) => Handle(slot, -1);

    public DisArray ByteArray(int slot, byte[]? bytes = null, int? length = null)
    {
        var elem = new DisTypeDescriptor { Id = -1, Size = 1, PointerMap = Array.Empty<byte>(), FileOffset = 0 };
        int len = length ?? bytes?.Length ?? 0;
        var array = Vm.Heap.AllocateArray(elem, len);
        if (bytes is not null) Array.Copy(bytes, array.Data, Math.Min(bytes.Length, len));
        Ref(slot, array);
        return array;
    }

    public DisArray TypedArray(int slot, int elemSize, int count)
    {
        var elem = new DisTypeDescriptor { Id = -1, Size = elemSize, PointerMap = Array.Empty<byte>(), FileOffset = 0 };
        var array = Vm.Heap.AllocateArray(elem, count);
        Ref(slot, array);
        return array;
    }

    public void Invoke(string name)
    {
        Assert.True(Module.TryGet(name, out var fn, out _), $"missing native export {name}");
        Array.Fill(Result, (byte)0x5A);
        fn(Vm, Frame);
    }

    public int ResultWord(int byteOffset = 0) => Vm.Layout.ReadWord(Result, byteOffset);
    public int ResultHandle(int byteOffset = 0) => Vm.Layout.ReadHandle(Result, byteOffset);
    public long ResultBig(int byteOffset = 0) => Vm.Layout.ReadBig(Result, byteOffset);
    public double ResultReal(int byteOffset = 0) => Vm.Layout.ReadReal(Result, byteOffset);
    public DisFd ResultFd(int byteOffset = 0) => (DisFd)Vm.Heap.Resolve(ResultHandle(byteOffset))!;
    public DisArray ResultArray(int byteOffset = 0) => (DisArray)Vm.Heap.Resolve(ResultHandle(byteOffset))!;
    public string ResultString(int byteOffset = 0)
    {
        int h = ResultHandle(byteOffset);
        return (Vm.Heap.Resolve(h) as DisString)?.ToString() ?? "<nil>";
    }
}
