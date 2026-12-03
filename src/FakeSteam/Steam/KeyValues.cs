using System.Text;

namespace FakeSteam.Steam;

internal static class KeyValues
{
    public static Dictionary<string, object> ReadText(string path)
    {
        using var reader = new StreamReader(OpenRead(path));
        var text = reader.ReadToEnd();
        var index = 0;

        string? Token()
        {
            while (index < text.Length)
            {
                if (char.IsWhiteSpace(text[index])) { index++; continue; }
                if (text[index] == '/' && index + 1 < text.Length && text[index + 1] == '/')
                {
                    while (index < text.Length && text[index] != '\n') index++;
                    continue;
                }
                break;
            }
            if (index == text.Length) return null;
            var first = text[index++];
            if (first is '{' or '}') return first.ToString();
            if (first != '"')
            {
                var start = index - 1;
                while (index < text.Length && !char.IsWhiteSpace(text[index]) && text[index] is not ('{' or '}'))
                    index++;
                return text[start..index];
            }

            var value = new StringBuilder();
            while (index < text.Length)
            {
                var next = text[index++];
                if (next == '"') return value.ToString();
                if (next == '\\' && index < text.Length && text[index] is '\\' or '"')
                    next = text[index++];
                value.Append(next);
            }
            throw new InvalidDataException("Unterminated KeyValues string.");
        }

        Dictionary<string, object> ReadObject(int depth)
        {
            if (depth > 64) throw new InvalidDataException("KeyValues nesting exceeds limit.");
            var entries = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            while (Token() is { } name)
            {
                if (name == "}" && depth > 0) return entries;
                var token = Token();
                entries[name] = token switch
                {
                    "{" => ReadObject(depth + 1),
                    null or "}" => throw new InvalidDataException("Missing KeyValues value."),
                    _ => token
                };
            }
            return depth == 0 ? entries : throw new InvalidDataException("Unterminated KeyValues object.");
        }

        return ReadObject(0);
    }

    public static Dictionary<string, object> ReadBinary(string path)
    {
        using var reader = new BinaryReader(OpenRead(path));

        string ReadString()
        {
            using var bytes = new MemoryStream();
            byte next;
            while ((next = reader.ReadByte()) != 0)
            {
                if (bytes.Length >= 1024 * 1024) throw new InvalidDataException("KeyValues string exceeds limit.");
                bytes.WriteByte(next);
            }
            return Encoding.UTF8.GetString(bytes.ToArray());
        }

        Dictionary<string, object> ReadObject(int depth)
        {
            if (depth > 64) throw new InvalidDataException("KeyValues nesting exceeds limit.");
            var entries = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            while (true)
            {
                var type = reader.ReadByte();
                if (type == 8) return entries;
                var name = ReadString();
                entries[name] = type switch
                {
                    0 => ReadObject(depth + 1),
                    1 => ReadString(),
                    2 => reader.ReadUInt32(),
                    3 => reader.ReadSingle(),
                    6 => reader.ReadUInt32(),
                    7 => reader.ReadUInt64(),
                    10 => reader.ReadInt64(),
                    _ => throw new InvalidDataException($"Unknown shortcut value type {type}.")
                };
            }
        }

        return ReadObject(0);
    }

    private static FileStream OpenRead(string path) =>
        File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    public static T? Get<T>(this Dictionary<string, object> entries, string name) =>
        entries.TryGetValue(name, out var value) && value is T typed ? typed : default;
}
