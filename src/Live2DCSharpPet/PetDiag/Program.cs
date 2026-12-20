using System.Diagnostics;
using System.Runtime.InteropServices;
using Live2DCSharpSDK.App;
using Live2DCSharpSDK.Framework;
using Live2DCSharpSDK.Framework.Model;

namespace PetDiag;

internal static class Program
{
    [DllImport("Live2DCubismCore", EntryPoint = "csmGetMocVersion", CallingConvention = CallingConvention.Winapi)]
    private static extern uint RawGetMocVersion(IntPtr addr, int size);

    [DllImport("Live2DCubismCore", EntryPoint = "csmHasMocConsistency", CallingConvention = CallingConvention.Winapi)]
    private static extern int RawHasMocConsistency(IntPtr addr, int size);

    [DllImport("Live2DCubismCore", EntryPoint = "csmReviveMocInPlace", CallingConvention = CallingConvention.Winapi)]
    private static extern IntPtr RawReviveMocInPlace(IntPtr addr, int size);

    [DllImport("Live2DCubismCore", EntryPoint = "csmGetSizeofModel", CallingConvention = CallingConvention.Winapi)]
    private static extern int RawGetSizeofModel(IntPtr moc);

    private static unsafe void Main(string[] args)
    {
        string moc = args.Length > 0 ? args[0]
            : @"C:\Admin\3Dmigoto Launcher Mod\System\Live2DCSharpPet\Live2DPet\Alya\Alya.moc3";
        byte[] data = File.ReadAllBytes(moc);
        Console.WriteLine($"moc={moc} size={data.Length}");

        // ---- Duong 1: P/Invoke thuong, cam 64 byte ----
        Console.WriteLine("\n=== [1] Raw DllImport, aligned 64 ===");
        IntPtr buf = (IntPtr)NativeMemory.AlignedAlloc((nuint)data.Length, 64);
        Console.WriteLine($"  addr={buf} addr%64={buf.ToInt64() % 64}");
        Marshal.Copy(data, 0, buf, data.Length);
        Console.WriteLine($"  version={RawGetMocVersion(buf, data.Length)}");
        Console.WriteLine($"  consistency={RawHasMocConsistency(buf, data.Length)}");
        var sw = Stopwatch.StartNew();
        IntPtr mocPtr = RawReviveMocInPlace(buf, data.Length);
        Console.WriteLine($"  revive -> {mocPtr} ({sw.ElapsedMilliseconds} ms)");
        if (mocPtr != IntPtr.Zero)
            Console.WriteLine($"  sizeofModel={RawGetSizeofModel(mocPtr)}");
        NativeMemory.AlignedFree((void*)buf);

        // ---- Duong 2: qua SDK (CubismMoc) ----
        Console.WriteLine("\n=== [2] Qua SDK CubismMoc ===");
        var allocator = new LAppAllocator();
        var option = new CubismOption { LogFunction = Console.WriteLine, LoggingLevel = LAppDefine.CubismLoggingLevel };
        using var ctx = CubismContext.Create(allocator, option);
        ctx.StartUp();
        sw.Restart();
        var moc2 = new CubismMoc(ctx, data, true);
        Console.WriteLine($"  CubismMoc xong ({sw.ElapsedMilliseconds} ms), version={moc2.MocVersion}");
        moc2.Dispose();
        Console.WriteLine("\n=== HET ===");
    }
}
