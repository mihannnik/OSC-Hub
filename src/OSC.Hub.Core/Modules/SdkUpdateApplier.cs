using System.Text.Json;
using OSC.Hub.Core.Configuration;

namespace OSC.Hub.Core.Modules;

public static class SdkUpdateApplier
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true, WriteIndented = true };

    public static bool ApplyPending(string hubBase)
    {
        var pendingDir = HubPaths.SdkPendingDirectory(hubBase);
        var updateFile = HubPaths.SdkPendingUpdateFile(hubBase);
        if (!File.Exists(updateFile))
            return false;

        SdkPendingUpdate? pending;
        try
        {
            pending = JsonSerializer.Deserialize<SdkPendingUpdate>(File.ReadAllText(updateFile), JsonOptions);
        }
        catch
        {
            return false;
        }

        if (pending is null)
            return false;

        var sourceDll = Path.Combine(pendingDir, pending.AssemblyFile);
        if (!File.Exists(sourceDll))
            return false;

        var sdkDir = HubPaths.SdkDirectory(hubBase);
        Directory.CreateDirectory(sdkDir);

        var targetDll = Path.Combine(sdkDir, pending.AssemblyFile);
        var rootDll = Path.Combine(hubBase, pending.AssemblyFile);
        CopyReplace(sourceDll, targetDll);
        CopyReplace(sourceDll, rootDll);

        var installed = new SdkInstalledManifest(
            pending.PackageId,
            pending.Version,
            pending.Sha256,
            pending.AssemblyFile,
            DateTime.UtcNow);
        File.WriteAllText(HubPaths.SdkManifestFile(hubBase), JsonSerializer.Serialize(installed, JsonOptions));

        try
        {
            Directory.Delete(pendingDir, recursive: true);
        }
        catch
        {
        }

        return true;
    }

    public static void EnsureInstalledManifest(string hubBase, string version, string sha256)
    {
        var manifestFile = HubPaths.SdkManifestFile(hubBase);
        if (File.Exists(manifestFile))
            return;

        var sdkDir = HubPaths.SdkDirectory(hubBase);
        Directory.CreateDirectory(sdkDir);

        var dllPath = Path.Combine(sdkDir, SdkConstants.AssemblyFileName);
        if (!File.Exists(dllPath))
        {
            var rootDll = Path.Combine(hubBase, SdkConstants.AssemblyFileName);
            if (File.Exists(rootDll))
                CopyReplace(rootDll, dllPath);
        }

        if (string.IsNullOrWhiteSpace(sha256) && File.Exists(dllPath))
            sha256 = ComputeSha256(dllPath);

        var installed = new SdkInstalledManifest(
            SdkConstants.PackageId,
            version,
            sha256,
            SdkConstants.AssemblyFileName,
            DateTime.UtcNow);
        File.WriteAllText(manifestFile, JsonSerializer.Serialize(installed, JsonOptions));
    }

    private static void CopyReplace(string source, string target)
    {
        var temp = target + ".tmp";
        File.Copy(source, temp, overwrite: true);
        if (File.Exists(target))
            File.Delete(target);
        File.Move(temp, target);
    }

    public static string ComputeSha256(string path)
    {
        using var sha = System.Security.Cryptography.SHA256.Create();
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(sha.ComputeHash(fs)).ToLowerInvariant();
    }
}
