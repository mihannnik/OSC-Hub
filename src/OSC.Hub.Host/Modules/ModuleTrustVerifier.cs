using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using OSC.Hub.Abstractions.Modules;
using OSC.Hub.Core.Configuration;
using OSC.Hub.Core.Modules;

namespace OSC.Hub.Host.Modules;

public sealed record ModuleManifest(
    string ModuleId,
    string DisplayName,
    string AssemblyFile,
    string Sha256,
    string Version,
    string Publisher);

public sealed class LoadedModuleInfo
{
    public required string PackagePath { get; init; }
    public HubModulePackage? Package { get; set; }
    public required ModuleManifest Manifest { get; init; }
    public required IHubModule Instance { get; init; }
    public required ModuleTrustLevel Trust { get; init; }
    public ModuleActivationState State { get; set; } = ModuleActivationState.LoadError;
    public string? StateReasonKey { get; set; }
    public string? DebugError { get; set; }
    public List<MissingDependencyInfo> MissingDependencies { get; } = [];
    public List<OptionalDependencyInfo> OptionalDependencies { get; } = [];
    public AssemblyLoadContext? LoadContext { get; set; }
    public IServiceProvider? ModuleServices { get; set; }
    public bool IsActive => State == ModuleActivationState.Active;
}

public sealed class ModuleTrustStore
{
    private readonly string _path = HubPaths.TrustFile;
    private Dictionary<string, string> _entries = new();

    public ModuleTrustStore() => Load();

    public bool IsApproved(string moduleId, string sha256) =>
        _entries.TryGetValue(moduleId, out var hash) && hash == sha256;

    public void Approve(string moduleId, string sha256)
    {
        _entries[moduleId] = sha256;
        Save();
    }

    public void Block(string moduleId)
    {
        _entries[moduleId] = "blocked";
        Save();
    }

    public bool IsBlocked(string moduleId) =>
        _entries.TryGetValue(moduleId, out var v) && v == "blocked";

    private void Load()
    {
        if (!File.Exists(_path))
            return;
        try
        {
            _entries = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_path)) ?? new();
        }
        catch
        {
            _entries = new();
        }
    }

    private void Save()
    {
        Directory.CreateDirectory(HubPaths.Root);
        File.WriteAllText(_path, JsonSerializer.Serialize(_entries, new JsonSerializerOptions { WriteIndented = true }));
    }
}

public sealed class ModuleTrustVerifier
{
    private readonly RSA? _publisherKey;
    private readonly ModuleTrustStore _trustStore;
    private readonly bool _skipSignatureCheck;

    public ModuleTrustVerifier(ModuleTrustStore trustStore, HubSettings settings)
    {
        _trustStore = trustStore;
        _skipSignatureCheck = settings.SkipModuleSignatureCheck;
        _publisherKey = TryLoadPublisherKey();
    }

    public ModuleTrustLevel Verify(HubModulePackage package, string packagePath, ModuleManifest manifest, out string? error)
    {
        error = null;
        byte[] assemblyBytes;
        try
        {
            assemblyBytes = package.ReadEntry(manifest.AssemblyFile);
        }
        catch
        {
            error = "assembly_missing";
            return ModuleTrustLevel.ThirdParty;
        }

        var hash = Convert.ToHexString(SHA256.HashData(assemblyBytes)).ToLowerInvariant();
        if (!hash.Equals(manifest.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            error = "hash_mismatch";
            return ModuleTrustLevel.ThirdParty;
        }

        if (_skipSignatureCheck)
            return ModuleTrustLevel.TrustedPublisher;

        if (_publisherKey is null)
            return ModuleTrustLevel.ThirdParty;

        if (HubModulePackageSignature.VerifyFile(packagePath, _publisherKey))
            return ModuleTrustLevel.TrustedPublisher;

        return ModuleTrustLevel.ThirdParty;
    }

    public ModuleTrustLevel ResolveTrust(string moduleId, ModuleTrustLevel initial, string sha256)
    {
        if (_trustStore.IsApproved(moduleId, sha256))
            return ModuleTrustLevel.UserApproved;
        if (_trustStore.IsBlocked(moduleId))
            return ModuleTrustLevel.Blocked;
        return initial;
    }

    private static RSA? TryLoadPublisherKey()
    {
        var asm = Assembly.GetExecutingAssembly();
        var name = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("publisher.pub.pem"));
        if (name is null)
            return null;
        using var stream = asm.GetManifestResourceStream(name);
        if (stream is null)
            return null;
        var rsa = RSA.Create();
        using var reader = new StreamReader(stream);
        rsa.ImportFromPem(reader.ReadToEnd());
        return rsa;
    }

    public static string ComputeSha256(string path)
    {
        using var sha = SHA256.Create();
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(sha.ComputeHash(fs)).ToLowerInvariant();
    }
}
