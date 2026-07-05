using System.IO.Pipes;

namespace OSC.Hub.Host.Services;

internal static class LauncherIpcClient
{
    private const string PipeName = "OSC.Hub.Launcher.IPC";

    public static bool TrySignalShutdown()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(1500);
            using var writer = new StreamWriter(client) { AutoFlush = true };
            writer.WriteLine("shutdown");
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool TrySignalRestart()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(1500);
            using var writer = new StreamWriter(client) { AutoFlush = true };
            writer.WriteLine("restart");
            return true;
        }
        catch
        {
            return false;
        }
    }
}
