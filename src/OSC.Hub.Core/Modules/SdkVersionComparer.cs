namespace OSC.Hub.Core.Modules;

public static class SdkVersionComparer
{
    public static bool IsAtLeast(string installed, string required)
    {
        if (!TryParse(installed, out var installedParts))
            return false;
        if (!TryParse(required, out var requiredParts))
            return false;

        for (var i = 0; i < 3; i++)
        {
            if (installedParts[i] > requiredParts[i])
                return true;
            if (installedParts[i] < requiredParts[i])
                return false;
        }

        return true;
    }

    private static bool TryParse(string value, out int[] parts)
    {
        parts = [0, 0, 0];
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var text = value.Split('+')[0].Split('-')[0].Trim();
        var segments = text.Split('.');
        if (segments.Length == 0)
            return false;

        for (var i = 0; i < 3; i++)
        {
            if (i >= segments.Length)
                break;
            if (!int.TryParse(segments[i], out parts[i]))
                return false;
        }

        return true;
    }
}
