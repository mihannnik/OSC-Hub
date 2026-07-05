using OSC.Hub.Core.Configuration;
using OSC.Hub.Host.Modules;

namespace OSC.Hub.Host.Services;

public sealed class ModuleHotReloadService : BackgroundService
{
    private readonly ModuleManager _modules;
    private readonly ModuleOperationsGate _gate;
    private readonly HubSettings _settings;
    private readonly ILogger<ModuleHotReloadService> _logger;
    private FileSystemWatcher? _watcher;

    public ModuleHotReloadService(
        ModuleManager modules,
        ModuleOperationsGate gate,
        HubSettings settings,
        ILogger<ModuleHotReloadService> logger)
    {
        _modules = modules;
        _gate = gate;
        _settings = settings;
        _logger = logger;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_settings.ModulesHotReload)
            return Task.CompletedTask;

        var dir = _modules.ModulesDirectory;
        Directory.CreateDirectory(dir);
        _watcher = new FileSystemWatcher(dir, "*.hubmodule")
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName
        };

        var debounce = new System.Timers.Timer(500) { AutoReset = false };
        string? pending = null;
        debounce.Elapsed += (_, _) =>
        {
            if (_gate.IsLocked || pending is null)
                return;

            _logger.LogInformation("Hot reload module {File}", pending);
            _modules.ReloadModule(pending);
        };

        _watcher.Changed += (_, e) =>
        {
            pending = Path.GetFileName(e.FullPath);
            debounce.Stop();
            debounce.Start();
        };
        _watcher.Created += (_, e) =>
        {
            pending = Path.GetFileName(e.FullPath);
            debounce.Stop();
            debounce.Start();
        };
        _watcher.EnableRaisingEvents = true;
        return Task.CompletedTask;
    }

    public override void Dispose()
    {
        _watcher?.Dispose();
        base.Dispose();
    }
}
