using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OSC.Hub.Abstractions.Osc;
using OSC.Hub.Core.Configuration;
using OSC.Hub.Core.Osc;

namespace OSC.Hub.Core.Services;

public sealed class OscSenderService : IOscWriter
{
    private readonly UdpClient _udp;
    private readonly HubSettings _settings;
    private readonly ILogger<OscSenderService> _logger;

    public OscSenderService(IOptions<HubSettings> settings, ILogger<OscSenderService> logger)
    {
        _settings = settings.Value;
        _logger = logger;
        _udp = new UdpClient();
    }

    public Task SendAsync(string address, OscValue value, CancellationToken ct = default) =>
        SendAsync(address, [value], ct);

    public Task SendAsync(string address, IReadOnlyList<OscValue> values, CancellationToken ct = default)
    {
        var normalized = OscAddressHelper.Normalize(address);
        var data = OscEncoder.Encode(normalized, values);
        return _udp.SendAsync(data, data.Length, _settings.OscSendHost, _settings.OscSendPort);
    }

    public Task SendFloatAsync(string address, float value, CancellationToken ct = default) =>
        SendAsync(address, OscValue.Float(value), ct);
}

public sealed class OscHub : IOscHub
{
    public OscHub(LiveParameterStore store, OscSenderService sender)
    {
        Reader = store;
        Writer = sender;
    }

    public IOscReader Reader { get; }
    public IOscWriter Writer { get; }
}
