namespace OSC.Hub.Launcher;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        HubPaths.Initialize(args);
        ParseTestFlags(args);
        foreach (var arg in args)
        {
            var sdkInstall = SdkProtocolParser.TryParse(arg);
            if (sdkInstall is not null)
            {
                LauncherStartup.PendingSdkInstall = sdkInstall;
                break;
            }

            var install = ModuleProtocolParser.TryParse(arg);
            if (install is null)
                continue;

            LauncherStartup.PendingInstall = install;
            break;
        }

        var coordinator = new InstanceCoordinator();
        if (!coordinator.TryBecomePrimary())
        {
            InstanceCoordinator.TrySignalPrimary(LauncherStartup.PendingInstall, LauncherStartup.PendingSdkInstall);
            coordinator.Dispose();
            return;
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new LauncherApplicationContext(coordinator));
    }

    private static void ParseTestFlags(string[] args)
    {
        if (string.Equals(Environment.GetEnvironmentVariable("OSC_HUB_TEST_DOTNET_SETUP"), "1", StringComparison.Ordinal))
            LauncherStartup.TestDotNetSetup = true;

        foreach (var arg in args)
        {
            if (string.Equals(arg, "--test-dotnet-setup", StringComparison.OrdinalIgnoreCase))
            {
                LauncherStartup.TestDotNetSetup = true;
                continue;
            }

            if (!arg.StartsWith("--test-dotnet-setup=", StringComparison.OrdinalIgnoreCase))
                continue;

            LauncherStartup.TestDotNetSetup = true;
            var value = arg["--test-dotnet-setup=".Length..];
            LauncherStartup.TestDotNetStatus = value.ToLowerInvariant() switch
            {
                "desktop" => new DotNetRuntimeStatus(true, false, true),
                "aspnet" => new DotNetRuntimeStatus(true, true, false),
                "none" => new DotNetRuntimeStatus(false, false, false),
                _ => new DotNetRuntimeStatus(true, false, false)
            };
        }
    }
}
