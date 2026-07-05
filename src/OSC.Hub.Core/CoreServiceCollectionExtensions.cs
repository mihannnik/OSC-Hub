using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OSC.Hub.Abstractions.Osc;
using OSC.Hub.Core.Configuration;
using OSC.Hub.Core.Osc;
using OSC.Hub.Core.Services;

namespace OSC.Hub.Core;

public static class CoreServiceCollectionExtensions
{
    public static IServiceCollection AddOscHubCore(this IServiceCollection services, HubSettings? settings = null)
    {
        var hubSettings = settings ?? LoadSettings();
        services.AddSingleton(Options.Create(hubSettings));
        services.AddSingleton<LiveParameterStore>();
        services.AddSingleton<IOscReader>(sp => sp.GetRequiredService<LiveParameterStore>());
        services.AddSingleton<OscListenerStatus>();
        services.AddSingleton<OscHubStatusService>();
        services.AddSingleton<OscSenderService>();
        services.AddSingleton<IOscWriter>(sp => sp.GetRequiredService<OscSenderService>());
        services.AddSingleton<OscHub>();
        services.AddSingleton<IOscHub>(sp => sp.GetRequiredService<OscHub>());
        services.AddHostedService<OscListenerService>();
        return services;
    }

    public static HubSettings LoadSettings()
    {
        try
        {
            var path = HubPaths.SettingsFile;
            if (!File.Exists(path))
                return new HubSettings();
            var json = File.ReadAllText(path);
            return System.Text.Json.JsonSerializer.Deserialize<HubSettings>(json) ?? new HubSettings();
        }
        catch
        {
            return new HubSettings();
        }
    }

    public static void SaveSettings(HubSettings settings)
    {
        Directory.CreateDirectory(HubPaths.Root);
        var json = System.Text.Json.JsonSerializer.Serialize(settings, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(HubPaths.SettingsFile, json);
    }
}
