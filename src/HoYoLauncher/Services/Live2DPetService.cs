using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using HoYoLauncherModsWinUI.Models;

namespace HoYoLauncherModsWinUI.Services;

/// <summary>
/// Điều khiển pet Live2D viết bằng C# (Avalonia + OpenGL + Live2DCSharpSDK).
/// Pet là tiến trình riêng nên launcher có crash thì pet vẫn sống; launcher điều
/// khiển qua named pipe ("AlyaPetControl"): show | hide | quit | clickthrough |
/// scale | pos | mouse | keys | sway | perf | fps.
///
/// Lệnh được xếp vào hàng đợi và một tiến trình ghi duy nhất đẩy xuống pet, nên
/// thứ tự lệnh luôn đúng và lệnh gửi trước khi pet mở pipe vẫn được gửi lại.
/// </summary>
public sealed class Live2DPetService : IDisposable
{
    private const string PipeName = "AlyaPetControl";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly Channel<string> _commands = Channel.CreateUnbounded<string>();
    private readonly CancellationTokenSource _cts = new();
    private Process? _process;
    private Task? _writerTask;
    private bool _disposed;

    /// <summary>Thư mục chứa AlyaPet.exe (publish) hoặc null nếu chưa có.</summary>
    public static string? PetRoot { get; } = ResolvePetRoot();

    public bool IsRunning => _process is { HasExited: false };

    /// <summary>Bản publish cần Live2DCubismCore.dll (tải từ trang Live2D).</summary>
    public static bool HasCubismCore =>
        PetRoot is not null && File.Exists(Path.Combine(PetRoot, "Live2DCubismCore.dll"));

    /// <summary>Sẵn sàng chạy bản C# hay không (thiếu Core thì chạy sẽ không ra hình).</summary>
    public static bool IsAvailable => PetRoot is not null && HasCubismCore;

