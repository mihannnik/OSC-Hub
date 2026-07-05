using System.Globalization;
using System.Net;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.SignalR;
using OSC.Hub.Abstractions.Bridge;
using OSC.Hub.Abstractions.Events;
using OSC.Hub.Abstractions.Modules;
using OSC.Hub.Core;
using OSC.Hub.Core.Configuration;
using OSC.Hub.Core.Diagnostics;
using OSC.Hub.Core.Osc;
using OSC.Hub.Host.Events;
using OSC.Hub.Host.SignalR;
using OSC.Hub.Host.Middleware;
using OSC.Hub.Host.Modules;
using OSC.Hub.Host.Services;

var builder = WebApplication.CreateBuilder(args);

SQLitePCL.Batteries_V2.Init();

builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
builder.Logging.AddFilter("Microsoft.AspNetCore.Routing.EndpointMiddleware", LogLevel.Warning);
builder.Logging.AddFilter("Microsoft.AspNetCore.Http.Result", LogLevel.Warning);

#if DEBUG
builder.Logging.SetMinimumLevel(LogLevel.Debug);
#endif

var hubSettings = CoreServiceCollectionExtensions.LoadSettings();
hubSettings.Debug = HubDebug.Enabled || builder.Environment.IsDevelopment();
HubExceptionLogger.Configure(hubSettings.Debug);

if (builder.Environment.IsDevelopment())
{
    hubSettings.ModulesHotReload = true;
}

#if DEBUG
hubSettings.SkipModuleSignatureCheck = builder.Environment.IsDevelopment();
#else
hubSettings.SkipModuleSignatureCheck = false;
#endif

var remoteClientPort = BridgeSettingsReader.RemoteClientPort;
var listenUrls = new List<string> { $"http://{hubSettings.ListenHost}:{hubSettings.WebPort}" };
if (remoteClientPort > 0 && remoteClientPort != hubSettings.WebPort)
    listenUrls.Add($"http://{hubSettings.ListenHost}:{remoteClientPort}");
builder.WebHost.UseUrls(listenUrls.ToArray());

builder.Services.AddSingleton(hubSettings);
builder.Services.AddSingleton(new BridgeRemoteHostSettings { ClientPort = remoteClientPort });
builder.Services.AddOscHubCore(hubSettings);
builder.Services.AddLocalization();
builder.Services.AddSignalR();
builder.Services.AddSingleton<IHubEventBus, HubEventBus>();
builder.Services.AddSingleton<ModuleTrustStore>();
builder.Services.AddSingleton<ModuleEndpointRegistry>();
builder.Services.AddSingleton<IModuleEndpointRegistry>(sp => sp.GetRequiredService<ModuleEndpointRegistry>());
builder.Services.AddSingleton<ModuleServiceRegistry>();
builder.Services.AddSingleton<IModuleServiceRegistry>(sp => sp.GetRequiredService<ModuleServiceRegistry>());
builder.Services.AddSingleton<ModuleOperationsGate>();
builder.Services.AddSingleton<ModuleInstallService>();
builder.Services.AddHttpClient(nameof(ModuleInstallService));
builder.Services.AddSingleton<SdkPackageVerifier>();
builder.Services.AddSingleton<SdkInfoService>();
builder.Services.AddSingleton<SdkInstallService>();
builder.Services.AddHttpClient(nameof(SdkInstallService));
builder.Services.AddSingleton<ModuleManager>();
builder.Services.AddSingleton<IModuleRegistry>(sp => sp.GetRequiredService<ModuleManager>());
builder.Services.AddSingleton<IModuleDependencyCoordinator>(sp => sp.GetRequiredService<ModuleManager>());
builder.Services.AddSingleton<ModuleApiDispatcher>();
builder.Services.AddHostedService<ModuleHotReloadService>();
builder.Services.AddHostedService<ModuleBootstrapService>();

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

var app = builder.Build();

app.UseMiddleware<ExceptionLoggingMiddleware>();
app.UseMiddleware<RemoteClientPortMiddleware>();

app.UseRequestLocalization(options =>
{
    var supported = new[] { "en", "ru" };
    options.SetDefaultCulture(hubSettings.DefaultCulture);
    options.AddSupportedCultures(supported);
    options.AddSupportedUICultures(supported);
    options.RequestCultureProviders.Insert(0, new CookieRequestCultureProvider());
});

app.MapHub<EventsHub>("/hubs/events");
app.MapHub<EventsHub>("/hubs/bridge");
app.MapHub<EventsHub>("/hubs/touchy");

app.MapGet("/api/hub/modules", (ModuleManager modules) =>
    Results.Json(modules.GetAllDescriptors()));

app.MapGet("/api/hub/modules/operations", (ModuleOperationsGate gate) =>
    Results.Json(gate.Snapshot()));

app.MapGet("/api/hub/modules/{moduleId}/info", (ModuleManager modules, string moduleId) =>
{
    var manifest = modules.TryGetInstalledManifest(moduleId);
    if (manifest is null)
        return Results.Json(new { installed = false });

    return Results.Json(new
    {
        installed = true,
        moduleId = manifest.ModuleId,
        displayName = manifest.DisplayName,
        version = manifest.Version,
        sha256 = manifest.Sha256
    });
});

