using System.Reflection;

namespace OSC.Hub.Launcher;

internal sealed class LauncherApplicationContext : ApplicationContext
{
    private HubProcessManager? _hub;
    private NotifyIcon? _tray;
    private readonly InstanceCoordinator _instanceCoordinator;
    private ToolStripMenuItem? _statusItem;
    private ToolStripMenuItem? _openItem;
    private ToolStripMenuItem? _restartItem;
    private readonly SynchronizationContext _uiContext;
    private bool _shuttingDown;
    private bool _cleanedUp;
    private bool _dialogOpen;

    public LauncherApplicationContext(InstanceCoordinator instanceCoordinator)
    {
        _instanceCoordinator = instanceCoordinator;
        _uiContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        Initialize();
    }

    private void Initialize()
    {
        ProtocolRegistration.RegisterIfNeeded();

        _instanceCoordinator.ActivateRequested += OnActivateRequested;
        _instanceCoordinator.ShutdownRequested += OnShutdownRequested;
        _instanceCoordinator.ModuleInstallRequested += OnModuleInstallRequested;
        _instanceCoordinator.SdkInstallRequested += OnSdkInstallRequested;
        _instanceCoordinator.RestartRequested += OnRestartRequested;

        if (LauncherStartup.TestDotNetSetup)
        {
            ShowDotNetSetupWindow(LauncherStartup.TestDotNetStatus);
            return;
        }

        if (DotNetRuntimeChecker.NeedsFrameworkCheck(HubPaths.LauncherDirectory, HubPaths.HubDirectory))
        {
            var runtimeStatus = DotNetRuntimeChecker.GetStatus();
            if (!runtimeStatus.IsSatisfied)
            {
                ShowDotNetSetupWindow(runtimeStatus);
                return;
            }
        }

        if (!HubProcessManager.HostExists(HubPaths.HubDirectory))
        {
            ShowFatalWindow(LauncherText.HostMissingTitle, LauncherText.HostMissingMessage);
            return;
        }

        if (!TryStartHub(showWindowOnFailure: true))
            return;

        SetupTray();

        if (LauncherStartup.PendingInstall is not null)
            QueueInstall(LauncherStartup.PendingInstall);

        if (LauncherStartup.PendingSdkInstall is not null)
            QueueSdkInstall(LauncherStartup.PendingSdkInstall);
    }

    private bool TryStartHub(bool showWindowOnFailure)
    {
        try
        {
            _hub?.Dispose();
            _hub = new HubProcessManager(HubPaths.HubDirectory);
            _hub.StatusChanged += OnHubStatusChanged;
            _hub.StartMonitoring();
            _hub.Start();

            for (var i = 0; i < 20 && _hub.Status is HubHostStatus.Starting; i++)
                Thread.Sleep(250);

            if (_hub.IsRunning)
                return true;

            if (!showWindowOnFailure)
                return false;

            var detail = HubProcessManager.ReadStartupFailureDetail();
            if (HubProcessManager.IsDotNetRuntimeFailureDetail(detail))
            {
                ShowDotNetSetupWindow(DotNetRuntimeChecker.GetStatus());
                return false;
            }

            ShowRetryWindow(
                LauncherText.HostStartFailedTitle,
                LauncherText.HostStartFailedMessage(detail));
            return false;
        }
        catch (FileNotFoundException)
        {
            if (showWindowOnFailure)
                ShowFatalWindow(LauncherText.HostMissingTitle, LauncherText.HostMissingMessage);
            return false;
        }
        catch (Exception ex)
        {
            if (showWindowOnFailure)
                ShowRetryWindow(
                    LauncherText.HostStartFailedTitle,
                    LauncherText.HostStartFailedMessage(ex.Message));
            return false;
        }
    }

    private void SetupTray()
    {
        _tray = new NotifyIcon
        {
            Text = LauncherText.TrayTooltip(_hub!.Status),
            Icon = LoadTrayIcon(),
            Visible = true
        };

        RebuildTrayMenu();
        _tray.MouseClick += OnTrayMouseClick;
    }

