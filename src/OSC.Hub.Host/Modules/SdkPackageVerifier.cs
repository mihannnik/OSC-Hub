using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using OSC.Hub.Core.Configuration;
using OSC.Hub.Core.Modules;

namespace OSC.Hub.Host.Modules;

public sealed record SdkInstallResult(
    bool Ok,
    string? Action,
    string? Version,
    bool RequiresRestart,
    string? Error);

public sealed class SdkPackageVerifier
{
    private readonly RSA? _publisherKey;
    private readonly bool _skipSignatureCheck;
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public SdkPackageVerifier(HubSettings settings)
    {
        _skipSignatureCheck = settings.SkipModuleSignatureCheck;
        _publisherKey = TryLoadPublisherKey();
    }

    public (SdkPackageManifest Manifest, string? Error)? VerifyPackageFile(string packagePath)
    {
        try
        {
            using var package = HubModulePackage.Open(packagePath);
            if (!package.TryGetEntry(HubModulePackage.ManifestEntryName, out _))
                return null;

            var manifest = JsonSerializer.Deserialize<SdkPackageManifest>(
                package.ReadTextEntry(HubModulePackage.ManifestEntryName),
                JsonOptions);
            if (manifest is null)
                return null;

            if (!string.Equals(manifest.Kind, SdkConstants.PackageKind, StringComparison.OrdinalIgnoreCase))
                return (manifest, "invalid_package_kind");

            if (!string.Equals(manifest.PackageId, SdkConstants.PackageId, StringComparison.OrdinalIgnoreCase))
                return (manifest, "invalid_package_id");

            byte[] assemblyBytes;
            try
            {
                assemblyBytes = package.ReadEntry(manifest.AssemblyFile);
            }
            catch
            {
                return (manifest, "assembly_missing");
            }

            var hash = Convert.ToHexString(SHA256.HashData(assemblyBytes)).ToLowerInvariant();
            if (!hash.Equals(manifest.Sha256, StringComparison.OrdinalIgnoreCase))
                return (manifest, "hash_mismatch");

            if (!_skipSignatureCheck)
            {
                if (_publisherKey is null)
                    return (manifest, "signature_key_missing");

                if (!HubModulePackageSignature.VerifyFile(packagePath, _publisherKey))
                    return (manifest, "signature_invalid");
            }

            return (manifest, null);
        }
        catch
        {
            return null;
        }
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
}
