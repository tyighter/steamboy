using System.Text.Json;
using System.Windows;
using System.Windows.Threading;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private sealed record EffectPreferences(double Disc = 0, double Cartridge = 0, int DiscBaseline = 1,
        double BladesOpacity = 80, bool BladesOpaqueSides = true, bool BladesWhiteText = false, bool BladesGemShading = true,
        bool StandardBoxes = true, bool StandardAngles = true, bool StandardSelector = false, bool XmbBoxes = false,
        double CoverSpacing = 100, double XmbSpacing = 100, double CartridgeTilt = GameCase.DefaultCartridgeTilt,
        int CartridgeBaseline = 1);
    private bool effectSettingsReady;
    private readonly DispatcherTimer effectSaveTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private string EffectSettingsPath => Path.Combine(settings.BaseDirectory, "effect-strength.json");

    private void SetupEffectSettings()
    {
        var migrateDisc = false;
        var migrateCartridge = false;
        try
        {
            if (File.Exists(EffectSettingsPath) &&
                JsonSerializer.Deserialize<EffectPreferences>(File.ReadAllText(EffectSettingsPath)) is { } saved)
            {
                BladesGemCheck.IsChecked=saved.BladesGemShading;
                StandardBoxesCheck.IsChecked = saved.StandardAngles && saved.StandardBoxes;
                XmbBoxesCheck.IsChecked = saved.XmbBoxes;
                XmbSpacingSlider.Value = double.IsFinite(saved.XmbSpacing)
                    ? Math.Clamp(saved.XmbSpacing, XmbSpacingSlider.Minimum, XmbSpacingSlider.Maximum) : 100;
                CoverSpacingSlider.Value = double.IsFinite(saved.CoverSpacing) ? Math.Clamp(saved.CoverSpacing, 0, 180) : 100;
                StandardAnglesCheck.IsChecked = saved.StandardAngles;
                StandardSelectorCheck.IsChecked = saved.StandardSelector;
                BladesOpaqueSidesCheck.IsChecked=saved.BladesOpaqueSides;BladesWhiteTextCheck.IsChecked=saved.BladesWhiteText;
                migrateDisc = saved.DiscBaseline < 2;
                migrateCartridge = saved.CartridgeBaseline < 2;
                BladesOpacitySlider.Value=double.IsFinite(saved.BladesOpacity)?Math.Clamp(saved.BladesOpacity,0,100):80;
                DiscStrengthSlider.Value = double.IsFinite(saved.Disc) ? Math.Clamp(migrateDisc?saved.Disc/2-50:saved.Disc,-100,100) : 0;
                CartridgeStrengthSlider.Value = double.IsFinite(saved.Cartridge)
                    ? Math.Clamp(migrateCartridge ? saved.Cartridge / 2 - 50 : saved.Cartridge, -100, 100) : 0;
                CartridgeTiltSlider.Value = double.IsFinite(saved.CartridgeTilt)
                    ? Math.Clamp(saved.CartridgeTilt, CartridgeTiltSlider.Minimum, CartridgeTiltSlider.Maximum) : GameCase.DefaultCartridgeTilt;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { log.Write($"Could not read effect strength: {ex.Message}"); }
        ApplyStandardCarouselOptions();
        effectSettingsReady = true;
        UpdateEffectLabels();
        effectSaveTimer.Tick += (_, _) => SaveEffectStrength();
        Closed += (_, _) => { if (effectSaveTimer.IsEnabled) SaveEffectStrength(); };
        if (migrateDisc || migrateCartridge) SaveEffectStrength();
    }

    internal double EffectStrength(bool disc) =>
        2 * (1 + (disc ? DiscStrengthSlider.Value : CartridgeStrengthSlider.Value) / 100);

    private void EffectStrengthChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!effectSettingsReady) return;
        UpdateEffectLabels();
        if (ReferenceEquals(sender, CoverSpacingSlider))
        {
            ApplyStandardCarouselOptions();
            Render(false);
        }
        if (ReferenceEquals(sender, CartridgeTiltSlider)) Render(false);
        effectSaveTimer.Stop();
        effectSaveTimer.Start();
    }

    private void BladesAppearanceChanged(object sender,RoutedEventArgs e){
        if(!effectSettingsReady)return;
        UpdateEffectLabels();settingsAppearance=-1;ApplySettingsAppearance();ApplyDetailsAppearance();
        effectSaveTimer.Stop();effectSaveTimer.Start();
    }

    private void UpdateEffectLabels()
    {
        CoverSpacingLabel.Text = $"{CoverSpacingSlider.Value:0}%";
        XmbSpacingLabel.Text = $"{XmbSpacingSlider.Value:0}%";
        BladesOpacityLabel.Text=BladesOpacitySlider.Value.ToString("0")+"%";
        BladesView.GemShading=BladesGemCheck.IsChecked==true;
        BladesView.OpaqueSides=BladesOpaqueSidesCheck.IsChecked==true;
        BladesView.WhiteText=BladesWhiteTextCheck.IsChecked==true;
        BladesView.PaneOpacity=BladesOpacitySlider.Value/100;
        if(bladesEnabled&&SettingsPanel.Background is {} background)background.Opacity=BladesView.PaneOpacity;
        DiscStrengthLabel.Text = DiscStrengthSlider.Value.ToString("+0;-0;0") + "%";
        CartridgeStrengthLabel.Text = CartridgeStrengthSlider.Value.ToString("+0;-0;0") + "%";
        CartridgeTiltLabel.Text = $"{CartridgeTiltSlider.Value:0}\u00B0";
        Cases.SetCartridgeTilt(CartridgeTiltSlider.Value);
        XmbView.CartridgeTilt = CartridgeTiltSlider.Value;
    }

    private void SaveEffectStrength()
    {
        effectSaveTimer.Stop();
        try
        {
            Directory.CreateDirectory(settings.BaseDirectory);
            File.WriteAllText(EffectSettingsPath + ".pending",
                JsonSerializer.Serialize(new EffectPreferences(DiscStrengthSlider.Value, CartridgeStrengthSlider.Value, 2,
                    BladesOpacitySlider.Value, BladesOpaqueSidesCheck.IsChecked == true, BladesWhiteTextCheck.IsChecked == true,
                    BladesGemCheck.IsChecked == true, standardBoxes, StandardAnglesCheck.IsChecked == true,
                    StandardSelectorCheck.IsChecked == true, XmbBoxesCheck.IsChecked == true, CoverSpacingSlider.Value,
                    XmbSpacingSlider.Value, CartridgeTiltSlider.Value, CartridgeBaseline: 2)));
            File.Move(EffectSettingsPath + ".pending",EffectSettingsPath,overwrite:true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { log.Write($"Could not save effect strength: {ex.Message}"); Status.Text = "Effect settings could not be saved."; }
    }
}
