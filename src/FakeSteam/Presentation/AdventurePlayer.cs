using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FakeSteam.Presentation;

// Each world owns its player. Villagers and the bundled fallback stay independent.
internal sealed class AdventurePlayer
{
    private readonly BitmapSource[] frames = new BitmapSource[32];

    private AdventurePlayer(BitmapSource sheet)
    {
        // Copy each frame off the decoder. A frozen CroppedBitmap would still retain
        // its worker-thread decoder when WPF freezes Adventure's drawing group.
        var pixels = new FormatConvertedBitmap(sheet, PixelFormats.Pbgra32, null, 0);
        var data = new byte[16 * 32 * 4];
        for (var row = 0; row < 8; row++)
        for (var column = 0; column < 4; column++)
        {
            pixels.CopyPixels(new Int32Rect(column * 16, row * 32, 16, 32), data, 64, 0);
            var cell = BitmapSource.Create(16, 32, 96, 96, PixelFormats.Pbgra32, null, data, 64);
            cell.Freeze();
            frames[row * 4 + column] = cell;
        }
    }

    internal BitmapSource Frame(int direction, int step) => frames[direction * 4 + step];

    internal static bool HasCurrentModel(string directory)
    {
        var model = new FileInfo(Path.Combine(directory, HorizonAvatarProfiles.ModelFile));
        var avatar = new FileInfo(Path.Combine(directory, HorizonAvatarProfiles.AvatarFile));
        return model.Exists && model.Length > 0 && (!avatar.Exists || model.LastWriteTimeUtc >= avatar.LastWriteTimeUtc);
    }

    private sealed record Source(string model, string renderer);
    private sealed record Receipt(Source? source, string? adventure);

    // Called off the dispatcher, once per change. Never hold a file open while walking.
    internal static AdventurePlayer? Load(string directory, string tools)
    {
        var folder = Path.Combine(directory, "horizon-avatar-sprites");
        var index = new FileInfo(Path.Combine(folder, "index.json"));
        var png = new FileInfo(Path.Combine(folder, "adventure.png"));
        if (!index.Exists || index.Length > 16384 || !png.Exists || png.Length > 131072 ||
            !HasCurrentModel(directory)) return null;

        var receipt = JsonSerializer.Deserialize<Receipt>(File.ReadAllBytes(index.FullName));
        if (receipt?.source is not { } source || receipt.adventure is null) return null;
        using (var model = File.Open(Path.Combine(directory, HorizonAvatarProfiles.ModelFile),
            FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            if (!Convert.ToHexStringLower(SHA256.HashData(model)).Equals(source.model, StringComparison.Ordinal))
                return null;

        if (Directory.Exists(tools))
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach (var file in Directory.EnumerateFiles(tools, "*.py").Order(StringComparer.OrdinalIgnoreCase))
                hash.AppendData(File.ReadAllBytes(file));
            if (Convert.ToHexStringLower(hash.GetHashAndReset()) != source.renderer) return null;
        }

        var data = File.ReadAllBytes(png.FullName);
        if (Convert.ToHexStringLower(SHA256.HashData(data)) != receipt.adventure) return null;
        using var stream = new MemoryStream(data, writable: false);
        var decoder = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var image = decoder.Frames[0];
        if (image.PixelWidth != 64 || image.PixelHeight != 256) return null;
        return new AdventurePlayer(image);
    }
}

public partial class LauncherWindow
{
    private int adventurePlayerVersion;
    private bool adventurePlayerRequested;

    private async void RefreshAdventurePlayer(bool repair = true)
    {
        var request = ++adventurePlayerVersion;
        adventurePlayerRequested = adventureEnabled && adventure is not null;
        if (adventure is not { } world) return;
        world.Player = null;
        world.InvalidateVisual();
        if (!adventureEnabled || closing.IsCancellationRequested) return;

        try
        {
            var slot = AvatarProfiles.Main;
            var directory = AvatarProfiles.DirectoryFor(slot);
            var tools = Path.Combine(AppContext.BaseDirectory, "tools", "AvatarMods", "GBA");
            var player = await Task.Run(() =>
            {
                try { return AdventurePlayer.Load(directory, tools); }
                catch (Exception ex) when (IsAvatarFileError(ex) || ex is InvalidOperationException)
                {
                    log.Write($"Adventure sprite load: {ex.Message}");
                    return null;
                }
            });
            if (request != adventurePlayerVersion || closing.IsCancellationRequested ||
                !adventureEnabled || AvatarProfiles.Main != slot) return;
            world.Player = player;
            world.InvalidateVisual();

            // Backfill old installs and duplicated slots. A failed update must not queue itself.
            if (player is null && repair && AdventurePlayer.HasCurrentModel(directory) &&
                avatarModJobs.GetValueOrDefault($"sprites-{slot.Id:N}")?.Running != true &&
                avatarModJobs.GetValueOrDefault(FullDexFireRed.Key)?.Running != true)
                QueueSprites(slot);
        }
        catch (Exception ex) when (IsAvatarFileError(ex) || ex is InvalidOperationException)
        {
            log.Write($"Adventure player unavailable: {ex.Message}");
        }
    }
}
