using OSC.Hub.Core.Diagnostics;

namespace OSC.Hub.Core.Configuration;

public sealed class HubSettings
{
    public bool Debug { get; set; } = HubDebug.Enabled;
    public int WebPort { get; set; } = 5055;
    public string ListenHost { get; set; } = "localhost";
    public int OscListenPort { get; set; } = 9001;
    public string OscSendHost { get; set; } = "127.0.0.1";
    public int OscSendPort { get; set; } = 9000;
    public string DefaultCulture { get; set; } = "ru";
    public bool ModulesHotReload { get; set; }
    public bool SkipModuleSignatureCheck { get; set; }
    public List<string> DisabledModuleIds { get; set; } = [];
}

public static class HubPaths
{
    public static string Root =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OSC_Hub");

    public static string SettingsFile => Path.Combine(Root, "settings.json");
    public static string TrustFile => Path.Combine(Root, "trust.json");
    public static string LogFile => Path.Combine(Root, "hub.log");
    public static string HostLogFile => Path.Combine(Root, "host.log");
    public static string HubModulesDirectory(string basePath) => Path.Combine(basePath, "hubmodules");
    public static string SdkDirectory(string basePath) => Path.Combine(basePath, "sdk");
    public static string SdkPendingDirectory(string basePath) => Path.Combine(SdkDirectory(basePath), "pending");
    public static string SdkManifestFile(string basePath) => Path.Combine(SdkDirectory(basePath), "manifest.json");
    public static string SdkPendingUpdateFile(string basePath) => Path.Combine(SdkPendingDirectory(basePath), "update.json");
    public static string ModuleData(string moduleId) => Path.Combine(Root, "modules", moduleId);
}

public static class SdkConstants
{
    public const string AssemblyFileName = "OSC.Hub.Abstractions.dll";
    public const string PackageId = "osc-hub-abstractions";
    public const string PackageKind = "sdk";
}