    private void RebuildTrayMenu()
    {
        if (_tray is null || _hub is null)
            return;

        var menu = new ContextMenuStrip();
        _statusItem = new ToolStripMenuItem(LauncherText.StatusText(_hub.Status)) { Enabled = false };
        menu.Items.Add(_statusItem);

        _openItem = new ToolStripMenuItem(LauncherText.OpenHub);
        _openItem.Click += (_, _) => _hub.OpenBrowser();
        _openItem.Enabled = _hub.IsRunning;
        menu.Items.Add(_openItem);

        _restartItem = new ToolStripMenuItem(LauncherText.RestartHost);
        _restartItem.Click += (_, _) => RestartHub();
        _restartItem.Enabled = _hub.Status is HubHostStatus.Stopped or HubHostStatus.Crashed;
        menu.Items.Add(_restartItem);

        menu.Items.Add(new ToolStripSeparator());

        var exitItem = new ToolStripMenuItem(LauncherText.Exit);
        exitItem.Click += (_, _) => RequestShutdown();
        menu.Items.Add(exitItem);

        _tray.ContextMenuStrip = menu;
    }

    private void OnHubStatusChanged(HubHostStatus status)
    {
        RunOnUiThread(() =>
        {
            if (_hub is null)
                return;

            if (_tray is not null)
                _tray.Text = LauncherText.TrayTooltip(status);

            if (_statusItem is not null)
                _statusItem.Text = LauncherText.StatusText(status);

            if (_openItem is not null)
                _openItem.Enabled = status is HubHostStatus.Running or HubHostStatus.External;

            if (_restartItem is not null)
                _restartItem.Enabled = status is HubHostStatus.Stopped or HubHostStatus.Crashed;

            if (status == HubHostStatus.Crashed)
                ShowCrashWindow();
        });
    }

    private void OnTrayMouseClick(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left)
            return;

