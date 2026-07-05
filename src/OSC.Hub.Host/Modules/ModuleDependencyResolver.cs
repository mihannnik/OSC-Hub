using OSC.Hub.Abstractions.Modules;
using OSC.Hub.Abstractions.VrChat;
using OSC.Hub.Abstractions.Vrcx;

namespace OSC.Hub.Host.Modules;

public sealed class ModuleDependencyResolver
{
    public void ResolveAll(
        IReadOnlyList<LoadedModuleInfo> modules,
        ModuleServiceRegistry services,
        IReadOnlySet<string>? disabledModuleIds = null)
    {
        disabledModuleIds ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var displayNames = modules.ToDictionary(m => m.Instance.Id, m => m.Manifest.DisplayName);

        foreach (var module in modules)
        {
            module.MissingDependencies.Clear();
            module.OptionalDependencies.Clear();
            module.StateReasonKey = null;

            if (disabledModuleIds.Contains(module.Instance.Id))
            {
                module.State = ModuleActivationState.Disabled;
                module.StateReasonKey = "module.inactive.disabled";
                continue;
            }

            if (module.Trust is ModuleTrustLevel.Blocked)
            {
                module.State = ModuleActivationState.Blocked;
                module.StateReasonKey = "module.blocked";
                continue;
            }

            if (module.Trust is ModuleTrustLevel.ThirdParty)
            {
                module.State = ModuleActivationState.AwaitingTrustApproval;
                module.StateReasonKey = "module.trust.pending";
                continue;
            }

            if (module.Instance.Id == "touchytails" && !OperatingSystem.IsWindows())
            {
                module.State = ModuleActivationState.UnsupportedPlatform;
                module.StateReasonKey = "module.unsupported_platform";
                continue;
            }

            module.State = ModuleActivationState.Active;
        }

        for (var pass = 0; pass < modules.Count + 1; pass++)
        {
            var changed = false;
            foreach (var module in modules)
            {
                if (module.State is ModuleActivationState.Blocked
                    or ModuleActivationState.AwaitingTrustApproval
                    or ModuleActivationState.UnsupportedPlatform
                    or ModuleActivationState.Disabled)
                    continue;

                var missing = CollectMissing(module, modules, displayNames, services);
                module.MissingDependencies.Clear();
                module.MissingDependencies.AddRange(missing);

                var newState = missing.Count == 0
                    ? ModuleActivationState.Active
                    : missing.Any(d => d.ReasonKey == "dependency.auth_required")
                        ? ModuleActivationState.WaitingForAuth
                        : ModuleActivationState.MissingDependency;

                var newKey = newState switch
                {
                    ModuleActivationState.WaitingForAuth => "module.inactive.auth_required",
                    ModuleActivationState.MissingDependency when missing.Any(d => d.ReasonKey == "dependency.vrcx_required")
                        => "module.inactive.vrcx_required",
                    ModuleActivationState.MissingDependency => "module.inactive.missing_dependencies",
                    _ => null
                };

                if (module.State != newState || module.StateReasonKey != newKey)
                    changed = true;
                module.State = newState;
                module.StateReasonKey = newKey;
            }

            if (!changed)
                break;
        }

        foreach (var module in modules)
            module.OptionalDependencies.AddRange(CollectOptional(module, modules, displayNames));
    }

    private static List<OptionalDependencyInfo> CollectOptional(
        LoadedModuleInfo module,
        IReadOnlyList<LoadedModuleInfo> modules,
        Dictionary<string, string> displayNames)
    {
        var optional = new List<OptionalDependencyInfo>();
        var byId = modules.ToDictionary(m => m.Instance.Id);

        foreach (var depId in module.Instance.OptionalModuleIds)
        {
            var available = byId.TryGetValue(depId, out var dep) && dep.State == ModuleActivationState.Active;
            optional.Add(new OptionalDependencyInfo(
                depId,
                byId.TryGetValue(depId, out var loaded) ? loaded.Manifest.DisplayName : displayNames.GetValueOrDefault(depId, depId),
                available));
        }

        return optional;
    }

    private static List<MissingDependencyInfo> CollectMissing(
        LoadedModuleInfo module,
        IReadOnlyList<LoadedModuleInfo> modules,
        Dictionary<string, string> displayNames,
        ModuleServiceRegistry services)
    {
        var missing = new List<MissingDependencyInfo>();
        var byId = modules.ToDictionary(m => m.Instance.Id);

        foreach (var depId in module.Instance.RequiredModuleIds)
        {
            if (!byId.TryGetValue(depId, out var dep))
            {
                missing.Add(new MissingDependencyInfo(depId, displayNames.GetValueOrDefault(depId, depId), "dependency.not_installed"));
                continue;
            }

            if (dep.State != ModuleActivationState.Active)
                missing.Add(new MissingDependencyInfo(depId, dep.Manifest.DisplayName, "dependency.not_active"));
        }

        if (module.Instance.RequiresVrChatAuth)
        {
            var api = services.GetService<IVrChatApiService>();
            if (api is null || api.State != VrChatAuthState.Authenticated)
                missing.Add(new MissingDependencyInfo("vrchat-api", "VRChat API", "dependency.auth_required"));
        }

        if (module.Instance.RequiresVrcxDatabase)
        {
            var db = services.GetService<IVrcxDatabaseService>();
            if (db is null || !db.IsAvailable)
                missing.Add(new MissingDependencyInfo("vrcx-db", "VRCX Database", "dependency.vrcx_required"));
        }

        return missing;
    }
}
