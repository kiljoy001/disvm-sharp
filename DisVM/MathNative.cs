using System.Buffers.Binary;

namespace DisVM;

/// <summary>
/// The core of Math (<c>$Math</c>) over the host's doubles.  The Limbo module is
/// <c>module/math.m</c>; signatures are from libinterp/mathmod.h.  Bessel
/// functions and the linear-algebra helpers are not bound yet.
/// </summary>
public static class MathNative
{
    public static DisNativeModule Create()
    {
        var math = new DisNativeModule("$Math");
        void Unary(string name, int signature, Func<double, double> fn)
            => math.Export(name, signature, (vm, frame) => vm.SetReturnReal(frame, fn(vm.ReadArgReal(frame, 0))));
        void Binary(string name, int signature, Func<double, double, double> fn)
            => math.Export(name, signature, (vm, frame) =>
            {
                int next = 8 / vm.Layout.WordBytes;
                vm.SetReturnReal(frame, fn(vm.ReadArgReal(frame, 0), vm.ReadArgReal(frame, next)));
            });

        const int Real1 = unchecked((int)0xa1d1fe48);
        const int Real2 = unchecked((int)0xf293f6cf);
        const int IntReal = unchecked((int)0x40a58596);
        const int RealInt = 0x7b2e5f52;
        const int RealInt2 = unchecked((int)0x64fa84ba);

        Unary("sin", Real1, Math.Sin);
        Unary("cos", Real1, Math.Cos);
        Unary("tan", Real1, Math.Tan);
        Unary("asin", Real1, Math.Asin);
        Unary("acos", Real1, Math.Acos);
        Unary("atan", Real1, Math.Atan);
        Unary("sinh", Real1, Math.Sinh);
        Unary("cosh", Real1, Math.Cosh);
        Unary("tanh", Real1, Math.Tanh);
        Unary("asinh", Real1, Math.Asinh);
        Unary("acosh", Real1, Math.Acosh);
        Unary("atanh", Real1, Math.Atanh);
        Unary("exp", Real1, Math.Exp);
        Unary("expm1", Real1, x => Math.Exp(x) - 1);
        Unary("log", Real1, Math.Log);
        Unary("log10", Real1, Math.Log10);
        Unary("log1p", Real1, x => Math.Log(1 + x));
        Unary("sqrt", Real1, Math.Sqrt);
        Unary("cbrt", Real1, Math.Cbrt);
        Unary("ceil", Real1, Math.Ceiling);
        Unary("floor", Real1, Math.Floor);
        Unary("fabs", Real1, Math.Abs);
        Unary("rint", Real1, Math.Round);
        Unary("erf", Real1, Erf);
        Unary("erfc", Real1, x => 1 - Erf(x));

        Binary("atan2", Real2, Math.Atan2);
        Binary("pow", Real2, Math.Pow);
        Binary("fmod", Real2, (x, y) => x % y);
        Binary("remainder", Real2, (x, y) => x - Math.Round(x / y) * y);
        Binary("hypot", Real2, (x, y) => Math.Sqrt(x * x + y * y));
        Binary("copysign", Real2, (x, s) => Math.CopySign(x, s));
        Binary("fdim", Real2, (x, y) => Math.Max(x - y, 0));
        Binary("fmin", Real2, Math.Min);
        Binary("fmax", Real2, Math.Max);
        Binary("nextafter", Real2, NextAfter);

        math.Export("finite", RealInt, (vm, frame) => vm.SetReturnWord(frame, double.IsFinite(vm.ReadArgReal(frame, 0)) ? 1 : 0));
        math.Export("isnan", RealInt, (vm, frame) => vm.SetReturnWord(frame, double.IsNaN(vm.ReadArgReal(frame, 0)) ? 1 : 0));
        math.Export("ilogb", RealInt, (vm, frame) => vm.SetReturnWord(frame, Math.ILogB(vm.ReadArgReal(frame, 0))));
        math.Export("pow10", IntReal, (vm, frame) => vm.SetReturnReal(frame, Math.Pow(10, vm.ReadArgWord(frame, 0))));
        math.Export("scalbn", RealInt2, (vm, frame) =>
        {
            int next = 8 / vm.Layout.WordBytes;
            vm.SetReturnReal(frame, Math.ScaleB(vm.ReadArgReal(frame, 0), vm.ReadArgWord(frame, next)));
        });
        math.Export("bits32real", 0x40a58596, (vm, frame) => vm.SetReturnReal(frame, BitConverter.Int32BitsToSingle(vm.ReadArgWord(frame, 0))));
        math.Export("bits64real", 0x5463c72c, (vm, frame) => vm.SetReturnReal(frame, BitConverter.Int64BitsToDouble(vm.ReadArgBig(frame, 0))));
        math.Export("realbits32", RealInt, (vm, frame) => vm.SetReturnWord(frame, BitConverter.SingleToInt32Bits((float)vm.ReadArgReal(frame, 0))));
        math.Export("realbits64", unchecked((int)0x9589d476), (vm, frame) => vm.SetReturnBig(frame, BitConverter.DoubleToInt64Bits(vm.ReadArgReal(frame, 0))));

        math.Export("dot", unchecked((int)0xfeca4db6), Dot);
        math.Export("norm1", 0x1629207e, (vm, frame) => vm.SetReturnReal(frame, Norm(vm, frame, 1)));
        math.Export("norm2", 0x1629207e, (vm, frame) => vm.SetReturnReal(frame, Norm(vm, frame, 2)));
        math.Export("iamax", unchecked((int)0xa5fc2e4d), Iamax);
        const int Export = unchecked((int)0xd1fb0c8c);
        const int ExportInt = 0x3f1d94ee;
        math.Export("export_real32", Export, (vm, frame) => ExportReal(vm, frame, 4));
        math.Export("import_real32", Export, (vm, frame) => ImportReal(vm, frame, 4));
        math.Export("export_real", Export, (vm, frame) => ExportReal(vm, frame, 8));
        math.Export("import_real", Export, (vm, frame) => ImportReal(vm, frame, 8));
        math.Export("export_int", ExportInt, ExportIntArray);
        math.Export("import_int", ExportInt, ImportIntArray);
        return math;
    }

