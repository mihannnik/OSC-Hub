namespace OSC.Hub.Launcher;

internal enum DotNetRuntimeIssue
{
    None,
    DotNetNotInstalled,
    MissingDesktopRuntime,
    MissingHostRuntime
}

internal readonly record struct DotNetRuntimeStatus(
    bool DotNetCliFound,
    bool DesktopRuntimeInstalled,
    bool AspNetCoreRuntimeInstalled)
{
    public bool IsSatisfied =>
        DotNetCliFound
        && (!OperatingSystem.IsWindows() || DesktopRuntimeInstalled)
        && AspNetCoreRuntimeInstalled;
}

internal static class DotNetRuntimeChecker
{
    private const string WindowsX64RuntimeVersion = "9.0.17";

    public static string DesktopRuntimeDownloadUrl =>
        $"https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/{WindowsX64RuntimeVersion}/windowsdesktop-runtime-{WindowsX64RuntimeVersion}-win-x64.exe";

    public static string AspNetCoreRuntimeDownloadUrl =>
        $"https://builds.dotnet.microsoft.com/dotnet/aspnetcore/Runtime/{WindowsX64RuntimeVersion}/aspnetcore-runtime-{WindowsX64RuntimeVersion}-win-x64.exe";

    public static bool NeedsFrameworkCheck(string launcherDir, string hubDir)
    {
        if (!RuntimeConfigReader.IsSelfContained(launcherDir, "OSC.Hub.Launcher"))
            return true;

        return HubProcessManager.HostExists(hubDir)
               && !RuntimeConfigReader.IsSelfContained(hubDir, "OSC.Hub.Host");
    }

    public static DotNetRuntimeStatus GetStatus()
    {
        if (!TryListRuntimes(out var output))
            return new(false, false, false);

        return new(
            true,
            HasRuntime(output, "Microsoft.WindowsDesktop.App", "9."),
            HasRuntime(output, "Microsoft.AspNetCore.App", "9."));
    }

    public static DotNetRuntimeIssue CheckLauncher(string launcherDir)
    {
        if (RuntimeConfigReader.IsSelfContained(launcherDir, "OSC.Hub.Launcher"))
            return DotNetRuntimeIssue.None;

        var frameworks = RuntimeConfigReader.GetRequiredFrameworks(launcherDir, "OSC.Hub.Launcher");
        if (frameworks.Count == 0)
            frameworks = GetDefaultLauncherFrameworks();
        else if (OperatingSystem.IsWindows()
                 && frameworks.All(f => f.Name != "Microsoft.WindowsDesktop.App"))
            frameworks = [..frameworks, ("Microsoft.WindowsDesktop.App", "9.")];

        return CheckFrameworks(frameworks);
    }

    public static DotNetRuntimeIssue CheckHost(string hubDir)
    {
        if (!HubProcessManager.HostExists(hubDir))
            return DotNetRuntimeIssue.None;

        if (RuntimeConfigReader.IsSelfContained(hubDir, "OSC.Hub.Host"))
            return DotNetRuntimeIssue.None;

        var frameworks = RuntimeConfigReader.GetRequiredFrameworks(hubDir, "OSC.Hub.Host");
        if (frameworks.Count == 0)
            frameworks = GetDefaultHostFrameworks();

        return CheckFrameworks(frameworks) switch
        {
            DotNetRuntimeIssue.MissingDesktopRuntime => DotNetRuntimeIssue.MissingHostRuntime,
            DotNetRuntimeIssue.DotNetNotInstalled => DotNetRuntimeIssue.DotNetNotInstalled,
            _ => DotNetRuntimeIssue.None
        };
    }

    public static bool TryListRuntimes(out string output)
    {
        output = string.Empty;
        var dotnetPath = ResolveDotNetPath();
        if (dotnetPath is null)
            return false;

        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = dotnetPath,
                Arguments = "--list-runtimes",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var process = System.Diagnostics.Process.Start(psi);
            if (process is null)
                return false;

            output = process.StandardOutput.ReadToEnd();
            process.WaitForExit(5000);
            return process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public static void OpenDesktopRuntimeDownloadPage() => OpenUrl(DesktopRuntimeDownloadUrl);

    public static void OpenAspNetCoreRuntimeDownloadPage() => OpenUrl(AspNetCoreRuntimeDownloadUrl);

    public static void OpenDownloadPage(DotNetRuntimeIssue issue)
    {
        switch (issue)
        {
            case DotNetRuntimeIssue.MissingDesktopRuntime:
                OpenDesktopRuntimeDownloadPage();
                break;
            case DotNetRuntimeIssue.MissingHostRuntime:
                OpenAspNetCoreRuntimeDownloadPage();
                break;
            default:
                OpenDesktopRuntimeDownloadPage();
                OpenAspNetCoreRuntimeDownloadPage();
                break;
        }
    }

    private static DotNetRuntimeIssue CheckFrameworks(IReadOnlyList<(string Name, string VersionPrefix)> frameworks)
    {
        if (!TryListRuntimes(out var output))
            return DotNetRuntimeIssue.DotNetNotInstalled;

        if (!HasRuntime(output, "Microsoft.NETCore.App", "9."))
            return DotNetRuntimeIssue.DotNetNotInstalled;

        foreach (var (name, versionPrefix) in frameworks)
        {
            if (name == "Microsoft.NETCore.App")
                continue;

            if (!HasRuntime(output, name, versionPrefix))
            {
                return name switch
                {
                    "Microsoft.WindowsDesktop.App" => DotNetRuntimeIssue.MissingDesktopRuntime,
                    "Microsoft.AspNetCore.App" => DotNetRuntimeIssue.MissingHostRuntime,
                    _ => DotNetRuntimeIssue.MissingHostRuntime
                };
            }
        }

        return DotNetRuntimeIssue.None;
    }

    private static bool HasRuntime(string output, string name, string versionPrefix) =>
        output.Contains($"{name} {versionPrefix}", StringComparison.Ordinal);

    private static string? ResolveDotNetPath()
    {
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach (var candidate in new[]
                 {
                     Path.Combine(programFiles, "dotnet", "dotnet.exe"),
                     Path.Combine(localAppData, "Microsoft", "dotnet", "dotnet.exe")
                 })
        {
            if (File.Exists(candidate))
                return candidate;
        }

        return "dotnet";
    }

    private static void OpenUrl(string url)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch
        {
        }
    }

    private static List<(string Name, string VersionPrefix)> GetDefaultLauncherFrameworks()
    {
        var frameworks = new List<(string, string)>
        {
            ("Microsoft.NETCore.App", "9.")
        };

        if (OperatingSystem.IsWindows())
            frameworks.Add(("Microsoft.WindowsDesktop.App", "9."));

        return frameworks;
    }

    private static List<(string Name, string VersionPrefix)> GetDefaultHostFrameworks() =>
    [
        ("Microsoft.NETCore.App", "9."),
        ("Microsoft.AspNetCore.App", "9.")
    ];
}
