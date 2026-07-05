using OSC.Hub.Abstractions.Bridge;
using OSC.Hub.Core.Configuration;

namespace OSC.Hub.Host.Middleware;

public sealed class RemoteClientPortMiddleware
{
    private readonly RequestDelegate _next;
    private readonly BridgeRemoteHostSettings _settings;

    public RemoteClientPortMiddleware(RequestDelegate next, BridgeRemoteHostSettings settings)
    {
        _next = next;
        _settings = settings;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var remotePort = _settings.ClientPort;
        if (remotePort <= 0 || context.Connection.LocalPort != remotePort)
        {
            await _next(context);
            return;
        }

        var path = context.Request.Path.Value ?? "/";
        if (path is "/" or "")
        {
            context.Response.Redirect("/m/bridge-remote/");
            return;
        }

        if (IsAllowedRemotePath(path, context.Request.Method))
        {
            await _next(context);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status404NotFound;
    }

    private static bool IsAllowedRemotePath(string path, string method)
    {
        if (path.StartsWith("/m/bridge-remote", StringComparison.OrdinalIgnoreCase))
            return true;

        if (path.Equals("/favicon.ico", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/favicon.svg", StringComparison.OrdinalIgnoreCase))
            return true;

        const string apiPrefix = "/api/m/bridge";
        if (!path.StartsWith(apiPrefix, StringComparison.OrdinalIgnoreCase))
            return false;

        var subPath = path[apiPrefix.Length..];
        if (subPath.StartsWith("/remote", StringComparison.OrdinalIgnoreCase))
            return true;

        if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
            return false;

        return subPath.EndsWith("/power", StringComparison.OrdinalIgnoreCase)
               || subPath.EndsWith("/stop", StringComparison.OrdinalIgnoreCase);
    }
}
