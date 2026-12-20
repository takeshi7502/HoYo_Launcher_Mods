using System;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Threading.Tasks;

namespace AlyaPet;

/// <summary>Server named pipe doc lenh tu launcher: show | hide | quit | clickthrough on|off.</summary>
public sealed class PetPipe : IDisposable
{
    readonly CancellationTokenSource _cts = new();
    public event Action<string>? Command;

    public void Start() => Task.Run(Loop);

    async Task Loop()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(PetSettings.PipeName, PipeDirection.In,
                    1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                await server.WaitForConnectionAsync(_cts.Token);
                using var reader = new StreamReader(server);
                string? line;
                while ((line = await reader.ReadLineAsync(_cts.Token)) != null)
                    Command?.Invoke(line.Trim().ToLowerInvariant());
            }
            catch (OperationCanceledException) { break; }
            catch { await Task.Delay(500); }
        }
    }

    public void Dispose() => _cts.Cancel();
}
