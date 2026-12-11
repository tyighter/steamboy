using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media.Imaging;
using FakeSteam.Steam;

namespace FakeSteam.Presentation;

internal readonly record struct MediaCrop(double X, double Y, double Zoom)
{
    internal static MediaCrop Centered => new(0, 0, 1);

    internal BitmapSource Apply(BitmapSource image, double aspect)
    {
        var zoom = Math.Clamp(double.IsFinite(Zoom) ? Zoom : 1, 1, 4);
        var width = Math.Max(1, (int)(Math.Min(image.PixelWidth, image.PixelHeight * aspect) / zoom));
        var height = Math.Max(1, (int)(Math.Min(image.PixelHeight, image.PixelWidth / aspect) / zoom));
        var x = (int)Math.Round((image.PixelWidth - width) * (Math.Clamp(double.IsFinite(X) ? X : 0, -1, 1) + 1) / 2);
        var y = (int)Math.Round((image.PixelHeight - height) * (Math.Clamp(double.IsFinite(Y) ? Y : 0, -1, 1) + 1) / 2);
        var crop = new CroppedBitmap(image, new Int32Rect(x, y, width, height));
        crop.Freeze();
        return crop;
    }
}

public sealed partial class ThemeAssets
{
    private sealed record MediaAppearance(double X, double Y, double Zoom,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Image);

    private volatile Dictionary<string, MediaAppearance> mediaCrops = new();
    private string MediaCropPath => Path.Combine(settings.BaseDirectory, "game-media-crops.json");
    internal MediaCrop MediaCropFor(Game game) => mediaCrops.TryGetValue(game.Key, out var appearance)
        ? new(appearance.X, appearance.Y, appearance.Zoom) : MediaCrop.Centered;

    internal string? MediaImageFor(Game game)
    {
        if (mediaCrops.GetValueOrDefault(game.Key)?.Image is not { } image || Path.GetFileName(image) != image) return null;
        var path = Path.Combine(SteamPosters.LocalRoot(settings), "acquired", image);
        return File.Exists(path) ? path : null;
    }

    internal void SaveMediaCrop(Game game, MediaCrop crop) =>
        SaveMediaAppearance(game, crop, mediaCrops.GetValueOrDefault(game.Key)?.Image);

    internal void ClearStandaloneMediaImage(Game game)
    {
        if (mediaCrops.GetValueOrDefault(game.Key)?.Image is not null)
            SaveMediaAppearance(game, MediaCropFor(game), null);
    }

    private void SaveMediaAppearance(Game game, MediaCrop crop, string? image)
    {
        var updated = new Dictionary<string, MediaAppearance>(mediaCrops);
        if (crop == MediaCrop.Centered && image is null) updated.Remove(game.Key);
        else updated[game.Key] = new(crop.X, crop.Y, crop.Zoom, image);
        Directory.CreateDirectory(settings.BaseDirectory);
        var temporary = MediaCropPath + ".pending";
        File.WriteAllText(temporary, JsonSerializer.Serialize(updated));
        File.Move(temporary, MediaCropPath, overwrite: true);
        mediaCrops = updated;
    }
}