    private static (DisArray Bytes, DisArray Values) ExportArgs(DisVm vm, DisFrame frame, int count)
    {
        if (vm.ReadArgRef(frame, 0) is not DisArray b || vm.ReadArgRef(frame, 1) is not DisArray x)
            throw new DisRaiseException("invalid math argument");
        if (b.Length != count * x.Length)
            throw new DisRaiseException("invalid math argument");
        return (b, x);
    }

    private static void ExportReal(DisVm vm, DisFrame frame, int count)
    {
        var (b, x) = ExportArgs(vm, frame, count);
        for (int i = 0; i < x.Length; i++)
        {
            double value = vm.Layout.ReadReal(x.Data, x.Offset + i * 8);
            int at = b.Offset + i * count;
            if (count == 4)
                BinaryPrimitives.WriteSingleBigEndian(b.Data.AsSpan(at, 4), (float)value);
            else
                BinaryPrimitives.WriteDoubleBigEndian(b.Data.AsSpan(at, 8), value);
        }
    }

    private static void ImportReal(DisVm vm, DisFrame frame, int count)
    {
        var (b, x) = ExportArgs(vm, frame, count);
        for (int i = 0; i < x.Length; i++)
        {
            int at = b.Offset + i * count;
            double value = count == 4
                ? BinaryPrimitives.ReadSingleBigEndian(b.Data.AsSpan(at, 4))
                : BinaryPrimitives.ReadDoubleBigEndian(b.Data.AsSpan(at, 8));
            vm.Layout.WriteReal(x.Data, x.Offset + i * 8, value);
        }
    }

    private static void ExportIntArray(DisVm vm, DisFrame frame)
    {
        var (b, x) = ExportArgs(vm, frame, 4);
        for (int i = 0; i < x.Length; i++)
            BinaryPrimitives.WriteInt32BigEndian(b.Data.AsSpan(b.Offset + i * 4, 4),
                vm.Layout.ReadWord(x.Data, x.Offset + i * vm.Layout.WordBytes));
    }

    private static void ImportIntArray(DisVm vm, DisFrame frame)
    {
        var (b, x) = ExportArgs(vm, frame, 4);
        for (int i = 0; i < x.Length; i++)
            vm.Layout.WriteWord(x.Data, x.Offset + i * vm.Layout.WordBytes,
                BinaryPrimitives.ReadInt32BigEndian(b.Data.AsSpan(b.Offset + i * 4, 4)));
    }

    private static double Erf(double x)
    {
        // Abramowitz and Stegun 7.1.26.
        double t = 1 / (1 + 0.3275911 * Math.Abs(x));
        double y = 1 - (((((1.061405429 * t - 1.453152027) * t) + 1.421413741) * t - 0.284496736) * t + 0.254829592) * t * Math.Exp(-x * x);
        return Math.CopySign(y, x);
    }

    private static double NextAfter(double x, double y)
    {
        if (double.IsNaN(x) || double.IsNaN(y))
        {
            // Stryker disable once Arithmetic : addition and subtraction propagate NaN operands identically
            return x + y;
        }
        if (x == y)
            return y;
        long bits = BitConverter.DoubleToInt64Bits(x);
        // Stryker disable once Equality : equal values returned above, so >= and > have the same result
        if ((y > x) == (x >= 0))
            bits++;
        else
            bits--;
        return BitConverter.Int64BitsToDouble(bits);
    }

    private static void Dot(DisVm vm, DisFrame frame)
    {
        if (vm.ReadArgRef(frame, 0) is not DisArray a || vm.ReadArgRef(frame, 1) is not DisArray b)
        {
            vm.SetReturnReal(frame, 0);
            return;
        }

        int n = Math.Min(a.Length, b.Length);
        double sum = 0;
        for (int i = 0; i < n; i++)
        {
            sum += vm.Layout.ReadReal(a.Data, a.Offset + i * 8) * vm.Layout.ReadReal(b.Data, b.Offset + i * 8);
        }

        vm.SetReturnReal(frame, sum);
    }

    private static double Norm(DisVm vm, DisFrame frame, int which)
    {
        if (vm.ReadArgRef(frame, 0) is not DisArray a)
            return 0;
        double sum = 0;
        for (int i = 0; i < a.Length; i++)
        {
            double x = vm.Layout.ReadReal(a.Data, a.Offset + i * 8);
            sum += which == 1 ? Math.Abs(x) : x * x;
        }

        return which == 1 ? sum : Math.Sqrt(sum);
    }

    private static void Iamax(DisVm vm, DisFrame frame)
    {
        if (vm.ReadArgRef(frame, 0) is not DisArray a)
        {
            vm.SetReturnWord(frame, 0);
            return;
        }

        int best = 0;
        double most = -1;
        for (int i = 0; i < a.Length; i++)
        {
            double x = Math.Abs(vm.Layout.ReadReal(a.Data, a.Offset + i * 8));
            if (x > most)
            {
                most = x;
                best = i;
            }
        }

        vm.SetReturnWord(frame, best);
    }
}
