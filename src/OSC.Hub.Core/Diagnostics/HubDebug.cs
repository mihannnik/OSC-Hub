using Microsoft.Extensions.Logging;

namespace OSC.Hub.Core.Diagnostics;

public static class HubDebug
{
#if DEBUG
    public const bool Enabled = true;
#else
    public const bool Enabled = false;
#endif

    public static void LogError(ILogger logger, Exception ex, string message, params object[] args) =>
        HubExceptionLogger.Log(logger, ex, message, args);

    public static void LogError(ILogger logger, string message, params object[] args) =>
        HubExceptionLogger.Log(logger, message, args);
}
