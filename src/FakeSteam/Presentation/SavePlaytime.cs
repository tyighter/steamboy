namespace FakeSteam.Presentation;

internal static class SavePlaytime
{
    internal static GameUsage.Entry? Read(string target)
    {
        var totk = target == "totk";
        var root = totk
            ? Path.Combine(LauncherWindow.RecompRoot, LauncherWindow.TotkFolder, "game", "profile", "save")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow", "DefaultCompanyLumi");
        if (!Directory.Exists(root)) return null;
        var files = new DirectoryInfo(root).EnumerateFiles(totk ? "progress.sav" : "SaveData.bin", new EnumerationOptions
        {
            RecurseSubdirectories = true, MaxRecursionDepth = 8, IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint
        });
        foreach (var file in files.OrderByDescending(file => file.LastWriteTimeUtc))
        {
            try
            {
                var stamp = file.LastWriteTimeUtc;
                using var stream = file.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new BinaryReader(stream);
                var seconds = totk ? TotkSeconds(reader) : DiamondSeconds(reader);
                if (seconds is double value && File.GetLastWriteTimeUtc(file.FullName) == stamp)
                    return new GameUsage.Entry(value / 60, stamp);
            }
            catch (IOException) { }
        }
        return null;
    }

    private static double? TotkSeconds(BinaryReader reader)
    {
        if (reader.ReadUInt32() != 0x01020304) return null;
        const uint endOfTable = 0xA3DB7114, playtime = 0xE573F564;
        var stream = reader.BaseStream;
        stream.Position = 0x28;
        uint? seconds = null;
        while (stream.Position <= stream.Length - 8)
        {
            var hash = reader.ReadUInt32();
            var value = reader.ReadUInt32();
            if (hash == endOfTable) return seconds;
            if (hash == playtime) seconds ??= value;
        }
        return null;
    }

    private static double? DiamondSeconds(BinaryReader reader)
    {
        const int bdspSaveSize = 979108, playtimeOffset = 0x79C04;
        if (reader.BaseStream.Length != bdspSaveSize) return null;
        reader.BaseStream.Position = playtimeOffset;
        var hours = reader.ReadUInt16();
        var minutes = reader.ReadByte();
        var seconds = reader.ReadByte();
        return minutes < 60 && seconds < 60 ? hours * 3600d + minutes * 60 + seconds : null;
    }
}
