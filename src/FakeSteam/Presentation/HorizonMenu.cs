using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using FakeSteam.Steam;

namespace FakeSteam.Presentation;

internal sealed record HorizonTile(string Title, string? Icon = null, string? Image = null,
    string? Subtitle = null, bool Account = false, bool Enabled = true, Game? Game = null,
    SteamCollection? Collection = null, bool Featured = false);

public sealed class HorizonMenu : Grid
{
    private const double StageWidth = 1440, StageHeight = 810;
    private readonly Canvas tileRow = new() { Width = StageWidth, Height = StageHeight };
    private readonly TextBlock[] labels;
    private readonly TextBlock rowHeading, emptyMessage;
    private readonly Dictionary<int, TileView> tiles = [];
    private HorizonTile[] entries = [];
    private IReadOnlyList<SteamCollection> collections = [];
    private ThemeAssets? assets;
    private string? rowKey;
    private bool posterRow, moving;
    private int targetIndex, targetSection;
    private double scrollPosition, sectionPosition, fromScroll, fromSection;
    private TimeSpan? motionStart;

    internal event Action<int>? SectionChosen;
    internal event Action<int>? TileChosen;

    public HorizonMenu()
    {
        Background = Brushes.Transparent;
        ClipToBounds = true;
        var stage = new Canvas { Width = StageWidth, Height = StageHeight };
        Children.Add(new Viewbox { Child = stage, Stretch = Stretch.Uniform });
        stage.Children.Add(tileRow);
        var navigation = new Canvas
        {
            Width = 540, Height = 222, ClipToBounds = true
        };
        Canvas.SetLeft(navigation, 116);
        Canvas.SetTop(navigation, 26);
        stage.Children.Add(navigation);
        labels = new[] { "My Steamboy", "Consoles", "Collections" }.Select((name, index) =>
        {
            var label = MakeText(name, 43, FontWeights.Light);
            label.Background = Brushes.Transparent;
            label.Cursor = Cursors.Hand;
            label.Effect = LabelShadow();
            label.MouseLeftButtonDown += (_, e) => { SectionChosen?.Invoke(index); e.Handled = true; };
            navigation.Children.Add(label);
            return label;
        }).ToArray();
        rowHeading = MakeText("", 24, FontWeights.Medium);
        rowHeading.IsHitTestVisible = false;
        rowHeading.Effect = LabelShadow();
        Place(rowHeading, 119, 251);
        emptyMessage = MakeText("", 30, FontWeights.Light);
        emptyMessage.IsHitTestVisible = false;
        emptyMessage.Effect = LabelShadow();
        Place(emptyMessage, 119, 401);
        IsVisibleChanged += (_, _) => { if (!IsVisible) StopMotion(); };

        void Place(TextBlock label, double x, double y)
        {
            Canvas.SetLeft(label, x);
            Canvas.SetTop(label, y);
            stage.Children.Add(label);
        }
    }

    internal void Update(ThemeAssets theme, IReadOnlyList<SteamCollection> libraryCollections, string key,
        HorizonTile[] row, int section, int index, bool games, string? title, bool animate)
    {
        animate &= CarouselMotion.Enabled;
        key += "/" + (games || section == 0 ? theme.CoverRevision : theme.CollectionRevision);
        var changedRow = rowKey != key || !ReferenceEquals(assets, theme);
        if (changedRow)
        {
            tileRow.Children.Clear();
            tiles.Clear();
            scrollPosition = index;
            tileRow.BeginAnimation(OpacityProperty, animate
                ? CarouselMotion.AtTargetFrameRate(new DoubleAnimation(.2, 1, TimeSpan.FromMilliseconds(220))) : null);
        }
        else
        {
            foreach (var (tileIndex, tile) in tiles.ToArray())
                if (row.ElementAtOrDefault(tileIndex) != tile.Entry) RemoveTile(tileIndex);
        }
        rowKey = key;
        assets = theme;
        collections = libraryCollections;
        entries = row;
        posterRow = games;
        rowHeading.Text = title ?? "";
        emptyMessage.Text = row.Length == 0 ? games ? "No games in this folder" :
            section == 1 ? "No consoles" : "No collections" : "";
        var changedTarget = index != targetIndex || section != targetSection || changedRow;
        targetIndex = index;
        targetSection = section;
        if (!animate && changedTarget)
        {
            StopMotion();
            scrollPosition = targetIndex;
            sectionPosition = targetSection;
        }
        else if (animate && changedTarget)
        {
            fromScroll = scrollPosition;
            fromSection = sectionPosition;
            motionStart = null;
            if (!moving)
            {
                CompositionTarget.Rendering += Animate;
                moving = true;
            }
        }
        ArrangeStage();
    }

