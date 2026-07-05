using System.Diagnostics;
using System.Net.Http;
using System.Text;

using OSC.Hub.Core.Modules;

namespace OSC.Hub.Launcher;

internal enum HubHostStatus
{
    Starting,
    Running,
    Stopped,
    Crashed,
    External
}

internal sealed class HubProcessManager : IDisposable
{
    private static string HostLogPath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "OSC_Hub",
            "host.log");

    private readonly string _hubDir;
    private readonly object _sync = new();
    private readonly object _logLock = new();
    private Process? _process;
    private StreamWriter? _logWriter;
    private bool _attachedToExistingHub;
    private bool _monitoring;
    private HubHostStatus _status = HubHostStatus.Stopped;
    private int? _lastExitCode;
    private CancellationTokenSource? _monitorCts;
    private Task? _monitorTask;

    public HubProcessManager(string hubDir) => _hubDir = hubDir;

    public string HubUrl => $"http://localhost:{HubPaths.GetWebPort()}/";

    public HubHostStatus Status => _status;

    public int? LastExitCode => _lastExitCode;

    public bool IsRunning => _status is HubHostStatus.Running or HubHostStatus.External;

    public event Action<HubHostStatus>? StatusChanged;

    public static bool HostExists(string hubDir)
    {
        var hostExe = Path.Combine(hubDir, OperatingSystem.IsWindows() ? "OSC.Hub.Host.exe" : "OSC.Hub.Host");
        if (File.Exists(hostExe))
            return true;

        return File.Exists(Path.Combine(hubDir, "OSC.Hub.Host.dll"));
    }

    public void StartMonitoring()
    {
        lock (_sync)
        {
            if (_monitoring)
                return;

            _monitoring = true;
            _monitorCts = new CancellationTokenSource();
            _monitorTask = Task.Run(() => MonitorLoop(_monitorCts.Token));
        }
    }

    public void Start()
    {
        lock (_sync)
        {
            if (_process is { HasExited: false })
                return;

            SetStatus(HubHostStatus.Starting);

            if (IsHubResponding())
            {
                _attachedToExistingHub = true;
                SetStatus(HubHostStatus.External);
                return;
            }

            _attachedToExistingHub = false;
            SdkUpdateApplier.ApplyPending(_hubDir);
            var start = ResolveStartInfo();
            _process = Process.Start(start) ?? throw new InvalidOperationException("Process.Start returned null");
            _process.EnableRaisingEvents = true;
            _process.Exited += OnProcessExited;
            AttachLogging(_process);
        }
    }

    public void Restart()
    {
        lock (_sync)
        {
            StopInternal(releaseExternal: true);
            SdkUpdateApplier.ApplyPending(_hubDir);
            Start();
        }
    }

    public void Stop()
    {
        lock (_sync)
        {
            StopInternal(releaseExternal: true);
        }
    }

    public void OpenBrowser()
    {
        if (!IsHubResponding())
            return;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = HubUrl,
                UseShellExecute = true
            });
        }
        catch
        {
        }
    }

    public static string ReadStartupFailureDetail()
    {
        if (!File.Exists(HostLogPath))
            return LauncherText.HostExitedImmediatelyMessage;

        var text = File.ReadAllText(HostLogPath);
        if (text.Contains("address already in use", StringComparison.OrdinalIgnoreCase))
            return LauncherText.PortInUseMessage(HubPaths.GetWebPort());

        if (IsDotNetRuntimeFailureLog(text))
            return LauncherText.DotNetHostRuntimeMissingMessage;

        if (text.Contains("OSC.Hub.Host was not found", StringComparison.OrdinalIgnoreCase))
            return LauncherText.HostMissingMessage;

        var lines = text.Split('\n');
        for (var i = lines.Length - 1; i >= 0; i--)
        {
            var line = lines[i].Trim();
            if (line.StartsWith("Unhandled exception.", StringComparison.OrdinalIgnoreCase) && i + 1 < lines.Length)
                return lines[i + 1].Trim();
        }

        return LauncherText.HostExitedImmediatelyMessage;
    }

    public static bool IsDotNetRuntimeFailureDetail(string detail) =>
        detail.Contains("нужны две среды исполнения", StringComparison.OrdinalIgnoreCase)
        || detail.Contains("requires two .NET 9 runtimes", StringComparison.OrdinalIgnoreCase)
        || detail.Contains("You must install or update .NET", StringComparison.OrdinalIgnoreCase)
        || detail.Contains("Framework: 'Microsoft.AspNetCore.App", StringComparison.OrdinalIgnoreCase)
        || detail.Contains("Framework: 'Microsoft.WindowsDesktop.App", StringComparison.OrdinalIgnoreCase);

    private static bool IsDotNetRuntimeFailureLog(string text) =>
        text.Contains("You must install or update .NET", StringComparison.OrdinalIgnoreCase)
        || text.Contains("Framework: 'Microsoft.AspNetCore.App", StringComparison.OrdinalIgnoreCase)
        || text.Contains("Framework: 'Microsoft.WindowsDesktop.App", StringComparison.OrdinalIgnoreCase);

    public void Dispose()
    {
        _monitorCts?.Cancel();
        try
        {
            _monitorTask?.Wait(TimeSpan.FromSeconds(2));
        }
        catch
        {
        }

        _monitorCts?.Dispose();
        Stop();
    }

    private void OnProcessExited(object? sender, EventArgs e)
    {
        lock (_sync)
        {
            if (_process is null)
                return;

            _lastExitCode = _process.ExitCode;
            _process.Exited -= OnProcessExited;
            _process.Dispose();
            _process = null;
            CloseLog();

            if (_status is HubHostStatus.Starting or HubHostStatus.Running)
                SetStatus(_lastExitCode == 0 ? HubHostStatus.Stopped : HubHostStatus.Crashed);
        }
    }

    private void MonitorLoop(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                RefreshStatus();
                Thread.Sleep(2000);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                Thread.Sleep(2000);
            }
        }
    }

    private void RefreshStatus()
    {
        lock (_sync)
        {
            if (_status is HubHostStatus.Starting)
            {
                if (IsHubResponding())
                {
                    _attachedToExistingHub = false;
                    SetStatus(HubHostStatus.Running);
                    return;
                }

                if (_process is null or { HasExited: true })
                    SetStatus(_lastExitCode == 0 ? HubHostStatus.Stopped : HubHostStatus.Crashed);

                return;
            }

            if (_status is HubHostStatus.Running)
            {
                if (_process is { HasExited: true })
                {
                    _lastExitCode = _process.ExitCode;
                    _process = null;
                    SetStatus(_lastExitCode == 0 ? HubHostStatus.Stopped : HubHostStatus.Crashed);
                    return;
                }

                if (!IsHubResponding())
                    SetStatus(HubHostStatus.Crashed);

                return;
            }

            if (_status is HubHostStatus.External)
            {
                if (!IsHubResponding())
                    SetStatus(HubHostStatus.Stopped);
            }
        }
    }

    private void StopInternal(bool releaseExternal)
    {
        if (releaseExternal)
            _attachedToExistingHub = false;

        if (_attachedToExistingHub)
        {
            CloseLog();
            SetStatus(HubHostStatus.Stopped);
            return;
        }

        if (_process is null)
        {
            CloseLog();
            if (_status is not HubHostStatus.Crashed)
                SetStatus(HubHostStatus.Stopped);
            return;
        }

        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                _process.WaitForExit(5000);
            }
        }
        catch
        {
        }
        finally
        {
            _lastExitCode = _process.HasExited ? _process.ExitCode : null;
            _process.Exited -= OnProcessExited;
            _process.Dispose();
            _process = null;
            CloseLog();
            SetStatus(HubHostStatus.Stopped);
        }
    }

    private void SetStatus(HubHostStatus status)
    {
        if (_status == status)
            return;

        _status = status;
        StatusChanged?.Invoke(status);
    }

    private ProcessStartInfo ResolveStartInfo()
    {
        OpenLog();
        var start = CreateStartInfo();
        if (IsDevHubDirectory(_hubDir))
            start.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        return start;
    }

    private ProcessStartInfo CreateStartInfo()
    {
        var hostExe = Path.Combine(_hubDir, OperatingSystem.IsWindows() ? "OSC.Hub.Host.exe" : "OSC.Hub.Host");
        if (File.Exists(hostExe))
        {
            return new ProcessStartInfo
            {
                FileName = hostExe,
                WorkingDirectory = _hubDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
        }

        var hostDll = Path.Combine(_hubDir, "OSC.Hub.Host.dll");
        if (File.Exists(hostDll))
        {
            return new ProcessStartInfo
            {
                FileName = "dotnet",
                Arguments = $"\"{hostDll}\"",
                WorkingDirectory = _hubDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
        }

        throw new FileNotFoundException("OSC.Hub.Host not found", hostExe);
    }

    private static bool IsDevHubDirectory(string hubDir) =>
        hubDir.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}Debug{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);

    private static bool IsHubResponding()
    {
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            using var response = client.GetAsync($"http://localhost:{HubPaths.GetWebPort()}/api/hub/debug").GetAwaiter().GetResult();
            return response.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    private void OpenLog()
    {
        lock (_logLock)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(HostLogPath)!);
            _logWriter = new StreamWriter(HostLogPath, append: true, Encoding.UTF8) { AutoFlush = true };
            _logWriter.WriteLine($"[{DateTimeOffset.UtcNow:O}] --- Hub started ({_hubDir}) ---");
        }
    }

    private void CloseLog()
    {
        lock (_logLock)
        {
            if (_logWriter is null)
                return;

            _logWriter.WriteLine($"[{DateTimeOffset.UtcNow:O}] --- Hub stopped ---");
            _logWriter.Dispose();
            _logWriter = null;
        }
    }

    private void AttachLogging(Process process)
    {
        process.OutputDataReceived += (_, e) => WriteLogLine(e.Data);
        process.ErrorDataReceived += (_, e) => WriteLogLine(e.Data);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
    }

    private void WriteLogLine(string? line)
    {
        if (string.IsNullOrEmpty(line))
            return;

        lock (_logLock)
        {
            _logWriter?.WriteLine(line);
        }
    }
}