        if (_hub?.IsRunning == true)
            _hub.OpenBrowser();
        else if (_hub?.Status is HubHostStatus.Stopped or HubHostStatus.Crashed)
            RestartHub();
    }

    private void OnShutdownRequested() => RunOnUiThread(() => RequestShutdown());

    private void OnActivateRequested() =>
        RunOnUiThread(() =>
        {
            if (_hub?.IsRunning == true)
                _hub.OpenBrowser();
        });

    private void OnModuleInstallRequested(ModuleInstallRequest request) =>
        RunOnUiThread(() => QueueInstall(request));

    private void OnSdkInstallRequested(SdkInstallRequest request) =>
        RunOnUiThread(() => QueueSdkInstall(request));

    private void OnRestartRequested() =>
        RunOnUiThread(RestartHub);

    private void QueueInstall(ModuleInstallRequest request)
    {
        if (_hub is null)
            return;

        _ = Task.Run(async () =>
        {
            if (!_hub.IsRunning)
            {
                for (var i = 0; i < 20 && _hub.Status is HubHostStatus.Starting; i++)
                    await Task.Delay(250);

                if (!_hub.IsRunning)
                    return;
            }

            var client = new ModuleInstallClient();
            await client.InstallAsync(request);
        });
    }

    private void QueueSdkInstall(SdkInstallRequest request)
    {
        if (_hub is null)
            return;

        _ = Task.Run(async () =>
        {
            if (!_hub.IsRunning)
            {
                for (var i = 0; i < 20 && _hub.Status is HubHostStatus.Starting; i++)
                    await Task.Delay(250);

                if (!_hub.IsRunning)
                    return;
            }

            var client = new SdkInstallClient();
            await client.InstallAsync(request);
        });
    }

    private void RestartHub()
    {
        if (_hub is null)
            return;

        try
        {
            _hub.Restart();
        }
        catch (Exception ex)
        {
            ShowRetryWindow(
                LauncherText.HostStartFailedTitle,
                LauncherText.HostStartFailedMessage(ex.Message));
        }
    }

    private void ShowCrashWindow()
    {
        if (_dialogOpen)
            return;

        _dialogOpen = true;
        try
        {
            LauncherDialogs.ShowActions(
                LauncherText.HostStartFailedTitle,
                LauncherText.HostStartFailedMessage(LauncherText.HostCrashedDetail(_hub?.LastExitCode)),
                [
                    (LauncherText.RestartHost, () => { RestartHub(); return true; }),
                    (LauncherText.Exit, () => { RequestShutdown(1); return true; })
                ]);
        }
        finally
        {
            _dialogOpen = false;
        }
    }

    private void ShowDotNetSetupWindow(DotNetRuntimeStatus status)
    {
        _dialogOpen = true;
        try
        {
            LauncherDialogs.ShowActions(
                LauncherText.DotNetMissingTitle,
                LauncherText.DotNetSetupMessage(status),
                360,
                [
                    (LauncherText.DownloadDesktopRuntime, () =>
                    {
                        DotNetRuntimeChecker.OpenDesktopRuntimeDownloadPage();
                        return false;
                    }),
                    (LauncherText.DownloadAspNetCoreRuntime, () =>
                    {
                        DotNetRuntimeChecker.OpenAspNetCoreRuntimeDownloadPage();
                        return false;
                    }),
                    (LauncherText.Ok, () => { RequestShutdown(1); return true; })
                ],
                onClose: () => RequestShutdown(1));
        }
        finally
        {
            _dialogOpen = false;
        }
    }

    private void ShowFatalWindow(string title, string message)
    {
        _dialogOpen = true;
        try
        {
            LauncherDialogs.ShowActions(
                title,
                message,
                [(LauncherText.Ok, () => { RequestShutdown(1); return true; })],
                onClose: () => RequestShutdown(1));
        }
        finally
        {
            _dialogOpen = false;
        }
    }

    private void ShowRetryWindow(string title, string message)
    {
        _dialogOpen = true;
        try
        {
            var recovered = false;
            LauncherDialogs.ShowActions(
                title,
                message,
                [
                    (LauncherText.Retry, () =>
                    {
                        if (!TryStartHub(showWindowOnFailure: true))
                            return false;

                        recovered = true;
                        if (_tray is null)
                            SetupTray();
                        else
                            RebuildTrayMenu();
                        return true;
                    }),
                    (LauncherText.Exit, () => { RequestShutdown(1); return true; })
                ],
                onClose: () =>
                {
                    if (!recovered)
                        RequestShutdown(1);
                });
        }
        finally
        {
            _dialogOpen = false;
        }
    }

    private void RequestShutdown(int exitCode = 0)
    {
        if (_shuttingDown)
            return;

        _shuttingDown = true;
        HideTray();
        Cleanup();
        ExitThread();
        Environment.Exit(exitCode);
    }

    private void HideTray()
    {
        if (_tray is null)
            return;

        _tray.MouseClick -= OnTrayMouseClick;
        _tray.Visible = false;
        _tray.ContextMenuStrip?.Dispose();
        _tray.ContextMenuStrip = null;
        _tray.Icon?.Dispose();
        _tray.Dispose();
        _tray = null;
        _statusItem = null;
        _openItem = null;
        _restartItem = null;
    }

    private void Cleanup()
    {
        if (_cleanedUp)
            return;

        _cleanedUp = true;

        _instanceCoordinator.ActivateRequested -= OnActivateRequested;
        _instanceCoordinator.ShutdownRequested -= OnShutdownRequested;
        _instanceCoordinator.ModuleInstallRequested -= OnModuleInstallRequested;
        _instanceCoordinator.SdkInstallRequested -= OnSdkInstallRequested;
        _instanceCoordinator.RestartRequested -= OnRestartRequested;

        if (_hub is not null)
        {
            _hub.StatusChanged -= OnHubStatusChanged;
            var hub = _hub;
            _hub = null;
            _ = Task.Run(hub.Dispose);
        }

        HideTray();
        _instanceCoordinator.Dispose();
    }

    protected override void ExitThreadCore()
    {
        Cleanup();
        base.ExitThreadCore();
    }

    private void RunOnUiThread(Action action) => _uiContext.Post(_ => action(), null);

    private static Icon LoadTrayIcon()
    {
        var asm = Assembly.GetExecutingAssembly();
        var name = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("tray-icon.png", StringComparison.OrdinalIgnoreCase));
        if (name is not null)
        {
            using var stream = asm.GetManifestResourceStream(name);
            if (stream is not null)
            {
                using var bitmap = new Bitmap(stream);
                using var temp = Icon.FromHandle(bitmap.GetHicon());
                return (Icon)temp.Clone();
            }
        }

        return SystemIcons.Application;
    }
}
