using Microsoft.AspNetCore.SignalR;
using OSC.Hub.Abstractions.Events;
using OSC.Hub.Host.SignalR;

namespace OSC.Hub.Host.Events;

public sealed class HubEventBus(IHubContext<EventsHub> hub) : IHubEventBus
{
    public Task PublishAsync(string eventName, object? payload = null, CancellationToken ct = default) =>
        hub.Clients.All.SendAsync(eventName, payload, ct);
}
