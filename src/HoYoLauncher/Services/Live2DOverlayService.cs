using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using HoYoLauncherModsWinUI.Models;

namespace HoYoLauncherModsWinUI.Services;

/// <summary>
/// Chạy overlay Live2D bằng renderer C# native (Avalonia + OpenGL + Cubism Core).
///
/// <para>Bản overlay Electron cũ (pixi-live2d-display) đã được gỡ khỏi bộ cài để
/// giảm dung lượng (~380 MB node_modules), nên hiện chỉ còn một đường chạy: pet
/// C# native. Các nhánh Electron bên dưới chỉ còn để báo lỗi rõ ràng nếu thiếu
/// bản native.</para>
/// </summary>
public sealed class Live2DOverlayService : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private Process? _process;
    private Live2DBotModel? _model;
    private Live2DBotSettings _settings = new();
    private bool _disposed;
    private readonly Live2DPetService _pet;

    public Live2DOverlayService(Live2DPetService pet) => _pet = pet;

    public string RuntimeRoot { get; } = ResolveRuntimeRoot();

    /// <summary>"C# native" nếu đang chạy bản native, "Electron" nếu chạy bản cũ.</summary>
    public string RendererName => _pet.IsRunning ? "C# native" : "Electron";

    public bool IsRunning => _pet.IsRunning || _process is { HasExited: false };

    /// <summary>
    /// Khởi động lại overlay lúc mở launcher nếu người dùng đã bật tuỳOption
    /// «Tự bật khi mở Launcher». Không làm gì khi đang chạy, đang trong chế độ
    /// setup, hoặc model đã bị xoá — mọi lỗi chỉ ghi log, không làm crash app.
    /// </summary>
    public void TryAutoStart(AppStateService state, Live2DBotService models)
    {
        try
        {
            var settings = state.Database.Settings.Live2DBot;
            if (!settings.AutoStartOnLaunch || IsRunning) return;
            var model = models.FindById(settings.ActiveModelId)
                        ?? models.GetModels().FirstOrDefault(m => m.IsValid);
            if (model is null || !model.IsValid)
            {
                DiagnosticsLog.Append("Live2D/AutoStart", "Bỏ qua: không còn model hợp lệ.");
                return;
            }
            Start(model, settings);
            DiagnosticsLog.Append("Live2D/AutoStart", $"Đã bật lại overlay: {model.Name}.");
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("Live2D/AutoStart", ex);
        }
    }

    /// <summary>
    /// True khi có bản pet C# nhưng thiếu Live2DCubismCore.dll (file bản quyền
    /// phải tự tải từ trang Live2D) — khi đó bản native chưa dùng được.
    /// </summary>
    public bool NativePetMissingCore =>
        Live2DPetService.PetRoot is not null && !Live2DPetService.HasCubismCore;

    public void Start(Live2DBotModel model, Live2DBotSettings settings)
    {
        Stop();
        _model = model;
        _settings = settings.Clone();

        if (Live2DPetService.IsAvailable)
        {
            _pet.Start(model, _settings);
            return;
        }

        var exe = EnsureRuntime();
        WriteConfig();

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = ".",
                WorkingDirectory = RuntimeRoot,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            // WorkBuddy/host đặt ELECTRON_RUN_AS_NODE=1. Nếu kế thừa, electron.exe
            // chạy như node thường → require('electron') trả về đường dẫn, app undefined.
            psi.Environment.Remove("ELECTRON_RUN_AS_NODE");
            var process = Process.Start(psi);
            _process = process;
            if (process is not null)
            {
                process.EnableRaisingEvents = true;
                // Chỉ xoá tham chiếu nếu đây VẪN là process hiện tại. Start() gọi
                // Stop() trước: process cũ thoát muộn có thể bắn Exited SAU khi
                // process mới đã gán vào _process — handler cũ từng set null làm
                // launcher tưởng overlay đã tắt dù pet mới vẫn đang chạy.
                process.Exited += (_, _) =>
                {
                    if (ReferenceEquals(_process, process)) _process = null;
                };
            }
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("Live2DOverlayService/Start", ex);
            throw new InvalidOperationException(
                $"Không khởi động được runtime Electron: {ex.Message}", ex);
        }
    }

    public void Stop()
    {
        _pet.Stop();
        var process = _process;
        _process = null;
        if (process is null) return;
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(3000);
            }
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("Live2DOverlayService/Stop", ex);
        }
        finally
        {
            process.Dispose();
        }
    }

    public void ApplySettings(Live2DBotSettings settings)
    {
        _settings = settings.Clone();
        if (_pet.IsRunning)
        {
            _pet.ApplySettings(_settings);
            return;
        }
        if (IsRunning) WriteConfig();
    }

    public void SetModel(Live2DBotModel model)
    {
        _model = model;
        // Bản C# nạp model lúc khởi động nên đổi model phải khởi động lại pet.
        if (_pet.IsRunning)
        {
            _pet.Start(model, _settings);
            return;
        }
        if (IsRunning) WriteConfig();
    }

    private void WriteConfig()
    {
        try
        {
            var config = new
            {
                modelPath = _model?.ModelJsonPath ?? "",
                scalePercent = Math.Clamp(_settings.ScalePercent, 0, 100),
                positionXPercent = Math.Clamp(_settings.PositionXPercent, 0, 100),
                positionYPercent = Math.Clamp(_settings.PositionYPercent, 0, 100),
                clickThrough = _settings.ClickThrough,
                mouseFollowEnabled = _settings.MouseFollowEnabled,
                keyReactionEnabled = _settings.KeyReactionEnabled,
                swayEnabled = _settings.SwayEnabled,
                performanceMode = _settings.PerformanceMode
            };
            File.WriteAllText(
                Path.Combine(RuntimeRoot, "runtime-config.json"),
                JsonSerializer.Serialize(config, JsonOptions));
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("Live2DOverlayService/WriteConfig", ex);
        }
    }

    private string EnsureRuntime()
    {
        var exe = Path.Combine(RuntimeRoot, "node_modules", "electron", "dist", "electron.exe");
        if (!File.Exists(exe))
        {
            throw new FileNotFoundException(
                "Không có bản pet C# native (AlyaPet.exe). Bản overlay Electron đã được gỡ khỏi "
                + "bộ cài để giảm dung lượng, nên hiện chỉ còn renderer C# native — cần có "
                + "thư mục Live2DCSharpPet/Live2DPet cạnh launcher.",
                exe);
        }
        var core = Path.Combine(RuntimeRoot, "libs", "live2dcubismcore.min.js");
        if (!File.Exists(core))
        {
            throw new FileNotFoundException("Thiếu Live2D Cubism Core (libs/live2dcubismcore.min.js).", core);
        }
        return exe;
    }

    private static string ResolveRuntimeRoot()
    {
        var candidates = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, "Live2DBotRuntime", "alya-desktop"),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Live2DBotRuntime", "alya-desktop"))
        };
        // Không chọn chỉ vì thư mục tồn tại: bản trong bin có thể là bản copy
        // thiếu electron.exe. Phải chọn bản có đủ Electron + Cubism Core.
        return candidates.FirstOrDefault(IsCompleteRuntime) ?? candidates[0];
    }

    private static bool IsCompleteRuntime(string root) =>
        File.Exists(Path.Combine(root, "node_modules", "electron", "dist", "electron.exe")) &&
        File.Exists(Path.Combine(root, "libs", "live2dcubismcore.min.js"));

    public void Dispose()
    {
        if (_disposed) return;
        Stop();
        _disposed = true;
    }
}
