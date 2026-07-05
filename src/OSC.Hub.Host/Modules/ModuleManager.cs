using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OSC.Hub.Abstractions.Modules;
using OSC.Hub.Core;
using OSC.Hub.Core.Configuration;
using OSC.Hub.Core.Diagnostics;
using OSC.Hub.Core.Modules;

namespace OSC.Hub.Host.Modules;

public sealed class ModuleContext : IModuleContext
{
    public ModuleContext(IModuleRegistry registry, IModuleServiceRegistry services, string dataDirectory, IServiceProvider hostServices)
    {
        Registry = registry;
        Services = services;
        DataDirectory = dataDirectory;
        HostServices = hostServices;
    }

    public IModuleRegistry Registry { get; }
    public IModuleServiceRegistry Services { get; }
    public string DataDirectory { get; }
    public IServiceProvider HostServices { get; }
}

public sealed class ModuleManager : IModuleRegistry, IModuleDependencyCoordinator
{
    private readonly string _modulesDir;
    private readonly ModuleTrustVerifier _trustVerifier;
    private readonly ModuleEndpointRegistry _endpointRegistry;
    private readonly ModuleServiceRegistry _serviceRegistry;
    private readonly ModuleDependencyResolver _dependencyResolver;
    private readonly IServiceProvider _hostServices;
    private readonly HubSettings _settings;
    private readonly ILogger<ModuleManager> _logger;
    private readonly List<LoadedModuleInfo> _modules = [];
    private readonly Dictionary<string, List<IHostedService>> _moduleHostedServices = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();

    public event Action? ModulesChanged;

    public string ModulesDirectory { get; }

    public ModuleManager(
        IWebHostEnvironment env,
        HubSettings settings,
        ModuleTrustStore trustStore,
        ModuleEndpointRegistry endpointRegistry,
        ModuleServiceRegistry serviceRegistry,
        IServiceProvider hostServices,
        ILogger<ModuleManager> logger)
    {
        var modulesDir = HubPaths.HubModulesDirectory(env.ContentRootPath);
        if (!Directory.Exists(modulesDir))
            modulesDir = HubPaths.HubModulesDirectory(AppContext.BaseDirectory);
        ModulesDirectory = modulesDir;
        _modulesDir = modulesDir;
        _settings = settings;
        _logger = logger;
        _trustVerifier = new ModuleTrustVerifier(trustStore, settings);
        _endpointRegistry = endpointRegistry;
        _serviceRegistry = serviceRegistry;
        _dependencyResolver = new ModuleDependencyResolver();
        _hostServices = hostServices;
    }

    public IReadOnlyList<LoadedModuleInfo> Modules
    {
        get { lock (_lock) return _modules.ToList(); }
    }

    public void LoadAll()
    {
        lock (_lock)
        {
            UnloadAllInternal();
            _serviceRegistry.Clear();
            if (!Directory.Exists(_modulesDir))
                Directory.CreateDirectory(_modulesDir);

            foreach (var packagePath in Directory.GetFiles(_modulesDir, "*.hubmodule"))
            {
                try
                {
                    var info = LoadModulePackage(packagePath);
                    if (info is not null)
                        _modules.Add(info);
                }
                catch (Exception ex)
                {
                    HubDebug.LogError(_logger, ex, "Failed to load module package {Package}", packagePath);
                }
            }

            _dependencyResolver.ResolveAll(_modules, _serviceRegistry, DisabledModuleIds());
            SyncActivationAfterResolve();
            ModulesChanged?.Invoke();
        }
    }

    public void RefreshDependencies()
    {
        lock (_lock)
        {
            if (_modules.Count == 0)
                return;

            _dependencyResolver.ResolveAll(_modules, _serviceRegistry, DisabledModuleIds());
            SyncActivationAfterResolve();
            ModulesChanged?.Invoke();
        }
    }

    public void UnloadAll()
    {
        lock (_lock)
        {
            UnloadAllInternal();
            _serviceRegistry.Clear();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            ModulesChanged?.Invoke();
        }
    }

