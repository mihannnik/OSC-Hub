using System.Text;
using OSC.Hub.Abstractions.Osc;

namespace OSC.Hub.Core.Osc;

public static class OscEncoder
{
    public static byte[] Encode(string address, OscValue value) =>
        Encode(address, [value]);

    public static byte[] Encode(string address, IReadOnlyList<OscValue> values)
    {
        using var ms = new MemoryStream();
        WriteString(ms, address);
        var tag = values.Count == 0 ? "," : "," + string.Concat(values.Select(TypeTag));
        WriteString(ms, tag);
        foreach (var value in values)
        {
            if (value.Type == "bool")
                continue;
            WriteValue(ms, value);
        }
        return ms.ToArray();
    }

    private static string TypeTag(OscValue value) => value.Type switch
    {
        "float" => "f",
        "int" => "i",
        "bool" => value.Raw is true ? "T" : "F",
        "string" => "s",
        _ => "f"
    };

    private static void WriteValue(Stream ms, OscValue value)
    {
        switch (value.Type)
        {
            case "float":
                WriteInt32(ms, BitConverter.SingleToInt32Bits(Convert.ToSingle(value.Raw)));
                break;
            case "int":
                WriteInt32(ms, Convert.ToInt32(value.Raw));
                break;
            case "string":
                WriteString(ms, value.Raw?.ToString() ?? "");
                break;
        }
    }

    private static void WriteString(Stream s, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        s.Write(bytes);
        s.WriteByte(0);
        var pad = (4 - (bytes.Length + 1) % 4) % 4;
        for (var i = 0; i < pad; i++)
            s.WriteByte(0);
    }

    private static void WriteInt32(Stream s, int value)
    {
        var bytes = BitConverter.GetBytes(value);
        if (BitConverter.IsLittleEndian)
            Array.Reverse(bytes);
        s.Write(bytes);
    }
}
