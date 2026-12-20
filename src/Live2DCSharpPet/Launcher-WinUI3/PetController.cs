// Dat file nay vao launcher WinUI 3 cua ban. Chi dung BCL (khong phu thuoc WinUI).
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Threading.Tasks;

public sealed class PetController
{
    const string PipeName = "AlyaPetControl";      // phai trung PetSettings.PipeName
    Process? _proc;

    public bool IsRunning => _proc is { HasExited: false };

    public void Start(string exePath)
    {
        if (IsRunning) return;
        _proc = Process.Start(new ProcessStartInfo(exePath)
        {
            WorkingDirectory = Path.GetDirectoryName(exePath)!,
            UseShellExecute = false,
        });
    }

    public Task ShowAsync() => SendAsync("show");
    public Task HideAsync() => SendAsync("hide");
    public Task ClickThroughAsync(bool on) => SendAsync(on ? "clickthrough on" : "clickthrough off");

    public async Task QuitAsync()
    {
        await SendAsync("quit");
        if (_proc is { HasExited: false } && !_proc.WaitForExit(2000)) _proc.Kill();
    }

    static async Task SendAsync(string cmd)
    {
        try
        {
            await using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            await client.ConnectAsync(1000);
            await using var w = new StreamWriter(client) { AutoFlush = true };
            await w.WriteLineAsync(cmd);
        }
        catch (Exception) { /* pet chua chay / da dong */ }
    }
}
