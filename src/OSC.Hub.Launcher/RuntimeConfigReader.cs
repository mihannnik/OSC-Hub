using System.Text.Json;

namespace OSC.Hub.Launcher;

internal static class RuntimeConfigReader
{
    public static bool IsSelfContained(string directory, string assemblyName)
    {
        var path = Path.Combine(directory, $"{assemblyName}.runtimeconfig.json");
        if (!File.Exists(path))
            return false;

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (!doc.RootElement.TryGetProperty("runtimeOptions", out var options))
                return false;

            return options.TryGetProperty("includedFrameworks", out var frameworks)
                && frameworks.GetArrayLength() > 0;
        }
        catch
        {
            return false;
        }
    }

    public static IReadOnlyList<(string Name, string VersionPrefix)> GetRequiredFrameworks(string directory, string assemblyName)
    {
        var path = Path.Combine(directory, $"{assemblyName}.runtimeconfig.json");
        if (!File.Exists(path))
            return [];

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (!doc.RootElement.TryGetProperty("runtimeOptions", out var options))
                return [];

            if (options.TryGetProperty("includedFrameworks", out var included) && included.GetArrayLength() > 0)
                return [];

            if (!options.TryGetProperty("frameworks", out var frameworks))
                return [];

            var result = new List<(string, string)>();
            foreach (var framework in frameworks.EnumerateArray())
            {
                if (!framework.TryGetProperty("name", out var nameProp))
                    continue;

                var name = nameProp.GetString();
                if (string.IsNullOrEmpty(name))
                    continue;

                var version = framework.TryGetProperty("version", out var versionProp)
                    ? versionProp.GetString() ?? "9."
                    : "9.";
                var majorPrefix = version.Split('.')[0] + ".";
                result.Add((name, majorPrefix));
            }

            return result;
        }
        catch
        {
            return [];
        }
    }
}