app.MapPost("/api/hub/modules/install", async (
    HttpContext ctx,
    ModuleInstallService install,
    ModuleOperationsGate gate) =>
{
    if (!HubModuleApi.IsLoopback(ctx))
        return Results.Forbid();

    if (gate.IsLocked)
        return HubModuleApi.ConflictIfLocked(gate)!;

    var body = await ctx.Request.ReadFromJsonAsync<ModuleInstallRequest>();
    if (body is null || string.IsNullOrWhiteSpace(body.Url) || string.IsNullOrWhiteSpace(body.Sha256))
        return Results.BadRequest(new { ok = false, error = "invalid_request" });

    var result = await install.InstallAsync(body.Url, body.Sha256, ctx.RequestAborted);
    return result.Ok
        ? Results.Ok(new
        {
            ok = true,
            action = result.Action,
            moduleId = result.ModuleId,
            displayName = result.DisplayName,
            version = result.Version,
            trust = result.Trust,
            error = result.Error
        })
        : Results.Json(new
        {
            ok = false,
            error = result.Error,
            moduleId = result.ModuleId
        }, statusCode: StatusCodes.Status400BadRequest);
});

app.MapGet("/api/hub/sdk/info", (SdkInfoService sdk) =>
{
    var info = sdk.GetInfo();
    return Results.Json(new
    {
        hostVersion = info.HostVersion,
        sdkVersion = info.SdkVersion,
        sha256 = info.Sha256,
        pendingVersion = info.PendingVersion,
        pendingSha256 = info.PendingSha256,
        requiresRestart = info.RequiresRestart
    });
});

app.MapPost("/api/hub/sdk/install", async (
    HttpContext ctx,
    SdkInstallService install,
    ModuleOperationsGate gate) =>
{
    if (!HubModuleApi.IsLoopback(ctx))
        return Results.Forbid();

    if (gate.IsLocked)
        return HubModuleApi.ConflictIfLocked(gate)!;

    var body = await ctx.Request.ReadFromJsonAsync<SdkInstallRequestBody>();
    if (body is null || string.IsNullOrWhiteSpace(body.Url) || string.IsNullOrWhiteSpace(body.Sha256))
        return Results.BadRequest(new { ok = false, error = "invalid_request" });

    var result = await install.InstallAsync(body.Url, body.Sha256, ctx.RequestAborted);
    return result.Ok
        ? Results.Ok(new
        {
            ok = true,
            action = result.Action,
            version = result.Version,
            requiresRestart = result.RequiresRestart,
            error = result.Error
        })
        : Results.Json(new
        {
            ok = false,
            error = result.Error
        }, statusCode: StatusCodes.Status400BadRequest);
});

app.MapPost("/api/hub/sdk/restart", (HttpContext ctx, IHostApplicationLifetime lifetime) =>
{
    if (!HubModuleApi.IsLoopback(ctx))
        return Results.Forbid();

    _ = Task.Run(async () =>
    {
        LauncherIpcClient.TrySignalRestart();
        await Task.Delay(300);
        lifetime.StopApplication();
    });

    return Results.Ok(new { ok = true });
});

app.MapGet("/api/hub/debug", (HubSettings settings) =>
    Results.Json(new
    {
        enabled = settings.Debug,
        logFile = HubPaths.LogFile,
        hostLogFile = HubPaths.HostLogFile
    }));

app.MapPost("/api/hub/modules/reload", (ModuleManager modules, ModuleOperationsGate gate) =>
{
    if (HubModuleApi.ConflictIfLocked(gate) is { } conflict)
        return conflict;

    modules.LoadAll();
    return Results.Ok(new { ok = true });
});

app.MapPost("/api/hub/modules/unload", (ModuleManager modules, ModuleOperationsGate gate) =>
{
    if (HubModuleApi.ConflictIfLocked(gate) is { } conflict)
        return conflict;

    modules.UnloadAll();
    return Results.Ok(new { ok = true, modulesDirectory = modules.ModulesDirectory });
});

app.MapPost("/api/hub/modules/{moduleId}/reload", (ModuleManager modules, ModuleOperationsGate gate, string moduleId) =>
{
    if (HubModuleApi.ConflictIfLocked(gate) is { } conflict)
        return conflict;

    return modules.ReloadModuleById(moduleId)
        ? Results.Ok(new { ok = true })
        : Results.NotFound(new { ok = false, error = "module_not_found" });
});

app.MapPost("/api/hub/modules/{moduleId}/deactivate", (ModuleManager modules, ModuleOperationsGate gate, string moduleId) =>
{
    if (HubModuleApi.ConflictIfLocked(gate) is { } conflict)
        return conflict;

    return modules.DeactivateModuleById(moduleId)
        ? Results.Ok(new { ok = true })
        : Results.NotFound(new { ok = false, error = "module_not_found" });
});

