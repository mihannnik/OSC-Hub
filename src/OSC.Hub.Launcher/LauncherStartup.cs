namespace OSC.Hub.Launcher;

internal static class LauncherStartup
{
    public static ModuleInstallRequest? PendingInstall { get; set; }
    public static SdkInstallRequest? PendingSdkInstall { get; set; }
    public static bool TestDotNetSetup { get; set; }
    public static DotNetRuntimeStatus TestDotNetStatus { get; set; } = new(false, false, false);
}
