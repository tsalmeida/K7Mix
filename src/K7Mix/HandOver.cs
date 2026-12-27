using System.IO.Pipes;
using System.Text;

namespace K7Mix;

/// <summary>
/// Carries the file a second launch was asked to open to the window that is
/// already there. Windows starts the app once more for every file double-clicked
/// in a folder; only one window plays.
/// </summary>
internal sealed class HandOver : IDisposable
{
    public const string PipeName = "K7Mix.Open";

    private readonly string _pipeName;
    private readonly CancellationTokenSource _stop = new();
    private readonly object _gate = new();
    private readonly Queue<string> _waiting = [];
    private Action<string>? _open;

    public HandOver(string pipeName = PipeName)
    {
        _pipeName = pipeName;
        _ = Task.Run(ListenAsync);
    }

    /// <summary>Where files go from now on, starting with any that came before the window was ready.</summary>
    public void Deliver(Action<string> open)
    {
        lock (_gate)
        {
            _open = open;
            while (_waiting.TryDequeue(out var path)) open(path);
        }
    }

    /// <summary>Gives a file to the instance that is listening. False when none answered in time.</summary>
    public static bool Send(string path, string pipeName = PipeName, int timeoutMs = 5000)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(timeoutMs);
            pipe.Write(Encoding.UTF8.GetBytes(path));
            return true;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private async Task ListenAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(_pipeName, PipeDirection.In,
                    NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(_stop.Token);
                using var reader = new StreamReader(pipe, Encoding.UTF8);
                var path = await reader.ReadToEndAsync(_stop.Token);
                if (path.Length == 0) continue;
                lock (_gate)
                {
                    if (_open is null) _waiting.Enqueue(path);
                    else _open(path);
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (IOException)
            {
                try { await Task.Delay(200, _stop.Token); }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    public void Dispose() => _stop.Cancel();
}
