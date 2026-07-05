using System.Text;
using OSC.Hub.Abstractions.Osc;

namespace OSC.Hub.Core.Osc;

public static class OscParser
{
    public static IEnumerable<OscMessage> Parse(byte[] data, int length)
    {
        if (length < 4)
            yield break;

        if (length >= 8 && data[0] == '#' && Encoding.ASCII.GetString(data, 0, 7) == "#bundle")
        {
            foreach (var msg in ParseBundle(data, length))
                yield return msg;
            yield break;
        }

        var message = ParseMessage(data, length);
        if (message is not null)
            yield return message;
    }

    private static IEnumerable<OscMessage> ParseBundle(byte[] data, int length)
    {
        var offset = 16;
        while (offset + 4 <= length)
        {
            var size = ReadInt32(data, offset);
            offset += 4;
            if (size <= 0 || offset + size > length)
                yield break;

            foreach (var msg in Parse(data.AsSpan(offset, size).ToArray(), size))
                yield return msg;

            offset += size;
        }
    }

    private static OscMessage? ParseMessage(byte[] data, int length)
    {
        try
        {
            var pos = 0;
            var address = ReadString(data, ref pos, length);
            if (string.IsNullOrEmpty(address) || pos >= length)
                return null;

            if (data[pos] != ',')
                return new OscMessage(address, null, "none");

            var typeTag = ReadString(data, ref pos, length);
            if (string.IsNullOrEmpty(typeTag) || !typeTag.StartsWith(','))
                return new OscMessage(address, null, "none");

            object? value = null;
            var valueType = "none";

            foreach (var tag in typeTag[1..])
            {
                switch (tag)
                {
                    case 'i':
                        if (pos + 4 > length) return new OscMessage(address, value, valueType);
                        value = ReadInt32(data, pos);
                        valueType = "int";
                        pos += 4;
                        break;
                    case 'f':
                        if (pos + 4 > length) return new OscMessage(address, value, valueType);
                        value = ReadFloat(data, pos);
                        valueType = "float";
                        pos += 4;
                        break;
                    case 's':
                    case 'S':
                        value = ReadString(data, ref pos, length);
                        valueType = "string";
                        break;
                    case 'T':
                        value = true;
                        valueType = "bool";
                        break;
                    case 'F':
                        value = false;
                        valueType = "bool";
                        break;
                    default:
                        pos += SkipTag(data, pos, length, tag);
                        break;
                }
            }

            return new OscMessage(address, value, valueType);
        }
        catch
        {
            return null;
        }
    }

    private static int SkipTag(byte[] data, int pos, int length, char tag) =>
        tag switch
        {
            'i' or 'f' => pos + 4 <= length ? 4 : 0,
            'd' or 'h' => pos + 8 <= length ? 8 : 0,
            's' or 'S' => PadTo4(FindNullTerminator(data, pos, length) + 1 - pos),
            'b' when pos + 4 <= length => 4 + PadTo4(ReadInt32(data, pos)),
            _ => 0
        };

    private static string ReadString(byte[] data, ref int pos, int length)
    {
        var start = pos;
        while (pos < length && data[pos] != 0)
            pos++;

        if (pos >= length)
            return string.Empty;

        var str = Encoding.ASCII.GetString(data, start, pos - start);
        pos++;
        pos = PadTo4(pos);
        return str;
    }

    private static int FindNullTerminator(byte[] data, int start, int length)
    {
        for (var i = start; i < length; i++)
        {
            if (data[i] == 0)
                return i;
        }

        return length;
    }

    private static int PadTo4(int n) => (n + 3) & ~3;

    private static int ReadInt32(byte[] data, int offset) =>
        (data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3];

    private static float ReadFloat(byte[] data, int offset) =>
        BitConverter.ToSingle(Reverse4(data, offset), 0);

    private static byte[] Reverse4(byte[] data, int offset) =>
        [data[offset + 3], data[offset + 2], data[offset + 1], data[offset]];
}
