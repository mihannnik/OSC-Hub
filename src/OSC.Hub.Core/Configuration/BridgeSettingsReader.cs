using System.Text.Json;

namespace OSC.Hub.Core.Configuration;

public static class BridgeSettingsReader
{
    public static int RemoteClientPort
    {
        get
        {
            try
            {
                var path = Path.Combine(HubPaths.ModuleData("bridge"), "settings.json");
                if (!File.Exists(path))
                    return 5051;

                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (doc.RootElement.TryGetProperty("remoteClientPort", out var port) && port.TryGetInt32(out var value))
                    return value is > 0 and <= 65535 ? value : 5051;
            }
            catch
            {
            }

            return 5051;
        }
    }
}
