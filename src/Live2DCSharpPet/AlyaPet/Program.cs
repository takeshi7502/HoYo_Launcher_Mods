using System;
using System.IO;
using System.Linq;
using Avalonia;

namespace AlyaPet;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Log cua pet luon ghi vao file canh file exe (khong dua vao stdout:
        // stdout cua WinExe khong luon hop le, va callback log bi goi tu native
        // Cubism Core nen khong duoc nem exception).
        PetLog.Init();

        // launcher ghi pet-settings.json cạnh file exe (tỉ lệ, vị trí, toggle...)
        PetSettings.LoadFromFile(Path.Combine(AppContext.BaseDirectory, "pet-settings.json"));

        // launcher truyền đường dẫn tới *.model3.json trong đối số dòng lệnh.
        var modelArg = args.FirstOrDefault(a =>
            !string.IsNullOrWhiteSpace(a) && a.Trim('"').EndsWith(".model3.json", StringComparison.OrdinalIgnoreCase));
        if (modelArg is not null)
        {
            var path = modelArg.Trim('"');
            if (File.Exists(path))
            {
                PetSettings.ModelDirectory = Path.GetDirectoryName(path)!;
                // Tên model là phần trước ".model3.json" (Alya.model3.json -> Alya)
                var file = Path.GetFileName(path);
                if (file.EndsWith(".model3.json", StringComparison.OrdinalIgnoreCase))
                    file = file[..^".model3.json".Length];
                PetSettings.ModelName = file;
            }
        }

        // Chế độ kiểm thử: cửa sổ đặc, nền hồng để chụp màn hình kiểm tra vẽ OpenGL.
        PetDebug.OpaqueTest = args.Contains("--opaque-test");

        // Chế độ kiểm thử: ghi pixel thẳng từ framebuffer (kiểm chứng cả alpha).
        int snapIdx = Array.IndexOf(args, "--snapshot");
        if (snapIdx >= 0 && snapIdx + 1 < args.Length)
            PetDebug.SnapshotPath = args[snapIdx + 1];
        if (snapIdx >= 0 && snapIdx + 2 < args.Length && int.TryParse(args[snapIdx + 2], out var sf))
            PetDebug.SnapshotFrame = sf;

        int snap2Idx = Array.IndexOf(args, "--snapshot2");
        if (snap2Idx >= 0 && snap2Idx + 1 < args.Length)
            PetDebug.SnapshotPathLate = args[snap2Idx + 1];
        if (snap2Idx >= 0 && snap2Idx + 2 < args.Length && int.TryParse(args[snap2Idx + 2], out var sf2))
            PetDebug.SnapshotLateFrame = sf2;

        // Ép giá trị tham số cố định: --param ParamAngleX=-30 (dùng để kiểm thử rig)
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] != "--param") continue;
            var kv = args[i + 1].Split('=', 2);
            if (kv.Length == 2 && float.TryParse(kv[1], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var fv))
                PetDebug.ForcedParams[kv[0]] = fv;
        }

        // Kiểm tra nhanh không cần mở cửa sổ (dùng cho smoke test).
        if (args.Contains("--selftest"))
        {
            PetLog.Info($"modelDir={PetSettings.ModelDirectory}");
            PetLog.Info($"modelName={PetSettings.ModelName}");
            PetLog.Info($"scale={PetSettings.ScalePercent} pos={PetSettings.PositionXPercent},{PetSettings.PositionYPercent}");
            PetLog.Info($"fps={PetSettings.Fps} click={PetSettings.ClickThrough} mouse={PetSettings.MouseFollowEnabled} " +
                              $"keys={PetSettings.KeyReactionEnabled} sway={PetSettings.SwayEnabled} perf={PetSettings.PerformanceMode}");
            return;
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();

        // Backend do hoa cua cua so. ANGLE (mac dinh tren Windows) dich OpenGL sang
        // D3D11; moi lenh glGetIntegerv deu co the lam nghen pipeline D3D11 nen
        // renderer Live2D (nhieu drawable + mask group) chay cham. WGL dung driver
        // OpenGL native cua GPU nen thuong nhanh hon nhieu.
        //   --gl=wgl | --gl=angle | --gl=software
        var mode = Array.Find(Environment.GetCommandLineArgs(), a => a.StartsWith("--gl=", StringComparison.OrdinalIgnoreCase));
        string? pick = mode?["--gl=".Length..].ToLowerInvariant();

        try
        {
            var options = new Win32PlatformOptions
            {
                RenderingMode = pick switch
                {
                    "wgl" => [Win32RenderingMode.Wgl],
                    "angle" => [Win32RenderingMode.AngleEgl],
                    "software" => [Win32RenderingMode.Software],
                    _ => [Win32RenderingMode.Wgl, Win32RenderingMode.AngleEgl],
                },
            };
            builder = builder.With(options);
        }
        catch (Exception e)
        {
            PetLog.Info("[Pet] khong dat duoc RenderingMode: " + e.Message);
        }

        return builder;
    }
}