    private void Animate(object? sender, EventArgs e)
    {
        if (e is not RenderingEventArgs frame) return;
        motionStart ??= frame.RenderingTime;
        var t = Math.Clamp((frame.RenderingTime - motionStart.Value).TotalMilliseconds / 265, 0, 1);
        var eased = 1 - Math.Pow(1 - t, 3);
        scrollPosition = fromScroll + (targetIndex - fromScroll) * eased;
        sectionPosition = fromSection + (targetSection - fromSection) * eased;
        ArrangeStage();
        if (t >= 1) StopMotion();
    }

    private void StopMotion()
    {
        if (!moving) return;
        CompositionTarget.Rendering -= Animate;
        moving = false;
        scrollPosition = targetIndex;
        sectionPosition = targetSection;
    }

    private void ArrangeStage()
    {
        for (var i = 0; i < labels.Length; i++)
        {
            var delta = i - sectionPosition;
            var label = labels[i];
            Canvas.SetTop(label, 155 - delta * 56);
            label.Opacity = delta >= 0 ? Math.Max(0, 1 - delta * .36) : Math.Max(0, 1 + delta * 3);
            label.Visibility = label.Opacity > 0 ? Visibility.Visible : Visibility.Hidden;
            label.IsHitTestVisible = label.Opacity > .13 && i >= targetSection;
        }

        if (assets is null) return;
        var first = Math.Max(0, (int)Math.Floor(scrollPosition));
        var last = Math.Min(entries.Length - 1, (int)Math.Ceiling(scrollPosition) + 5);
        foreach (var i in tiles.Keys.ToArray())
            if (i < first || i > last) RemoveTile(i);
        for (var i = first; i <= last; i++)
        {
            var distance = i - scrollPosition;
            if (distance >= 5) continue;
            if (!tiles.TryGetValue(i, out var tile))
            {
                var entry = entries[i];
                var tileIndex = i;
                var media = entry is { Featured: true, Game: { } game }
                    ? CartridgeVisual.Create(game, assets, collections) : null;
                tile = new TileView(entry, TileFace(assets, entry, media), media, () => TileChosen?.Invoke(tileIndex));
                tiles.Add(i, tile);
                tileRow.Children.Add(tile.Face);
            }
            tile.Project(distance, posterRow);
        }
    }

    private void RemoveTile(int index)
    {
        tileRow.Children.Remove(tiles[index].Face);
        tiles.Remove(index);
    }

