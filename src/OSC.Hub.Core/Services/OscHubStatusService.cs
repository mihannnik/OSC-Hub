using System.Net.Sockets;
using Microsoft.Extensions.Options;
using OSC.Hub.Core.Configuration;
using OSC.Hub.Core.Osc;

namespace OSC.Hub.Core.Services;

public sealed class OscHubStatusService
{
    private static readonly TimeSpan VrcConnectedTimeout = TimeSpan.FromSeconds(30);

    private readonly OscListenerStatus _listener;
    private readonly LiveParameterStore _store;
    private readonly HubSettings _settings;

    public OscHubStatusService(
        OscListenerStatus listener,
        LiveParameterStore store,
        IOptions<HubSettings> settings)
    {
        _listener = listener;
        _store = store;
        _settings = settings.Value;
    }

    public object Snapshot()
    {
        var lastReceived = _store.LastReceivedUtc;
        var vrcConnected = _listener.IsListening
            && lastReceived.HasValue
            && DateTime.UtcNow - lastReceived.Value < VrcConnectedTimeout;

        return new
        {
            listenPort = _settings.OscListenPort,
            listener = _listener.Snapshot(),
            sendHost = _settings.OscSendHost,
            sendPort = _settings.OscSendPort,
            sendPortInUse = IsUdpPortInUse(_settings.OscSendPort),
            vrc = new
            {
                connected = vrcConnected,
                lastReceivedUtc = lastReceived,
                packetsReceived = _store.PacketsReceived,
                liveCount = _store.GetAll().Count
            }
        };
    }

    private static bool IsUdpPortInUse(int port)
    {
        try
        {
            using var udp = new UdpClient(port);
            return false;
        }
        catch (SocketException ex) when (ex.SocketErrorCode is SocketError.AddressAlreadyInUse or SocketError.AccessDenied)
        {
            return true;
        }
    }
}
