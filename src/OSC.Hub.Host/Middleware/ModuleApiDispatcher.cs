using OSC.Hub.Abstractions.Modules;
using OSC.Hub.Core.Configuration;
using OSC.Hub.Core.Diagnostics;
using OSC.Hub.Host.Modules;
using Microsoft.Extensions.Logging;

namespace OSC.Hub.Host.Middleware;

public sealed class ModuleApiDispatcher
{
    private readonly ModuleEndpointRegistry _registry;
    private readonly HubSettings _settings;
    private readonly ILogger<ModuleApiDispatcher> _logger;

    public ModuleApiDispatcher(
        ModuleEndpointRegistry registry,
        HubSettings settings,
        ILogger<ModuleApiDispatcher> logger)
    {
        _registry = registry;
        _settings = settings;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context, string moduleId)
    {
        var path = context.Request.Path.Value ?? "/";
        var prefix = $"/api/m/{moduleId}";
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = 404;
            return;
        }

        var subPath = path[prefix.Length..];
        if (string.IsNullOrEmpty(subPath))
            subPath = "/";

        if (!_registry.TryGetHandler(moduleId, context.Request.Method, subPath, context, out var handler) || handler is null)
        {
            context.Response.StatusCode = 404;
            return;
        }

        try
        {
            var response = await handler(context);
            context.Response.StatusCode = response.StatusCode;
            switch (response)
            {
                case JsonModuleResponse json:
                    context.Response.ContentType = "application/json";
                    await context.Response.WriteAsJsonAsync(json.Body);
                    break;
                case TextModuleResponse text:
                    context.Response.ContentType = "text/plain; charset=utf-8";
                    await context.Response.WriteAsync(text.Body);
                    break;
                case EmptyModuleResponse:
                    break;
            }
        }
        catch (Exception ex)
        {
            HubExceptionLogger.Log(
                _logger,
                ex,
                "Module API error {ModuleId} {Method} {Path}",
                moduleId,
                context.Request.Method,
                subPath);

            if (context.Response.HasStarted)
                throw;

            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            context.Response.ContentType = "text/plain; charset=utf-8";
            await context.Response.WriteAsync(_settings.Debug ? ex.ToString() : "Internal Server Error");
        }
    }
}
