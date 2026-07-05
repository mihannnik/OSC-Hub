using OSC.Hub.Abstractions.Modules;
using OSC.Hub.Core.Modules;
using OSC.Hub.Host.Modules;

namespace OSC.Hub.Host.Services;

public sealed class ModuleBootstrapService : IHostedService
{
    private readonly ModuleManager _modules;

    public ModuleBootstrapService(ModuleManager modules) => _modules = modules;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        var hubBase = AppContext.BaseDirectory;
        var version = typeof(IHubModule).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
        SdkUpdateApplier.EnsureInstalledManifest(hubBase, version, string.Empty);
        _modules.LoadAll();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
