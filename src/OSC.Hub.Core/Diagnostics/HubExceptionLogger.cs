using Microsoft.Extensions.Logging;
using OSC.Hub.Core.Configuration;

namespace OSC.Hub.Core.Diagnostics;

public static class HubExceptionLogger
{
    private static readonly object FileLock = new();
    private static bool _debugMode;

    public static void Configure(bool debugMode) => _debugMode = debugMode;

    public static void Log(ILogger? logger, Exception ex, string message, params object[] args)
    {
        var formatted = FormatMessage(message, args);
        if (_debugMode)
        {
            logger?.LogError(ex, message, args);
            WriteConsole(ex, formatted);
        }
        else
        {
            WriteFile(ex, formatted);
        }
    }

    public static void Log(ILogger? logger, string message, params object[] args)
    {
        var formatted = FormatMessage(message, args);
        if (_debugMode)
        {
            logger?.LogError(message, args);
            Console.Error.WriteLine($"[{DateTimeOffset.UtcNow:O}] {formatted}");
        }
        else
        {
            WriteFile(null, formatted);
        }
    }

    private static void WriteConsole(Exception ex, string message)
    {
        Console.Error.WriteLine($"[{DateTimeOffset.UtcNow:O}] {message}");
        Console.Error.WriteLine(ex);
    }

    private static void WriteFile(Exception? ex, string message)
    {
        var entry = $"[{DateTimeOffset.UtcNow:O}] {message}{Environment.NewLine}";
        if (ex is not null)
            entry += ex + Environment.NewLine;
        entry += "---" + Environment.NewLine;

        lock (FileLock)
        {
            Directory.CreateDirectory(HubPaths.Root);
            File.AppendAllText(HubPaths.LogFile, entry);
        }
    }

    private static string FormatMessage(string message, object[] args)
    {
        if (args.Length == 0)
            return message;

        try
        {
            return string.Format(message, args);
        }
        catch (FormatException)
        {
            return $"{message} [{string.Join(", ", args)}]";
        }
    }
}
