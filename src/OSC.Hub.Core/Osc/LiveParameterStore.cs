using System.Collections.Concurrent;
using OSC.Hub.Abstractions.Osc;

namespace OSC.Hub.Core.Osc;

public sealed class LiveParameterStore : IOscReader
{
    private readonly ConcurrentDictionary<string, LiveParameterEntry> _entries = new(StringComparer.Ordinal);

    public DateTime? LastReceivedUtc { get; private set; }
    public long PacketsReceived { get; private set; }

    public event Action<LiveParameterEntry>? ParameterReceived;

    public IReadOnlyList<LiveParameterEntry> GetAll() =>
        _entries.Values.OrderBy(e => e.AddedAtUtc).ToList();

    public bool TryGetValue(string address, out object? value)
    {
        if (_entries.TryGetValue(address, out var entry))
        {
            value = entry.RawValue;
            return true;
        }

        value = null;
        return false;
    }

    public LiveParameterEntry Record(string address, object? value, string valueType)
    {
        var displayValue = value switch
        {
            null => "—",
            bool b => b ? "true" : "false",
            float f => f.ToString(System.Globalization.CultureInfo.InvariantCulture),
            double d => d.ToString(System.Globalization.CultureInfo.InvariantCulture),
            int i => i.ToString(System.Globalization.CultureInfo.InvariantCulture),
            _ => value.ToString() ?? "—"
        };

        var now = DateTime.UtcNow;
        LastReceivedUtc = now;
        PacketsReceived++;
        var entry = _entries.AddOrUpdate(
            address,
            _ => new LiveParameterEntry
            {
                Address = address,
                RawValue = value,
                DisplayValue = displayValue,
                ValueType = valueType,
                HitCount = 1,
                AddedAtUtc = now,
                LastSeenUtc = now
            },
            (_, existing) =>
            {
                existing.RawValue = value;
                existing.DisplayValue = displayValue;
                existing.ValueType = valueType;
                existing.HitCount++;
                existing.LastSeenUtc = now;
                return existing;
            });

        ParameterReceived?.Invoke(entry);
        return entry;
    }

    public void Clear() => _entries.Clear();
}
