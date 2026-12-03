using System.Text;

namespace FakeSteam.Steam;

internal static class AppCatalog
{
    public static Dictionary<uint, (string Name, string Type)> Read(string path, HashSet<uint> wanted)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new BinaryReader(stream);
        var version = reader.ReadUInt32();
        reader.ReadUInt32();
        var end = stream.Length;
        string[]? keys = null;
        if (version == 0x07564429)
        {
            end = reader.ReadInt64();
            if (end < 16 || end > stream.Length - 4) throw new InvalidDataException("Invalid Steam app table.");
            stream.Position = end;
            var count = reader.ReadInt32();
            if (count is < 0 or > 1_000_000) throw new InvalidDataException("Invalid Steam app key count.");
            keys = new string[count];
            for (var i = 0; i < count; i++) keys[i] = ReadString(reader);
            stream.Position = 16;
        }
        else if (version != 0x07564428) throw new InvalidDataException("Unsupported Steam app cache version.");

        var result = new Dictionary<uint, (string Name, string Type)>();
        while (stream.Position + 8 <= end)
        {
            var start = stream.Position;
            var id = reader.ReadUInt32();
            if (id == 0) break;
            var next = start + 8 + reader.ReadUInt32();
            if (next < start + 68 || next > end) throw new InvalidDataException("Invalid Steam app record.");
            if (wanted.Contains(id))
            {
                stream.Position = start + 68;
                var data = reader.ReadBytes((int)(next - stream.Position));
                using var entry = new BinaryReader(new MemoryStream(data));
                var fields = ReadFields(entry, keys, 0, "");
                if (fields.Name is { Length: > 0 } name) result[id] = (name, fields.Type ?? "");
            }
            stream.Position = next;
        }
        return result;
    }

    private static (string? Name, string? Type) ReadFields(BinaryReader reader, string[]? keys, int depth, string parent)
    {
        if (depth > 64) throw new InvalidDataException("Invalid Steam app metadata depth.");
        string? name = null;
        string? type = null;
        while (reader.BaseStream.Position < reader.BaseStream.Length)
        {
            var tag = reader.ReadByte();
            if (tag == 8) break;
            var key = keys is null ? ReadString(reader) : KeyAt(keys, reader.ReadUInt32());
            switch (tag)
            {
                case 0:
                    var fields = ReadFields(reader, keys, depth + 1, key);
                    name ??= fields.Name;
                    type ??= fields.Type;
                    break;
                case 1:
                    var value = ReadString(reader);
                    if (depth == 2 && parent == "common")
                    {
                        if (key == "name") name = value;
                        if (key == "type") type = value;
                    }
                    break;
                case 5:
                    while (reader.ReadUInt16() != 0) { }
                    break;
                case 2 or 3 or 4 or 6: reader.ReadUInt32(); break;
                case 7 or 10: reader.ReadUInt64(); break;
                default: throw new InvalidDataException($"Unknown Steam app value type {tag}.");
            }
            if (name is not null && type is not null) return (name, type);
        }
        return (name, type);
    }

    private static string KeyAt(string[] keys, uint index) =>
        index < keys.Length ? keys[index] : throw new InvalidDataException("Invalid Steam app key index.");

    private static string ReadString(BinaryReader reader)
    {
        using var bytes = new MemoryStream();
        byte value;
        while ((value = reader.ReadByte()) != 0) bytes.WriteByte(value);
        return Encoding.UTF8.GetString(bytes.GetBuffer(), 0, (int)bytes.Length);
    }
}
