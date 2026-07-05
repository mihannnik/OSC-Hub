using OSC.Hub.Core.Configuration;
using OSC.Hub.Core.Diagnostics;

namespace OSC.Hub.Host.Middleware;

public sealed class ExceptionLoggingMiddleware(
    RequestDelegate next,
    HubSettings settings,
    ILogger<ExceptionLoggingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (Exception ex)
        {
            HubExceptionLogger.Log(
                logger,
                ex,
                "Unhandled exception during {Method} {Path}",
                context.Request.Method,
                context.Request.Path);

            if (context.Response.HasStarted)
                throw;

            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            context.Response.ContentType = "text/plain; charset=utf-8";
            await context.Response.WriteAsync(settings.Debug ? ex.ToString() : "Internal Server Error");
        }
    }
}