    public void ReloadModule(string packageFileName)
    {
        lock (_lock)
        {
            var path = Path.Combine(_modulesDir, packageFileName);
            var existing = _modules.FirstOrDefault(m => m.PackagePath.Equals(path, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                DeactivateModule(existing);
                _modules.Remove(existing);
                existing.LoadContext?.Unload();
                existing.Package?.Dispose();
            }

            GC.Collect();
            GC.WaitForPendingFinalizers();

            var info = LoadModulePackage(path);
            if (info is not null)
            {
                _modules.Add(info);
                _dependencyResolver.ResolveAll(_modules, _serviceRegistry, DisabledModuleIds());
                SyncActivationAfterResolve();
            }

            ModulesChanged?.Invoke();
        }
    }

    public bool ReloadModuleById(string moduleId)
    {
        var packageFileName = ResolvePackageFileName(moduleId);
        if (packageFileName is null)
            return false;

        ReloadModule(packageFileName);
        return true;
    }

    public ModuleManifest? TryGetInstalledManifest(string moduleId)
    {
        var packagePath = ResolvePackagePath(moduleId);
        if (packagePath is null)
            return null;

        try
        {
            using var package = HubModulePackage.Open(packagePath);
            if (!package.TryGetEntry(HubModulePackage.ManifestEntryName, out _))
                return null;

            return JsonSerializer.Deserialize<ModuleManifest>(
                package.ReadTextEntry(HubModulePackage.ManifestEntryName),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch
        {
            return null;
        }
    }

    public (ModuleManifest Manifest, ModuleTrustLevel Trust, string? Error)? VerifyPackageFile(string packagePath)
    {
        try
        {
            using var package = HubModulePackage.Open(packagePath);
            if (!package.TryGetEntry(HubModulePackage.ManifestEntryName, out _))
                return null;

            var manifest = JsonSerializer.Deserialize<ModuleManifest>(
                package.ReadTextEntry(HubModulePackage.ManifestEntryName),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (manifest is null)
                return null;

            var trust = _trustVerifier.Verify(package, packagePath, manifest, out var error);
            trust = _trustVerifier.ResolveTrust(manifest.ModuleId, trust, manifest.Sha256);
            return (manifest, trust, error);
        }
        catch
        {
            return null;
        }
    }

    public bool InstallPackageFile(string sourcePath, ModuleManifest manifest)
    {
        UnloadModuleById(manifest.ModuleId);
        GC.Collect();
        GC.WaitForPendingFinalizers();

        Directory.CreateDirectory(_modulesDir);
        var targetPath = Path.Combine(_modulesDir, $"{manifest.ModuleId}.hubmodule");
        File.Copy(sourcePath, targetPath, overwrite: true);

        ReloadModule($"{manifest.ModuleId}.hubmodule");
        return true;
    }

    public bool UnloadModuleById(string moduleId)
    {
        lock (_lock)
        {
            var packageFileName = ResolvePackageFileName(moduleId);
            if (packageFileName is null)
                return false;

            var path = Path.Combine(_modulesDir, packageFileName);
            var existing = _modules.FirstOrDefault(m => m.PackagePath.Equals(path, StringComparison.OrdinalIgnoreCase));
            if (existing is null)
                return true;

            DeactivateModule(existing);
            _modules.Remove(existing);
            existing.LoadContext?.Unload();
            existing.Package?.Dispose();
            _dependencyResolver.ResolveAll(_modules, _serviceRegistry, DisabledModuleIds());
            SyncActivationAfterResolve();
            ModulesChanged?.Invoke();
            return true;
        }
    }

    private string? ResolvePackageFileName(string moduleId)
    {
        lock (_lock)
        {
            var existing = _modules.FirstOrDefault(m =>
                m.Instance.Id.Equals(moduleId, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
                return Path.GetFileName(existing.PackagePath);

            return ResolvePackagePath(moduleId) is { } path
                ? Path.GetFileName(path)
                : null;
        }
    }

    private string? ResolvePackagePath(string moduleId)
    {
        var direct = Path.Combine(_modulesDir, $"{moduleId}.hubmodule");
        if (File.Exists(direct))
            return direct;

        if (!Directory.Exists(_modulesDir))
            return null;

        foreach (var packagePath in Directory.GetFiles(_modulesDir, "*.hubmodule"))
        {
            try
            {
                using var package = HubModulePackage.Open(packagePath);
                if (!package.TryGetEntry(HubModulePackage.ManifestEntryName, out _))
                    continue;

                var manifest = JsonSerializer.Deserialize<ModuleManifest>(
                    package.ReadTextEntry(HubModulePackage.ManifestEntryName),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (manifest is not null && manifest.ModuleId.Equals(moduleId, StringComparison.OrdinalIgnoreCase))
                    return packagePath;
            }
            catch
            {
            }
        }

        return null;
    }

    public bool DeactivateModuleById(string moduleId)
    {
        lock (_lock)
        {
            var module = _modules.FirstOrDefault(m =>
                m.Instance.Id.Equals(moduleId, StringComparison.OrdinalIgnoreCase));
            if (module is null)
                return false;

            if (!ContainsDisabledModuleId(moduleId))
                _settings.DisabledModuleIds.Add(moduleId);
            SaveDisabledModules();

            if (module.ModuleServices is not null)
                DeactivateModule(module);

            _dependencyResolver.ResolveAll(_modules, _serviceRegistry, DisabledModuleIds());
            SyncActivationAfterResolve();
            ModulesChanged?.Invoke();
            return true;
        }
    }

    public bool ActivateModuleById(string moduleId)
    {
        lock (_lock)
        {
            var module = _modules.FirstOrDefault(m =>
                m.Instance.Id.Equals(moduleId, StringComparison.OrdinalIgnoreCase));
            if (module is null)
                return false;

            _settings.DisabledModuleIds.RemoveAll(id =>
                id.Equals(moduleId, StringComparison.OrdinalIgnoreCase));
            SaveDisabledModules();

            _dependencyResolver.ResolveAll(_modules, _serviceRegistry, DisabledModuleIds());
            SyncActivationAfterResolve();
            ModulesChanged?.Invoke();
            return module.State == ModuleActivationState.Active;
        }
    }

    private LoadedModuleInfo? LoadModulePackage(string packagePath)
    {
        var package = HubModulePackage.Open(packagePath);
        try
        {
            if (!package.TryGetEntry(HubModulePackage.ManifestEntryName, out _))
            {
                package.Dispose();
                return null;
            }

            var manifest = JsonSerializer.Deserialize<ModuleManifest>(
                package.ReadTextEntry(HubModulePackage.ManifestEntryName),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (manifest is null)
            {
                package.Dispose();
                return null;
            }

            var trust = _trustVerifier.Verify(package, packagePath, manifest, out var verifyError);
            trust = _trustVerifier.ResolveTrust(manifest.ModuleId, trust, manifest.Sha256);

            var alc = new PackageModuleLoadContext(manifest.ModuleId, package);
            var assemblyBytes = package.ReadEntry(manifest.AssemblyFile);
            var asm = alc.LoadFromStream(new MemoryStream(assemblyBytes));
            var moduleType = FindModuleType(asm);
            if (moduleType is null)
            {
                package.Dispose();
                return null;
            }

            var instance = (IHubModule)Activator.CreateInstance(moduleType)!;
            var info = new LoadedModuleInfo
            {
                PackagePath = packagePath,
                Package = package,
                Manifest = manifest,
                Instance = instance,
                Trust = trust,
                LoadContext = alc,
                DebugError = _settings.Debug && verifyError is not null ? verifyError : null
            };
            return info;
        }
        catch
        {
            package.Dispose();
            throw;
        }
    }

    private static Type? FindModuleType(Assembly asm)
    {
        try
        {
            return asm.GetTypes().FirstOrDefault(t =>
                typeof(IHubModule).IsAssignableFrom(t) && t is { IsInterface: false, IsAbstract: false });
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types?.FirstOrDefault(t =>
                t is not null && typeof(IHubModule).IsAssignableFrom(t) && t is { IsInterface: false, IsAbstract: false });
        }
    }

    private void ActivateModule(LoadedModuleInfo module)
    {
        module.DebugError = null;
        var dataDir = HubPaths.ModuleData(module.Instance.Id);
        Directory.CreateDirectory(dataDir);
        var ctx = new ModuleContext(this, _serviceRegistry, dataDir, _hostServices);
        var services = new ServiceCollection();
        module.Instance.ConfigureServices(services, ctx);
        module.ModuleServices = services.BuildServiceProvider();

        var hosted = module.ModuleServices.GetServices<IHostedService>().ToList();
        foreach (var service in hosted)
            service.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
        _moduleHostedServices[module.Instance.Id] = hosted;

        var builder = new ModuleEndpointBuilder(module.Instance.Id, _endpointRegistry);
        module.Instance.RegisterEndpoints(builder);
    }

    private void HandleActivationFailure(LoadedModuleInfo module, Exception ex)
    {
        if (_settings.Debug)
            module.DebugError = ex.ToString();
        HubDebug.LogError(_logger, ex, "Module {ModuleId} activation failed", module.Instance.Id);

        if (ModuleLoadFailureClassifier.IsAbstractionsSdkMismatch(ex))
        {
            module.State = ModuleActivationState.LoadError;
            module.StateReasonKey = "module.sdk_update_required";
        }
        else if (module.Instance.Id == "touchytails" && !OperatingSystem.IsWindows())
        {
            module.State = ModuleActivationState.UnsupportedPlatform;
            module.StateReasonKey = "module.unsupported_platform";
        }
        else
        {
            module.State = ModuleActivationState.LoadError;
            module.StateReasonKey = "module.load_error";
        }

        DeactivateModule(module);
    }

    private void DeactivateModule(LoadedModuleInfo module)
    {
        _endpointRegistry.ClearModule(module.Instance.Id);
        if (_moduleHostedServices.Remove(module.Instance.Id, out var hosted))
        {
            foreach (var service in hosted.AsEnumerable().Reverse())
                service.StopAsync(CancellationToken.None).GetAwaiter().GetResult();
        }

        if (module.ModuleServices is IDisposable d)
            d.Dispose();
        module.ModuleServices = null;
    }

    private HashSet<string> DisabledModuleIds() =>
        new(_settings.DisabledModuleIds, StringComparer.OrdinalIgnoreCase);

    private bool ContainsDisabledModuleId(string moduleId) =>
        _settings.DisabledModuleIds.Any(id => id.Equals(moduleId, StringComparison.OrdinalIgnoreCase));

    private void SaveDisabledModules() =>
        CoreServiceCollectionExtensions.SaveSettings(_settings);

    private void SyncActivationAfterResolve()
    {
        ActivatePendingModules();
        _dependencyResolver.ResolveAll(_modules, _serviceRegistry, DisabledModuleIds());
        ActivatePendingModules();
        DeactivateInactiveModules();
    }

    private void ActivatePendingModules()
    {
        foreach (var m in OrderModulesForActivation(_modules))
        {
            if (m.State == ModuleActivationState.Active && m.ModuleServices is null)
            {
                try
                {
                    ActivateModule(m);
                }
                catch (Exception ex)
                {
                    HandleActivationFailure(m, ex);
                }
            }
        }
    }

    private void DeactivateInactiveModules()
    {
        foreach (var m in _modules.ToList())
        {
            if (m.State != ModuleActivationState.Active && m.ModuleServices is not null)
                DeactivateModule(m);
        }
    }

    private static IEnumerable<LoadedModuleInfo> OrderModulesForActivation(IReadOnlyList<LoadedModuleInfo> modules)
    {
        var byId = modules.ToDictionary(m => m.Instance.Id, StringComparer.OrdinalIgnoreCase);
        var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<LoadedModuleInfo>();

        void Visit(string moduleId)
        {
            if (visited.Contains(moduleId))
                return;
            if (!visiting.Add(moduleId))
                return;

            if (byId.TryGetValue(moduleId, out var module))
            {
                foreach (var depId in module.Instance.RequiredModuleIds)
                    Visit(depId);
            }

            visiting.Remove(moduleId);
            visited.Add(moduleId);

            if (byId.TryGetValue(moduleId, out var m)
                && m.State == ModuleActivationState.Active
                && m.ModuleServices is null)
                result.Add(m);
        }

        foreach (var m in modules)
        {
            if (m.State == ModuleActivationState.Active && m.ModuleServices is null)
                Visit(m.Instance.Id);
        }

        return result;
    }

    private void UnloadAllInternal()
    {
        foreach (var m in _modules)
        {
            DeactivateModule(m);
            m.LoadContext?.Unload();
            m.Package?.Dispose();
            m.Package = null;
        }
        _modules.Clear();
    }

    public bool IsModuleActive(string moduleId) =>
        Modules.FirstOrDefault(m => m.Instance.Id == moduleId)?.IsActive ?? false;

    public bool IsModuleLoaded(string moduleId) =>
        Modules.Any(m => m.Instance.Id == moduleId);

    public ModuleActivationState GetModuleState(string moduleId) =>
        Modules.FirstOrDefault(m => m.Instance.Id == moduleId)?.State ?? ModuleActivationState.LoadError;

    public IReadOnlyList<ModuleDescriptor> GetAllDescriptors() =>
        Modules.Select(m => new ModuleDescriptor(
            m.Instance.Id,
            m.Manifest.DisplayName,
            $"/m/{m.Instance.Id}/",
            m.Trust,
            m.State,
            m.StateReasonKey,
            m.MissingDependencies,
            m.OptionalDependencies,
            m.Instance.RequiresVrChatAuth,
            _settings.Debug ? m.DebugError : null,
            m.Manifest.Version,
            m.Manifest.Sha256)).ToList();

    public LoadedModuleInfo? GetModule(string moduleId) =>
        Modules.FirstOrDefault(m => m.Instance.Id == moduleId);

    public IFileProvider? GetModuleUiProvider(string moduleId)
    {
        var m = GetModule(moduleId);
        if (m is null || !m.IsActive)
            return null;
        return m.Instance.GetUi().FileProvider;
    }
}
