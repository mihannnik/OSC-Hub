using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;

namespace OSC.Hub.Launcher;

internal sealed class ModuleInstallClient
{
    public async Task<ModuleInstallResponse?> InstallAsync(ModuleInstallRequest request, CancellationToken ct = default)
    {
        if (!await WaitForHubAsync(ct))
            return null;

        OpenBrowser();

        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            var response = await client.PostAsJsonAsync(
                $"http://localhost:{HubPaths.GetWebPort()}/api/hub/modules/install",
                new { url = request.Url, sha256 = request.Sha256 },
                ct);

            if (response.StatusCode == System.Net.HttpStatusCode.Conflict)
                return new ModuleInstallResponse(false, null, null, null, null, null, "busy");

            var body = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
            if (body.ValueKind == JsonValueKind.Undefined)
                return null;

            return new ModuleInstallResponse(
                body.TryGetProperty("ok", out var ok) && ok.GetBoolean(),
                body.TryGetProperty("action", out var action) ? action.GetString() : null,
                body.TryGetProperty("moduleId", out var moduleId) ? moduleId.GetString() : null,
                body.TryGetProperty("displayName", out var displayName) ? displayName.GetString() : null,
                body.TryGetProperty("version", out var version) ? version.GetString() : null,
                body.TryGetProperty("trust", out var trust) ? trust.GetString() : null,
                body.TryGetProperty("error", out var error) ? error.GetString() : null);
        }
        catch
        {
            return null;
        }
    }

    private static async Task<bool> WaitForHubAsync(CancellationToken ct)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        for (var i = 0; i < 50; i++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var response = await client.GetAsync(
                    $"http://localhost:{HubPaths.GetWebPort()}/api/hub/debug",
                    ct);
                if (response.IsSuccessStatusCode)
                    return true;
            }
            catch
            {
            }

            await Task.Delay(200, ct);
        }

        return false;
    }

    private static void OpenBrowser()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = $"http://localhost:{HubPaths.GetWebPort()}/",
                UseShellExecute = true
            });
        }
        catch
        {
        }
    }
}

internal sealed record ModuleInstallResponse(
    bool Ok,
    string? Action,
    string? ModuleId,
    string? DisplayName,
    string? Version,
    string? Trust,
    string? Error);
