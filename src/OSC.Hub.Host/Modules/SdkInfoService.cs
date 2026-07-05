using System.Reflection;
using System.Text.Json;
using OSC.Hub.Core.Configuration;
using OSC.Hub.Core.Modules;

namespace OSC.Hub.Host.Modules;

public sealed class SdkInfoService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private readonly string _hubBase;

    public SdkInfoService(IWebHostEnvironment env)
    {
        _hubBase = AppContext.BaseDirectory;
        if (string.IsNullOrEmpty(_hubBase))
            _hubBase = env.ContentRootPath;
    }

    public SdkInfoSnapshot GetInfo()
    {
        var installed = TryReadInstalled();
        var pending = TryReadPending();
        return new SdkInfoSnapshot(
            GetHostVersion(),
            installed?.Version,
            installed?.Sha256,
            pending?.Version,
            pending?.Sha256,
            pending is not null);
    }

    public SdkInstalledManifest? TryReadInstalled()
    {
        var path = HubPaths.SdkManifestFile(_hubBase);
        if (!File.Exists(path))
            return null;

        try
        {
            return JsonSerializer.Deserialize<SdkInstalledManifest>(File.ReadAllText(path), JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public SdkPendingUpdate? TryReadPending()
    {
        var path = HubPaths.SdkPendingUpdateFile(_hubBase);
        if (!File.Exists(path))
            return null;

        try
        {
            return JsonSerializer.Deserialize<SdkPendingUpdate>(File.ReadAllText(path), JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public static string GetHostVersion()
    {
        var asm = Assembly.GetExecutingAssembly();
        var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
            return info.Split('+')[0];
        return asm.GetName().Version?.ToString(3) ?? "0.0.0";
    }
}

public sealed record SdkInfoSnapshot(
    string HostVersion,
    string? SdkVersion,
    string? Sha256,
    string? PendingVersion,
    string? PendingSha256,
    bool RequiresRestart);