    private static Border TileFace(ThemeAssets assets, HorizonTile entry, CarouselVisual? media)
    {
        if (media is not null)
            return new Border { Width = 320, Height = 342, Background = Brushes.Transparent, Child = media.Element };

        var grid = new Grid { ClipToBounds = true };
        var face = new Border
        {
            Width = entry.Game is null ? 320 : 228, Height = 342, ClipToBounds = true,
            BorderThickness = new Thickness(2), Child = grid,
            Background = PanelFill
        };
        if (entry.Game is { } game)
        {
            var poster = assets.BoxImage(assets.CoverArt(game), 420);
            if (poster is not null) grid.Children.Add(AnimatedArtwork.View(poster, Stretch.UniformToFill));
            else grid.Children.Add(Icon("\uE7FC", 58));
            return face;
        }

        grid.Children.Add(new Border { Background = PanelHighlight, IsHitTestVisible = false });
        var art = entry.Collection is { } collection ? assets.BoxImage(assets.CollectionCover(collection), 340) :
            assets.BoxImage(entry.Image, 192);
        if (art is not null)
        {
            var image = new Image
            {
                Source = art, Width = entry.Account ? 104 : 182, Height = entry.Account ? 104 : 167,
                Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(24, 24, 0, 0)
            };
            grid.Children.Add(image);
        }
        else
        {
            var glyph = Icon(entry.Icon ?? "", entry.Account ? 66 : 88);
            glyph.HorizontalAlignment = HorizontalAlignment.Left;
            glyph.VerticalAlignment = VerticalAlignment.Top;
            glyph.Margin = new Thickness(30, 35, 0, 0);
            grid.Children.Add(glyph);
        }

        var caption = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(24, 0, 21, 26) };
        var title = MakeText(entry.Title, 33, FontWeights.SemiBold);
        title.TextWrapping = TextWrapping.Wrap;
        title.MaxHeight = 124;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        caption.Children.Add(title);
        if (entry.Subtitle is { } subtitle)
        {
            var facts = MakeText(subtitle, 17, FontWeights.Normal);
            facts.Margin = new Thickness(0, 6, 0, 0);
            facts.TextWrapping = TextWrapping.Wrap;
            caption.Children.Add(facts);
        }
        grid.Children.Add(caption);
        return face;
    }

    private static readonly Brush PanelFill = PanelBrush(new LinearGradientBrush
    {
        StartPoint = new Point(0, 0), EndPoint = new Point(.14, 1),
        GradientStops =
        [
            new(Color.FromRgb(119, 167, 52), 0),
            new(Color.FromRgb(76, 125, 29), .19),
            new(Color.FromRgb(41, 82, 23), .45),
            new(Color.FromRgb(16, 39, 17), .79),
            new(Color.FromRgb(6, 25, 14), 1)
        ]
    });

    private static readonly Brush PanelHighlight = PanelBrush(new RadialGradientBrush
    {
        Center = new Point(.23, 0), GradientOrigin = new Point(.23, 0), RadiusX = .82, RadiusY = .53,
        GradientStops =
        [
            new(Color.FromArgb(150, 227, 243, 140), 0),
            new(Color.FromArgb(61, 197, 225, 104), .43),
            new(Color.FromArgb(0, 197, 225, 104), 1)
        ]
    });

    private static Brush PanelBrush(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    private static TextBlock MakeText(string text, double size, FontWeight weight) => new()
    {
        Text = text, FontFamily = new FontFamily("Segoe UI"), FontSize = size, FontWeight = weight,
        Foreground = HorizonLandscape.Ink
    };

    private static TextBlock Icon(string text, double size) => new()
    {
        Text = text, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = size, Foreground = HorizonLandscape.Ink,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };

    private static DropShadowEffect LabelShadow() => new()
    {
        Color = Colors.Black, BlurRadius = 13, ShadowDepth = 2, Opacity = .8
    };

    private sealed class TileView
    {
        private static readonly Brush SelectedEdge = HorizonLandscape.Brush("#DCF89F");
        private static readonly Brush Edge = HorizonLandscape.Gradient("#A3C66A", "#5C8342", "#253F28");
        private readonly ScaleTransform scale = new();
        private readonly TranslateTransform offset = new();
        private readonly CarouselVisual? media;
        private bool? outlined;
        internal HorizonTile Entry { get; }
        internal Border Face { get; }

        internal TileView(HorizonTile entry, Border face, CarouselVisual? media, Action chosen)
        {
            Entry = entry;
            Face = face;
            this.media = media;
            face.RenderTransform = new TransformGroup { Children = { scale, offset } };
            AutomationProperties.SetName(face, entry.Title);
            if (entry.Enabled) face.Cursor = Cursors.Hand;
            face.MouseLeftButtonDown += (_, e) =>
            {
                if (entry.Enabled) chosen();
                e.Handled = true;
            };
        }

        internal void Project(double distance, bool posters)
        {
            var ahead = Math.Max(0, distance);
            var passed = Math.Min(0, distance);
            var size = 1 / (1 + ahead * .23 + passed * .10);
            var pitch = posters ? 246 : 345;
            var center = 117 + Face.Width / 2 + pitch * ahead / (1 + ahead * .115) + passed * 275;
            var baseline = 632 - 133 * (1 - size) - passed * 27;
            scale.ScaleX = scale.ScaleY = size;
            offset.X = center - Face.Width * size / 2;
            offset.Y = baseline - Face.Height * size;
            Face.Opacity = Math.Clamp((1 + passed * 1.7) * (1 - Math.Max(0, ahead - 3) * .35) *
                (1 - Math.Min(.32, ahead * .10)), 0, 1);
            if (!Entry.Enabled) Face.Opacity *= .65;
            Face.IsHitTestVisible = Entry.Enabled && distance >= -.22 && Face.Opacity > .25;
            Panel.SetZIndex(Face, -(int)(Math.Abs(distance) * 1000));
            var focused = Math.Abs(distance) < .35;
            if (outlined == focused) return;
            outlined = focused;
            if (media is not null) media.SetOutline?.Invoke(focused);
            else Face.BorderBrush = focused ? SelectedEdge : Edge;
        }
    }
}
