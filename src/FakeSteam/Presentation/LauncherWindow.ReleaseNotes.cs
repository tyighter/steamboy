using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private bool releaseNotesDismissed;
    private static Version ReleaseNotesVersion => new(ReleaseUpdates.InstalledVersion.ToString(3));
    private string ReleaseNotesMarker => Path.Combine(settings.BaseDirectory, "release-notes-seen");

    internal static IEnumerable<string> CurrentReleaseNotes(TextReader reader, Version version)
    {
        var heading = $"## {version}";
        var found = false;
        while (reader.ReadLine() is { } line)
        {
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                if (found) yield break;
                found = line == heading;
            }
            else if (found && !string.IsNullOrWhiteSpace(line))
                yield return line;
        }
    }

    private void ShowReleaseNotesIfNew()
    {
        if (releaseNotesDismissed || ReleaseNotesPanel.IsVisible) return;
        try
        {
            if (File.Exists(ReleaseNotesMarker) &&
                Version.TryParse(File.ReadAllText(ReleaseNotesMarker), out var seen) && seen >= ReleaseNotesVersion)
                return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write($"Could not read the release notes preference: {ex.Message}");
        }

        using var stream = typeof(LauncherWindow).Assembly.GetManifestResourceStream("SteamBoy.Changelog.md");
        if (stream is null) return;
        using var reader = new StreamReader(stream);
        ReleaseNotesContent.Children.Clear();
        foreach (var line in CurrentReleaseNotes(reader, ReleaseNotesVersion))
        {
            var heading = line.StartsWith("### ", StringComparison.Ordinal);
            var bullet = line.StartsWith("- ", StringComparison.Ordinal);
            var text = new TextBlock
            {
                FontSize = heading ? 19 : 16,
                FontWeight = heading ? FontWeights.SemiBold : FontWeights.Normal,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(bullet ? 12 : 0, heading ? 10 : 4, 0, 5)
            };
            if (bullet) text.Inlines.Add("• ");
            var parts = (heading ? line[4..] : bullet ? line[2..] : line).Split("**");
            for (var i = 0; i < parts.Length; i++)
                text.Inlines.Add(new Run(parts[i]) { FontWeight = i % 2 == 0 ? text.FontWeight : FontWeights.SemiBold });
            ReleaseNotesContent.Children.Add(text);
        }
        if (ReleaseNotesContent.Children.Count == 0) return;

        ReleaseNotesTitle.Text = $"What’s new in SteamBoy {ReleaseNotesVersion}";
        ReleaseNotesPanel.Visibility = Visibility.Visible;
        ReleaseNotesScroll.ScrollToTop();
        DismissReleaseNotesButton.Focus();
    }

    private void DismissReleaseNotesClicked(object sender, RoutedEventArgs e) => DismissReleaseNotes();

    private void DismissReleaseNotes()
    {
        releaseNotesDismissed = true;
        ReleaseNotesPanel.Visibility = Visibility.Collapsed;
        if (desktopMode) DesktopLibrary.GameList.Focus();
        else Focus();

        try
        {
            Directory.CreateDirectory(settings.BaseDirectory);
            File.WriteAllText(ReleaseNotesMarker + ".pending", ReleaseNotesVersion.ToString());
            File.Move(ReleaseNotesMarker + ".pending", ReleaseNotesMarker, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write($"Could not save the release notes preference: {ex.Message}");
        }
    }
}
