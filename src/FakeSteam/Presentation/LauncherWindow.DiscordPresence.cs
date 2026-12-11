using System.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private const string SharedDiscordApplicationId = "1579570578300477442";
    private const string DiscordPresenceEnabled = "enabled";
    private string? discordApplicationId;
    private string DiscordPresencePath => Path.Combine(settings.BaseDirectory, "discord-presence.txt");

    private static bool ValidDiscordApplicationId(string value) =>
        value.Length is >= 17 and <= 20 && value[0] != '0' && value.All(char.IsAsciiDigit) &&
        ulong.TryParse(value, out _);

    private void LoadDiscordPresence()
    {
        try
        {
            discordApplicationId = File.Exists(DiscordPresencePath)
                ? File.ReadAllText(DiscordPresencePath).Trim() switch
                {
                    DiscordPresenceEnabled => SharedDiscordApplicationId,
                    { } id when ValidDiscordApplicationId(id) => id,
                    _ => null
                }
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write($"Could not read Discord presence settings: {ex.Message}");
        }
        SyncDiscordPresenceSwitch();
    }

    private void SyncDiscordPresenceSwitch() => DiscordPresenceCheck.IsChecked = discordApplicationId is not null;

    private void DiscordPresenceClicked(object sender, RoutedEventArgs e) =>
        SetDiscordPresence(DiscordPresenceCheck.IsChecked == true);

    private Uri? DiscordArtwork(Game game)
    {
        if (!game.IsShortcut && game.ArtworkId != 0)
            return new Uri(FormattableString.Invariant($"https://cdn.cloudflare.steamstatic.com/steam/apps/{game.ArtworkId}/header.jpg"));

        if (gameMedia.LaunchBox.Get(game) is not { Artwork: { } artwork } match ||
            !IsCurrentArtworkMatch(game, match.DatabaseId)) return null;

        foreach (var slot in new[] { SteamArtworkSlot.Poster, SteamArtworkSlot.Wide })
        {
            var image = artwork.GetValueOrDefault(slot)?.FirstOrDefault(url =>
                url is { IsAbsoluteUri: true, Scheme: "https" });
            if (image is not null) return image;
        }
        return null;
    }

    private void SetDiscordPresence(bool enabled)
    {
        if (enabled == (discordApplicationId is not null)) return;
        try
        {
            if (enabled)
            {
                Directory.CreateDirectory(settings.BaseDirectory);
                File.WriteAllText(DiscordPresencePath + ".pending", DiscordPresenceEnabled);
                File.Move(DiscordPresencePath + ".pending", DiscordPresencePath, overwrite: true);
                discordApplicationId = SharedDiscordApplicationId;
            }
            else
            {
                File.Delete(DiscordPresencePath);
                discordApplicationId = null;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write($"Could not save Discord presence settings: {ex.Message}");
            SettingsError.Text = "Discord presence settings could not be saved.";
        }
        SyncDiscordPresenceSwitch();
    }
}