    public void Start(Live2DBotModel model, Live2DBotSettings settings)
    {
        Stop();
        if (PetRoot is null)
            throw new FileNotFoundException(
                "Chưa có bản pet C# (AlyaPet.exe). Hãy publish System\\Live2DCSharpPet\\AlyaPet.");

        EnsureWriter();
        WriteSettingsFile(settings);

        var exe = Path.Combine(PetRoot, "AlyaPet.exe");
        var psi = new ProcessStartInfo
        {
            FileName = exe,
            WorkingDirectory = PetRoot,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        if (!string.IsNullOrWhiteSpace(model.ModelJsonPath))
            psi.ArgumentList.Add(model.ModelJsonPath);

        try
        {
            var process = Process.Start(psi);
            _process = process;
            if (process is not null)
            {
                process.EnableRaisingEvents = true;
                // Bảo vệ khỏi race khi đổi model / bật lại: process CŨ bắn Exited
                // sau khi process MỚI đã được gán → không được xoá tham chiếu mới.
                // Đây là lý do UI đôi khi hiện "Overlay đang tắt" dù pet vẫn chạy.
                process.Exited += (_, _) =>
                {
                    if (ReferenceEquals(_process, process)) _process = null;
                };
            }
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("Live2DPetService/Start", ex);
            throw new InvalidOperationException($"Không khởi động được pet C#: {ex.Message}", ex);
        }

        Enqueue("show");
        ApplySettings(settings);
    }

    public void Stop()
    {
        var process = _process;
        _process = null;
        if (process is null) return;
        try
        {
            if (!process.HasExited)
            {
                Enqueue("quit");
                // Chờ pet tự thoát; nếu không thì kết thúc tiến trình.
                for (var i = 0; i < 15 && !process.HasExited; i++)
                    process.WaitForExit(100);
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("Live2DPetService/Stop", ex);
        }
        finally
        {
            process.Dispose();
        }
    }

    /// <summary>Gửi toàn bộ thiết lập hiện tại xuống pet (gọi khi người dùng chỉnh slider).</summary>
    public void ApplySettings(Live2DBotSettings settings)
    {
        if (!IsRunning) return;
        Enqueue($"scale {(int)Math.Round(settings.ScalePercent)}");
        Enqueue($"pos {(int)Math.Round(settings.PositionXPercent)} {(int)Math.Round(settings.PositionYPercent)}");
        Enqueue(settings.ClickThrough ? "clickthrough on" : "clickthrough off");
        Enqueue(settings.MouseFollowEnabled ? "mouse on" : "mouse off");
        Enqueue(settings.KeyReactionEnabled ? "keys on" : "keys off");
        Enqueue(settings.SwayEnabled ? "sway on" : "sway off");
        Enqueue(settings.PerformanceMode ? "perf on" : "perf off");
    }

    private void WriteSettingsFile(Live2DBotSettings settings)
    {
        if (PetRoot is null) return;
        try
        {
            var config = new
            {
                fps = settings.PerformanceMode ? 30 : 60,
                scalePercent = (int)Math.Round(settings.ScalePercent),
                positionXPercent = (int)Math.Round(settings.PositionXPercent),
                positionYPercent = (int)Math.Round(settings.PositionYPercent),
                clickThrough = settings.ClickThrough,
                mouseFollowEnabled = settings.MouseFollowEnabled,
                keyReactionEnabled = settings.KeyReactionEnabled,
                swayEnabled = settings.SwayEnabled,
                performanceMode = settings.PerformanceMode
            };
            File.WriteAllText(
                Path.Combine(PetRoot, "pet-settings.json"),
                JsonSerializer.Serialize(config, JsonOptions));
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("Live2DPetService/WriteSettingsFile", ex);
        }
    }

    private void Enqueue(string command) => _commands.Writer.TryWrite(command);

    private void EnsureWriter()
    {
        if (_writerTask is not null) return;
        _writerTask = Task.Run(() => WriterLoop(_cts.Token));
    }

    private async Task WriterLoop(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            string command;
            try { command = await _commands.Reader.ReadAsync(token).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }

            // Thử lại vài lần: pet có thể chưa mở pipe ngay sau khi khởi động.
            for (var attempt = 0; attempt < 8 && !token.IsCancellationRequested; attempt++)
            {
                try
                {
                    await using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
                    await client.ConnectAsync(500).ConfigureAwait(false);
                    await using var writer = new StreamWriter(client) { AutoFlush = true };
                    await writer.WriteLineAsync(command).ConfigureAwait(false);
                    break;
                }
                catch (Exception)
                {
                    await Task.Delay(150).ConfigureAwait(false);
                }
            }
        }
    }

    private static string? ResolvePetRoot()
    {
        // 1) Ban publish duoc copy canh launcher (target CopyLive2DPet khi publish).
        var beside = Path.Combine(AppContext.BaseDirectory, "Live2DPet");
        if (File.Exists(Path.Combine(beside, "AlyaPet.exe"))) return beside;

        // 2) Ban publish trong thu muc nguon. Vi tri cua launcher khac nhau giua
        //    build Debug va publish (sau them vai cap thu muc), nen di nguoc len
        //    tim thu muc goc cua repo thay vi dem co dinh "..\..".
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int depth = 0; depth < 8 && dir is not null; depth++, dir = dir.Parent)
        {
            foreach (var leaf in new[] { "Live2DPet", "publish" })
            {
                var c = Path.Combine(dir.FullName, "Live2DCSharpPet", leaf);
                if (File.Exists(Path.Combine(c, "AlyaPet.exe"))) return c;
            }
            // Truong hop launcher nam ngay trong System\Resources\bin\<...>\:
            // thu muc goc repo la cha cua "System".
            var direct = Path.Combine(dir.FullName, "Live2DPet");
            if (File.Exists(Path.Combine(direct, "AlyaPet.exe"))) return direct;
        }

        return null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        Stop();
        _cts.Cancel();
        _cts.Dispose();
        _disposed = true;
    }
}
