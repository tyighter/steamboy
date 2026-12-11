using System.Windows;
using System.Windows.Automation;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private string? discordApplicationId;
    private string DiscordPresencePath => Path.Combine(settings.BaseDirectory, "discord-presence.txt");

    private static bool ValidDiscordApplicationId(string value) =>
        value.Length is >= 17 and <= 20 && value[0] != '0' && value.All(char.IsAsciiDigit) &&
        ulong.TryParse(value, out _);

    private void LoadDiscordPresence()
    {
        try
        {
            if (File.Exists(DiscordPresencePath) && File.ReadAllText(DiscordPresencePath).Trim() is { } id &&
                ValidDiscordApplicationId(id))
                discordApplicationId = id;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write($"Could not read Discord presence settings: {ex.Message}");
        }
        UpdateDiscordPresenceLabel();
    }

    private void UpdateDiscordPresenceLabel() =>
        DiscordPresenceButton.Content = $"Discord Rich Presence · {(discordApplicationId is null ? "Off" : "On")}";

    private void DiscordPresenceClicked(object sender, RoutedEventArgs e) => EditDiscordPresence();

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

    private void EditDiscordPresence()
    {
        var sheet = new ControllerSheet(this, "Discord Rich Presence", ThemeIndex, search: true);
        AutomationProperties.SetName(sheet.Query, "Discord Application ID");
        sheet.Query.MaxLength = 20;
        sheet.Query.Text = discordApplicationId ?? "";
        sheet.SetRows(["Save and enable", "Turn off"]);
        sheet.Status.Text = "Paste the Application ID from your app’s General Information page in the Discord Developer Portal.";
        sheet.Chosen += index =>
        {
            var id = sheet.Query.Text.Trim();
            if (index == 0 && !ValidDiscordApplicationId(id))
            {
                sheet.Status.Text = "Enter a valid Discord Application ID.";
                return;
            }
            try
            {
                if (index == 0)
                {
                    Directory.CreateDirectory(settings.BaseDirectory);
                    File.WriteAllText(DiscordPresencePath + ".pending", id);
                    File.Move(DiscordPresencePath + ".pending", DiscordPresencePath, overwrite: true);
                }
                else File.Delete(DiscordPresencePath);
                discordApplicationId = index == 0 ? id : null;
                UpdateDiscordPresenceLabel();
                sheet.Close();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.Write($"Could not save Discord presence settings: {ex.Message}");
                sheet.Status.Text = "Discord presence settings could not be saved.";
            }
        };
        sheet.ShowDialog();
        pad.Reset();
    }
}
