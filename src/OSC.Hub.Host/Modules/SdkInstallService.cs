using System.Net;
using System.Text.Json;
using OSC.Hub.Abstractions.Events;
using OSC.Hub.Core.Configuration;
using OSC.Hub.Core.Modules;

namespace OSC.Hub.Host.Modules;

public sealed class SdkInstallService
{
    private const int MaxDownloadBytes = 50 * 1024 * 1024;
    private const int DownloadBufferSize = 64 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true, WriteIndented = true };

    private readonly SdkPackageVerifier _verifier;
    private readonly SdkInfoService _info;
    private readonly ModuleOperationsGate _gate;
    private readonly IHubEventBus _eventBus;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<SdkInstallService> _logger;
    private readonly string _hubBase;

    public SdkInstallService(
        SdkPackageVerifier verifier,
        SdkInfoService info,
        ModuleOperationsGate gate,
        IHubEventBus eventBus,
        IHttpClientFactory httpClientFactory,
        IWebHostEnvironment env,
        ILogger<SdkInstallService> logger)
    {
        _verifier = verifier;
        _info = info;
        _gate = gate;
        _eventBus = eventBus;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
        _hubBase = AppContext.BaseDirectory;
        if (string.IsNullOrEmpty(_hubBase))
            _hubBase = env.ContentRootPath;
    }

    public async Task<SdkInstallResult> InstallAsync(string url, string expectedSha256, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps)
        {
            return Fail("invalid_url");
        }

        if (!IsValidSha256(expectedSha256))
            return Fail("invalid_sha256");

        var tempPath = Path.Combine(Path.GetTempPath(), $"oschub-sdk-{Guid.NewGuid():N}.hubsdk");

        try
        {
            using var _ = _gate.Acquire("sdk", "Platform SDK", "sdk");
            await PublishAsync("SdkOperationStarted", _gate.Snapshot());

            await DownloadAsync(uri, tempPath, ct);

            _gate.SetPhase("verifying", 75);
            await PublishProgressAsync();

            var verified = _verifier.VerifyPackageFile(tempPath);
            if (verified is null)
                return await CompleteAsync(Fail("invalid_package"));

            var (manifest, verifyError) = verified.Value;
            if (verifyError is not null)
                return await CompleteAsync(Fail(verifyError));

            if (!manifest.Sha256.Equals(expectedSha256, StringComparison.OrdinalIgnoreCase))
                return await CompleteAsync(Fail("expected_hash_mismatch"));

            if (!SdkVersionComparer.IsAtLeast(SdkInfoService.GetHostVersion(), manifest.MinHostVersion))
                return await CompleteAsync(Fail("host_version_too_old"));

            var installed = _info.TryReadInstalled();
            string action;
            if (installed is not null
                && installed.Sha256.Equals(manifest.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                _gate.SetPhase("done", 100);
                await PublishProgressAsync();
                return await CompleteAsync(new SdkInstallResult(
                    true, "already_installed", manifest.Version, false, null));
            }

            action = installed is null ? "installed" : "updated";

            _gate.SetPhase("writing", 85);
            await PublishProgressAsync();

            if (!WritePendingPackage(tempPath, manifest))
                return await CompleteAsync(Fail("install_failed"));

            _gate.SetPhase("done", 100);
            await PublishProgressAsync();

            return await CompleteAsync(new SdkInstallResult(
                true, action, manifest.Version, true, null));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "SDK install failed for {Url}", url);
            return await CompleteAsync(Fail(ex is HttpRequestException ? "download_failed" : "install_failed"));
        }
        finally
        {
            TryDelete(tempPath);
        }
    }

    private bool WritePendingPackage(string packagePath, SdkPackageManifest manifest)
    {
        try
        {
            var pendingDir = HubPaths.SdkPendingDirectory(_hubBase);
            if (Directory.Exists(pendingDir))
                Directory.Delete(pendingDir, recursive: true);
            Directory.CreateDirectory(pendingDir);

            using var package = HubModulePackage.Open(packagePath);
            var dllBytes = package.ReadEntry(manifest.AssemblyFile);
            var dllPath = Path.Combine(pendingDir, manifest.AssemblyFile);
            File.WriteAllBytes(dllPath, dllBytes);
            File.WriteAllText(
                Path.Combine(pendingDir, HubModulePackage.ManifestEntryName),
                JsonSerializer.Serialize(manifest, JsonOptions));

            var pending = new SdkPendingUpdate(
                manifest.PackageId,
                manifest.Version,
                manifest.Sha256,
                manifest.AssemblyFile,
                DateTime.UtcNow);
            File.WriteAllText(HubPaths.SdkPendingUpdateFile(_hubBase), JsonSerializer.Serialize(pending, JsonOptions));
            return true;
        }
        catch
        {
            return false;
        }
    }

    private async Task DownloadAsync(Uri uri, string tempPath, CancellationToken ct)
    {
        var client = _httpClientFactory.CreateClient(nameof(SdkInstallService));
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

    private async Task<SdkInstallResult> CompleteAsync(SdkInstallResult result)
    {
        _gate.SetSdkResult(result);
        await PublishAsync("SdkOperationFinished", result);
        return result;
    }

    private async Task PublishProgressAsync() =>
        await PublishAsync("SdkOperationProgress", _gate.Snapshot());

    private Task PublishAsync(string eventName, object? payload) =>
        _eventBus.PublishAsync(eventName, payload);

    private static SdkInstallResult Fail(string error) =>
        new(false, null, null, false, error);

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
