using System.Buffers.Binary;
using System.Text;

namespace OSC.Hub.Core.Modules;

public sealed class HubModuleEntry
{
    public required string Name { get; init; }
    public long Offset { get; init; }
    public long Length { get; init; }
}

public sealed class HubModulePackage : IDisposable
{
    public const string ManifestEntryName = "__manifest.json";

    private static ReadOnlySpan<byte> Magic => "HUBM"u8;
    private const ushort FormatVersion = 1;

    private readonly FileStream _stream;
    private readonly Dictionary<string, HubModuleEntry> _entries;

    private HubModulePackage(FileStream stream, Dictionary<string, HubModuleEntry> entries)
    {
        _stream = stream;
        _entries = entries;
    }

    public IReadOnlyDictionary<string, HubModuleEntry> Entries => _entries;

    public static HubModulePackage Open(string path)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            Span<byte> header = stackalloc byte[12];
            if (stream.Read(header) != header.Length)
                throw new InvalidDataException("Invalid hubmodule file.");

            if (!header[..4].SequenceEqual(Magic))
                throw new InvalidDataException("Invalid hubmodule magic.");

            var version = BinaryPrimitives.ReadUInt16LittleEndian(header[4..]);
            if (version != FormatVersion)
                throw new InvalidDataException($"Unsupported hubmodule version: {version}");

            var count = BinaryPrimitives.ReadInt32LittleEndian(header[8..]);
            if (count < 0)
                throw new InvalidDataException("Invalid hubmodule entry count.");

            var entries = new Dictionary<string, HubModuleEntry>(count, StringComparer.OrdinalIgnoreCase);
            Span<byte> nameLenBytes = stackalloc byte[2];
            Span<byte> indexTail = stackalloc byte[16];
            for (var i = 0; i < count; i++)
            {
                if (stream.Read(nameLenBytes) != nameLenBytes.Length)
                    throw new InvalidDataException("Truncated hubmodule index.");

                var nameLen = BinaryPrimitives.ReadUInt16LittleEndian(nameLenBytes);
                var nameBytes = new byte[nameLen];
                if (stream.Read(nameBytes) != nameBytes.Length)
                    throw new InvalidDataException("Truncated hubmodule entry name.");

                if (stream.Read(indexTail) != indexTail.Length)
                    throw new InvalidDataException("Truncated hubmodule entry index.");

                var name = Encoding.UTF8.GetString(nameBytes);
                var offset = BinaryPrimitives.ReadInt64LittleEndian(indexTail[..8]);
                var length = BinaryPrimitives.ReadInt64LittleEndian(indexTail[8..]);
                entries[name] = new HubModuleEntry { Name = name, Offset = offset, Length = length };
            }

            return new HubModulePackage(stream, entries);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    public static void Write(string outputPath, IEnumerable<KeyValuePair<string, string>> files)
    {
        var ordered = files
            .OrderBy(f => f.Key, StringComparer.Ordinal)
            .Select(f => new { Name = f.Key, Path = f.Value })
            .ToList();

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        using var stream = new FileStream(outputPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None);

        var headerSize = 12;
        var indexSize = ordered.Sum(f => 2 + Encoding.UTF8.GetByteCount(f.Name) + 16);
        var dataOffset = (long)headerSize + indexSize;
        var cursor = dataOffset;

        var entries = new List<HubModuleEntry>(ordered.Count);
        foreach (var file in ordered)
        {
            var info = new FileInfo(file.Path);
            entries.Add(new HubModuleEntry
            {
                Name = file.Name,
                Offset = cursor,
                Length = info.Length
            });
            cursor += info.Length;
        }

        stream.Write(Magic);
        Span<byte> versionBytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(versionBytes, FormatVersion);
        stream.Write(versionBytes);
        Span<byte> reserved = stackalloc byte[2];
        stream.Write(reserved);
        Span<byte> countBytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(countBytes, entries.Count);
        stream.Write(countBytes);

        Span<byte> nameLenBytes = stackalloc byte[2];
        Span<byte> offsetBytes = stackalloc byte[8];
        Span<byte> lengthBytes = stackalloc byte[8];
        foreach (var entry in entries)
        {
            var nameBytes = Encoding.UTF8.GetBytes(entry.Name);
            BinaryPrimitives.WriteUInt16LittleEndian(nameLenBytes, (ushort)nameBytes.Length);
            stream.Write(nameLenBytes);
            stream.Write(nameBytes);
            BinaryPrimitives.WriteInt64LittleEndian(offsetBytes, entry.Offset);
            stream.Write(offsetBytes);
            BinaryPrimitives.WriteInt64LittleEndian(lengthBytes, entry.Length);
            stream.Write(lengthBytes);
        }

        foreach (var file in ordered)
        {
            using var input = File.OpenRead(file.Path);
            input.CopyTo(stream);
        }
    }

    public static void WriteFromDirectory(string sourceDirectory, string outputPath)
    {
        var files = new List<KeyValuePair<string, string>>();
        foreach (var path in Directory.GetFiles(sourceDirectory))
        {
            var name = Path.GetFileName(path);
            if (name.EndsWith(".manifest.json", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(name, ManifestEntryName, StringComparison.Ordinal))
                continue;
            if (name.EndsWith(".sig", StringComparison.OrdinalIgnoreCase))
                continue;
            files.Add(new KeyValuePair<string, string>(name, path));
        }

        Write(outputPath, files);
    }

    public bool TryGetEntry(string name, out HubModuleEntry entry) =>
        _entries.TryGetValue(name, out entry!);

    public byte[] ReadEntry(string name)
    {
        if (!_entries.TryGetValue(name, out var entry))
            throw new FileNotFoundException($"Entry not found in hubmodule: {name}");

        var buffer = new byte[entry.Length];
        _stream.Seek(entry.Offset, SeekOrigin.Begin);
        var read = 0;
        while (read < buffer.Length)
        {
            var chunk = _stream.Read(buffer, read, buffer.Length - read);
            if (chunk == 0)
                throw new EndOfStreamException($"Unexpected end of hubmodule entry: {name}");
            read += chunk;
        }

        return buffer;
    }

    public string ReadTextEntry(string name) => Encoding.UTF8.GetString(ReadEntry(name));

    public void Dispose() => _stream.Dispose();
}