app.MapPost("/api/hub/modules/{moduleId}/activate", (ModuleManager modules, ModuleOperationsGate gate, string moduleId) =>
{
    if (HubModuleApi.ConflictIfLocked(gate) is { } conflict)
        return conflict;

    return modules.ActivateModuleById(moduleId)
        ? Results.Ok(new { ok = true })
        : Results.Json(new { ok = false, error = "module_not_active" }, statusCode: 409);
});

app.MapGet("/api/hub/osc/status", (OSC.Hub.Core.Services.OscHubStatusService status) =>
    Results.Json(status.Snapshot()));

app.MapPost("/api/hub/shutdown", (HttpContext ctx, IHostApplicationLifetime lifetime) =>
{
    if (ctx.Connection.RemoteIpAddress is { } remote && !IPAddress.IsLoopback(remote))
        return Results.Forbid();

    _ = Task.Run(async () =>
    {
        await Task.Delay(300);
        LauncherIpcClient.TrySignalShutdown();
        lifetime.StopApplication();
    });

    return Results.Ok(new { ok = true });
});

app.MapPost("/api/hub/settings/culture", async (HttpContext ctx) =>
{
    var body = await ctx.Request.ReadFromJsonAsync<Dictionary<string, string>>();
    var culture = body?.GetValueOrDefault("culture") ?? "ru";
    ctx.Response.Cookies.Append(
        CookieRequestCultureProvider.DefaultCookieName,
        CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(culture)),
        new CookieOptions { Expires = DateTimeOffset.UtcNow.AddYears(1) });
    return Results.Ok();
});

app.MapPost("/api/hub/trust/approve", (ModuleManager modules, ModuleTrustStore trust, ModuleOperationsGate gate, HttpContext ctx) =>
{
    if (HubModuleApi.ConflictIfLocked(gate) is { } conflict)
        return conflict;

    var moduleId = ctx.Request.Query["moduleId"].ToString();
    var module = modules.GetModule(moduleId);
    if (module is null)
        return Results.NotFound();
    trust.Approve(moduleId, module.Manifest.Sha256);
    modules.LoadAll();
    return Results.Ok();
});

app.MapPost("/api/hub/trust/block", (ModuleManager modules, ModuleTrustStore trust, ModuleOperationsGate gate, HttpContext ctx) =>
{
    if (HubModuleApi.ConflictIfLocked(gate) is { } conflict)
        return conflict;

    var moduleId = ctx.Request.Query["moduleId"].ToString();
    trust.Block(moduleId);
    modules.LoadAll();
    return Results.Ok();
});

app.Map("/api/m/{moduleId}/{**path}", async (HttpContext ctx, string moduleId, ModuleApiDispatcher dispatcher) =>
{
    await dispatcher.InvokeAsync(ctx, moduleId);
});

app.UseDefaultFiles();
app.UseStaticFiles();

app.Map("/m/{moduleId}", ServeModuleUi);
app.Map("/m/{moduleId}/{**path}", ServeModuleUi);

app.MapFallbackToFile("index.html");

var moduleManager = app.Services.GetRequiredService<ModuleManager>();
var eventBus = app.Services.GetRequiredService<IHubEventBus>();
moduleManager.ModulesChanged += () => _ = eventBus.PublishAsync("ModulesChanged");

app.Run();

static async Task ServeModuleUi(HttpContext ctx, string moduleId, ModuleManager modules)
{
    var provider = modules.GetModuleUiProvider(moduleId);
    if (provider is null)
    {
        ctx.Response.StatusCode = 404;
        return;
    }

    var path = ctx.Request.Path.Value ?? "/";
    var prefix = $"/m/{moduleId}";
    var subPath = path.Length > prefix.Length ? path[prefix.Length..] : "/";
    if (string.IsNullOrEmpty(subPath) || subPath == "/")
        subPath = "/index.html";

    var file = provider.GetFileInfo(subPath);
    if (!file.Exists)
    {
        file = provider.GetFileInfo("/index.html");
        if (!file.Exists)
        {
            ctx.Response.StatusCode = 404;
            return;
        }
    }

    await WriteModuleFileAsync(ctx, file);
}

static async Task WriteModuleFileAsync(HttpContext ctx, Microsoft.Extensions.FileProviders.IFileInfo file)
{
    ctx.Response.ContentType = GetContentType(file.Name);
    if (!string.IsNullOrEmpty(file.PhysicalPath) && File.Exists(file.PhysicalPath))
    {
        await ctx.Response.SendFileAsync(file.PhysicalPath);
        return;
    }

    await using var stream = file.CreateReadStream();
    await stream.CopyToAsync(ctx.Response.Body);
}

static string GetContentType(string name) => Path.GetExtension(name).ToLowerInvariant() switch
{
    ".html" => "text/html",
    ".js" => "application/javascript",
    ".css" => "text/css",
    ".json" => "application/json",
    ".svg" => "image/svg+xml",
    ".png" => "image/png",
    _ => "application/octet-stream"
};
