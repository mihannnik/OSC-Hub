using System.Net;
using System.Text.Json;
using OSC.Hub.Abstractions.Events;
using OSC.Hub.Abstractions.Modules;
using OSC.Hub.Core.Modules;

namespace OSC.Hub.Host.Modules;

public sealed class ModuleInstallService
{
    private const int MaxDownloadBytes = 100 * 1024 * 1024;
    private const int DownloadBufferSize = 64 * 1024;

    private readonly ModuleManager _modules;
    private readonly ModuleOperationsGate _gate;
    private readonly IHubEventBus _eventBus;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<ModuleInstallService> _logger;

    public ModuleInstallService(
        ModuleManager modules,
        ModuleOperationsGate gate,
        IHubEventBus eventBus,
        IHttpClientFactory httpClientFactory,
        ILogger<ModuleInstallService> logger)
    {
        _modules = modules;
        _gate = gate;
        _eventBus = eventBus;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public async Task<ModuleInstallResult> InstallAsync(string url, string expectedSha256, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps)
        {
            return Fail(null, "invalid_url");
        }

        if (!IsValidSha256(expectedSha256))
            return Fail(null, "invalid_sha256");

        var tempPath = Path.Combine(Path.GetTempPath(), $"oschub-install-{Guid.NewGuid():N}.hubmodule");

        try
        {
            using var _ = _gate.Acquire("install");
            await PublishAsync("ModuleOperationStarted", _gate.Snapshot());

            await DownloadAsync(uri, tempPath, ct);

            _gate.SetPhase("verifying", 75);
            await PublishProgressAsync();

            var verified = _modules.VerifyPackageFile(tempPath);
            if (verified is null)
                return await CompleteAsync(Fail(null, "invalid_package"));

            var (manifest, trust, verifyError) = verified.Value;
            _gate.SetModuleId(manifest.ModuleId);
            _gate.SetDisplayName(manifest.DisplayName);

            if (!manifest.Sha256.Equals(expectedSha256, StringComparison.OrdinalIgnoreCase))
                return await CompleteAsync(Fail(manifest.ModuleId, "expected_hash_mismatch"));

            var installed = _modules.TryGetInstalledManifest(manifest.ModuleId);
            string action;
            if (installed is not null
                && installed.Sha256.Equals(manifest.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                _gate.SetPhase("done", 100);
                await PublishProgressAsync();
                return await CompleteAsync(new ModuleInstallResult(
                    true, "already_installed", manifest.ModuleId, manifest.DisplayName,
                    manifest.Version, trust.ToString(), null));
            }

            action = installed is null ? "installed" : "updated";

            _gate.SetPhase("writing", 85);
            await PublishProgressAsync();

            if (!_modules.InstallPackageFile(tempPath, manifest))
                return await CompleteAsync(Fail(manifest.ModuleId, verifyError ?? "install_failed"));

            _gate.SetPhase("reloading", 95);
            await PublishProgressAsync();

            _gate.SetPhase("done", 100);
            await PublishProgressAsync();

            return await CompleteAsync(new ModuleInstallResult(
                true, action, manifest.ModuleId, manifest.DisplayName,
                manifest.Version, trust.ToString(),
                trust == ModuleTrustLevel.ThirdParty ? "trust_pending" : null));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Module install failed for {Url}", url);
            return await CompleteAsync(Fail(null, ex is HttpRequestException ? "download_failed" : "install_failed"));
        }
        finally
        {
            TryDelete(tempPath);
        }
    }

    private async Task DownloadAsync(Uri uri, string tempPath, CancellationToken ct)
    {
        var client = _httpClientFactory.CreateClient(nameof(ModuleInstallService));
        client.Timeout = TimeSpan.FromSeconds(120);

        using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();

        var total = response.Content.Headers.ContentLength ?? 0;
        if (total > MaxDownloadBytes)
            throw new InvalidOperationException("download_too_large");

        await using var input = await response.Content.ReadAsStreamAsync(ct);
        await using var output = File.Create(tempPath);

        var buffer = new byte[DownloadBufferSize];
        long downloaded = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, ct)) > 0)
        {
            downloaded += read;
            if (downloaded > MaxDownloadBytes)
                throw new InvalidOperationException("download_too_large");

            await output.WriteAsync(buffer.AsMemory(0, read), ct);

            var progress = total > 0
                ? (int)(downloaded * 70 / total)
                : 0;
            _gate.SetPhase("downloading", progress, downloaded, total > 0 ? total : null);
            await PublishProgressAsync();
        }
    }

    private async Task<ModuleInstallResult> CompleteAsync(ModuleInstallResult result)
    {
        _gate.SetResult(result);
        await PublishAsync("ModuleOperationFinished", result);
        return result;
    }

    private async Task PublishProgressAsync() =>
        await PublishAsync("ModuleOperationProgress", _gate.Snapshot());

    private Task PublishAsync(string eventName, object? payload) =>
        _eventBus.PublishAsync(eventName, payload);

    private static ModuleInstallResult Fail(string? moduleId, string error) =>
        new(false, null, moduleId, null, null, null, error);

    private static bool IsValidSha256(string value) =>
        value.Length == 64 && value.All(Uri.IsHexDigit);

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
        }
    }
}
