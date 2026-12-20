using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using System.Threading.Channels;

namespace Live2DPlugin;

/// <summary>
/// Điều khiển AlyaPet.exe (renderer Avalonia + Cubism) qua named pipe.
/// Pet là tiến trình riêng nên launcher crash thì overlay vẫn sống. Lệnh được xếp
/// hàng đợi và chỉ có một tiến trình ghi, nên thứ tự luôn đúng và lệnh gửi trước
/// khi pet mở pipe vẫn được gửi lại.
/// </summary>
public sealed class Live2DPetController : IDisposable
{
    private const string PipeName = "AlyaPetControl";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _petRoot;
    private readonly Action<string> _log;
    private readonly Channel<string> _commands = System.Threading.Channels.Channel.CreateUnbounded<string>();
    private readonly CancellationTokenSource _cts = new();
    private Process? _process;
    private Task? _writerTask;
    private bool _disposed;

    public Live2DPetController(string petRoot, Action<string> log)
    {
        _petRoot = petRoot;
        _log = log;
    }

    public string PetExePath => Path.Combine(_petRoot, "AlyaPet.exe");
    public bool HasPetExe => File.Exists(PetExePath);
    public bool HasCubismCore => File.Exists(Path.Combine(_petRoot, "Live2DCubismCore.dll"));
    public bool IsAvailable => HasPetExe && HasCubismCore;
    public bool IsRunning => _process is { HasExited: false };

    public void Start(Live2DBotModel model, Live2DBotSettings settings)
    {
        Stop();
        if (!HasPetExe)
            throw new FileNotFoundException(
                "Thiếu AlyaPet.exe trong thư mục Live2DPet của plugin. Hãy cài lại plugin từ bản đầy đủ.");

        EnsureWriter();
        WriteSettingsFile(settings);

        var psi = new ProcessStartInfo
        {
            FileName = PetExePath,
            WorkingDirectory = _petRoot,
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
                // Chỉ xoá tham chiếu nếu đây VẪN là process hiện tại: process cũ
                // thoát muộn có thể bắn Exited sau khi process mới đã được gán.
                process.Exited += (_, _) =>
                {
                    if (ReferenceEquals(_process, process)) _process = null;
                };
            }
        }
        catch (Exception ex)
        {
            _log($"Live2D/Start: {ex}");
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
                for (var i = 0; i < 15 && !process.HasExited; i++)
                    process.WaitForExit(100);
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex)
        {
            _log($"Live2D/Stop: {ex}");
        }
        finally
        {
            process.Dispose();
        }
    }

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
            File.WriteAllText(Path.Combine(_petRoot, "pet-settings.json"),
                JsonSerializer.Serialize(config, JsonOptions));
        }
        catch (Exception ex)
        {
            _log($"Live2D/WriteSettings: {ex}");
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

    public void Dispose()
    {
        if (_disposed) return;
        Stop();
        _cts.Cancel();
        _cts.Dispose();
        _disposed = true;
    }
}
