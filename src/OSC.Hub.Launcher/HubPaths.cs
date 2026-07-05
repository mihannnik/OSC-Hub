namespace OSC.Hub.Launcher;

internal static class HubPaths
{
    public static string LauncherDirectory { get; private set; } = ResolveLauncherDirectory();

    public static string HubDirectory { get; private set; } = ResolveLauncherDirectory();

    public static void Initialize(string[] args)
    {
        LauncherDirectory = ResolveLauncherDirectory();

        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "--hub-dir")
            {
                HubDirectory = Path.GetFullPath(args[i + 1]);
                return;
            }
        }

        var env = Environment.GetEnvironmentVariable("OSC_HUB_HOME");
        if (!string.IsNullOrWhiteSpace(env))
            HubDirectory = Path.GetFullPath(env);
    }

    public static int GetWebPort()
    {
        try
        {
            var path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "OSC_Hub",
                "settings.json");
            if (!File.Exists(path))
                return 5055;

            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.TryGetProperty("WebPort", out var port))
                return port.GetInt32();
        }
        catch
        {
        }

        return 5055;
    }

    private static string ResolveLauncherDirectory()
    {
        if (!string.IsNullOrEmpty(Environment.ProcessPath))
        {
            var processDir = Path.GetDirectoryName(Environment.ProcessPath);
            if (!string.IsNullOrEmpty(processDir))
                return processDir;
        }

        return AppContext.BaseDirectory;
    }
}
