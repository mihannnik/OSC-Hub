using Microsoft.Win32;

namespace OSC.Hub.Launcher;

internal static class ProtocolRegistration
{
    private const string ProtocolName = "oschub";

    public static void RegisterIfNeeded()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var exePath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exePath))
            return;

        exePath = Path.GetFullPath(exePath);
        var command = $"\"{exePath}\" \"%1\"";

        try
        {
            using var open = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{ProtocolName}\shell\open\command");
            var current = open?.GetValue(null) as string;
            if (string.Equals(current, command, StringComparison.OrdinalIgnoreCase))
                return;

            using var root = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{ProtocolName}");
            root?.SetValue(null, "URL:OSC Hub Protocol");
            root?.SetValue("URL Protocol", string.Empty);
            using var icon = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{ProtocolName}\DefaultIcon");
            icon?.SetValue(null, $"\"{exePath}\",0");
            open?.SetValue(null, command);
        }
        catch
        {
        }
    }
}
