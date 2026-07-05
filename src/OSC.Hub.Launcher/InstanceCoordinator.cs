using System.IO.Pipes;

namespace OSC.Hub.Launcher;

internal sealed class InstanceCoordinator : IDisposable
{
    private const string MutexName = "OSC.Hub.Launcher.SingleInstance";
    private const string PipeName = "OSC.Hub.Launcher.IPC";

    private Mutex? _mutex;
    private CancellationTokenSource? _cts;
    private Task? _listener;

    public bool IsPrimary { get; private set; }

    public event Action? ActivateRequested;

    public event Action? ShutdownRequested;

    public event Action<ModuleInstallRequest>? ModuleInstallRequested;

    public event Action<SdkInstallRequest>? SdkInstallRequested;

    public event Action? RestartRequested;

    public static bool TrySignalPrimary(ModuleInstallRequest? install = null, SdkInstallRequest? sdkInstall = null)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(1500);
            using var writer = new StreamWriter(client) { AutoFlush = true };
            if (sdkInstall is not null)
                writer.WriteLine($"sdk|{sdkInstall.Url}|{sdkInstall.Sha256}");
            else if (install is not null)
                writer.WriteLine($"module|{install.Url}|{install.Sha256}");
            else
                writer.WriteLine("activate");
            return true;
        }
        catch
        {
            return false;
        }
    }

    public bool TryBecomePrimary()
    {
        try
        {
            _mutex = new Mutex(true, MutexName, out var created);
            if (!created && !TryTakeMutex())
            {
                _mutex.Dispose();
                _mutex = null;
                return false;
            }

            IsPrimary = true;
            _cts = new CancellationTokenSource();
            _listener = Task.Run(() => ListenLoop(_cts.Token));
            return true;
        }
        catch
        {
            return false;
        }
    }

    private bool TryTakeMutex()
    {
        try
        {
            return _mutex!.WaitOne(0);
        }
        catch (AbandonedMutexException)
        {
            return true;
        }
    }

    private void ListenLoop(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(
                    PipeName,
                    PipeDirection.In,
                    maxNumberOfServerInstances: 1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous);
                server.WaitForConnection();
                using var reader = new StreamReader(server);
                var command = reader.ReadLine();
                if (string.Equals(command, "activate", StringComparison.OrdinalIgnoreCase))
                    ActivateRequested?.Invoke();
                else if (string.Equals(command, "shutdown", StringComparison.OrdinalIgnoreCase))
                    ShutdownRequested?.Invoke();
                else if (string.Equals(command, "restart", StringComparison.OrdinalIgnoreCase))
                    RestartRequested?.Invoke();
                else if (command is not null && command.StartsWith("sdk|", StringComparison.OrdinalIgnoreCase))
                {
                    var parts = command.Split('|', 3);
                    if (parts.Length == 3)
                    {
                        SdkInstallRequested?.Invoke(new SdkInstallRequest(
                            parts[1],
                            parts[2]));
                    }
                }
                else if (command is not null && command.StartsWith("module|", StringComparison.OrdinalIgnoreCase))
                {
                    var parts = command.Split('|', 3);
                    if (parts.Length == 3)
                    {
                        ModuleInstallRequested?.Invoke(new ModuleInstallRequest(
                            parts[1],
                            parts[2],
                            null));
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                Thread.Sleep(200);
            }
        }
    }

    public void Dispose()
    {
        try
        {
            _cts?.Cancel();
            _listener?.Wait(TimeSpan.FromSeconds(2));
        }
        catch
        {
        }

        _cts?.Dispose();

        try
        {
            if (_mutex is not null)
            {
                _mutex.ReleaseMutex();
                _mutex.Dispose();
            }
        }
        catch
        {
        }
    }
}
