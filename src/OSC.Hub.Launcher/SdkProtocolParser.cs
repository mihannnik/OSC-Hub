namespace OSC.Hub.Launcher;

internal sealed record SdkInstallRequest(string Url, string Sha256);

internal static class SdkProtocolParser
{
    public static SdkInstallRequest? TryParse(string? argument)
    {
        if (string.IsNullOrWhiteSpace(argument))
            return null;

        if (!Uri.TryCreate(argument.Trim(), UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, "oschub", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (!string.Equals(uri.Host, "sdk", StringComparison.OrdinalIgnoreCase))
            return null;

        var query = ParseQuery(uri.Query);
        if (!query.TryGetValue("url", out var url) || !query.TryGetValue("sha256", out var sha256))
            return null;

        if (!Uri.TryCreate(url, UriKind.Absolute, out var downloadUri)
            || downloadUri.Scheme != Uri.UriSchemeHttps)
        {
            return null;
        }

        sha256 = sha256.Trim().ToLowerInvariant();
        if (sha256.Length != 64 || !sha256.All(Uri.IsHexDigit))
            return null;

        return new SdkInstallRequest(url, sha256);
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(query))
            return result;

        var text = query.StartsWith('?') ? query[1..] : query;
        foreach (var part in text.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0)
                continue;

            var key = Uri.UnescapeDataString(part[..eq]);
            var value = Uri.UnescapeDataString(part[(eq + 1)..]);
            result[key] = value;
        }

        return result;
    }
}
