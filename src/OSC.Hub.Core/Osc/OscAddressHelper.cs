namespace OSC.Hub.Core.Osc;

public static class OscAddressHelper
{
    public static string Normalize(string addressInput)
    {
        var trimmed = addressInput.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return "";

        return trimmed.StartsWith('/') ? trimmed : $"/avatar/parameters/{trimmed}";
    }

    public static bool Matches(string incomingAddress, string normalizedAddress)
    {
        if (string.Equals(incomingAddress, normalizedAddress, StringComparison.Ordinal))
            return true;

        var suffix = normalizedAddress.StartsWith("/avatar/parameters/", StringComparison.Ordinal)
            ? normalizedAddress["/avatar/parameters/".Length..]
            : normalizedAddress.TrimStart('/');

        return incomingAddress.EndsWith($"/{suffix}", StringComparison.Ordinal)
               || string.Equals(incomingAddress, suffix, StringComparison.Ordinal);
    }
}
