using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OSC.Hub.Abstractions.Events;
using OSC.Hub.Abstractions.Osc;
using OSC.Hub.Core.Configuration;
using OSC.Hub.Core.Osc;

namespace OSC.Hub.Core.Services;

public sealed class OscListenerService : BackgroundService
{
    private readonly LiveParameterStore _store;
    private readonly OscListenerStatus _status;
    private readonly IHubEventBus _events;
    private readonly ILogger<OscListenerService> _logger;
    private readonly HubSettings _settings;

    public OscListenerService(
        LiveParameterStore store,
        OscListenerStatus status,
        IHubEventBus events,
        IOptions<HubSettings> settings,
        ILogger<OscListenerService> logger)
    {
        _store = store;
        _status = status;
        _events = events;
        _logger = logger;
        _settings = settings.Value;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        UdpClient udp;
        try
        {
            udp = new UdpClient(_settings.OscListenPort);
        }
        catch (SocketException ex) when (ex.SocketErrorCode is SocketError.AddressAlreadyInUse or SocketError.AccessDenied)
        {
            var message = $"UDP port {_settings.OscListenPort} is in use.";
            _status.SetError(_settings.OscListenPort, message);
            _logger.LogError(ex, message);
            await _events.PublishAsync("OscListenerStatus", _status.Snapshot(), stoppingToken);
            return;
        }

        _status.SetListening(_settings.OscListenPort);
        _logger.LogInformation("OSC listener on port {Port}", _settings.OscListenPort);
        await _events.PublishAsync("OscListenerStatus", _status.Snapshot(), stoppingToken);

        await using var reg = stoppingToken.Register(() => udp.Close());

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var result = await udp.ReceiveAsync(stoppingToken);
                foreach (var msg in OscParser.Parse(result.Buffer, result.Buffer.Length))
                {
                    if (string.IsNullOrEmpty(msg.Address))
                        continue;
                    var entry = _store.Record(msg.Address, msg.Value, msg.ValueType);
                    await _events.PublishAsync("ParameterReceived", entry, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "OSC receive error");
            }
        }
    }
}

public sealed class OscListenerStatus
{
    public bool IsListening { get; private set; }
    public int Port { get; private set; }
    public string? Error { get; private set; }

    public void SetListening(int port)
    {
        IsListening = true;
        Port = port;
        Error = null;
    }

    public void SetError(int port, string error)
    {
        IsListening = false;
        Port = port;
        Error = error;
    }

    public object Snapshot() => new { isListening = IsListening, port = Port, error = Error };
}
