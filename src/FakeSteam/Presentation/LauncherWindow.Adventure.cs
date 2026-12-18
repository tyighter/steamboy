using System.Text.Json;

using System.Windows;

using System.Windows.Controls;

using FakeSteam.Windows;

namespace FakeSteam.Presentation;



public partial class LauncherWindow

{

    private bool adventureEnabled;
    private bool AdventureInput => adventureEnabled && gameSearch is null && !desktopMode && !settingsOpen && !detailsOpen &&
        !managementOpen && matchRequest is null;
    private bool adventureHD2D=true,updatingAdventureHD;
    private void AdventureHD2DChanged(object sender,RoutedEventArgs e){if(updatingAdventureHD)return;adventureHD2D=AdventureHD2DCheck.IsChecked==true;try{File.WriteAllText(Path.Combine(settings.BaseDirectory,"adventure-hd2d.json"),JsonSerializer.Serialize(adventureHD2D));}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){log.Write(ex.Message);}Render();}


    private bool xmbEnabled,bladesEnabled;

    private static readonly string[] ThemeKeys = ["standard", "adventure", "xmb", "blades", "horizon", "switch"];
    private int ThemeIndex => switchEnabled ? 5 : horizonEnabled ? 4 : bladesEnabled ? 3 : xmbEnabled ? 2 : adventureEnabled ? 1 : 0;

    private bool updatingThemePicker, cancelThemeDropdown, themeDropdownHandled;

    private int themeBeforeDropdown;

    private string ThemePreferencePath => Path.Combine(settings.BaseDirectory,"theme.json");

    private int adventurePixelDetail = 1;

    private static readonly string[] PixelDetailNames = ["1/4 Screen Size", "Screen Size"];

    private string AdventureDetailPath => Path.Combine(settings.BaseDirectory,"adventure-resolution.json");

    private AdventureWorld? adventure;

    private Game? adventureGame;

    private string AdventurePath => Path.Combine(settings.BaseDirectory,"adventure-mode.json");

    private void LoadAdventureMode()

    {

        try {

            if(File.Exists(ThemePreferencePath)) {

                var saved=JsonSerializer.Deserialize<string>(File.ReadAllText(ThemePreferencePath));

                adventureEnabled=saved=="adventure";xmbEnabled=saved=="xmb";bladesEnabled=saved=="blades";
                horizonEnabled = saved == "horizon";
                switchEnabled = saved == "switch";

            }

            else if(File.Exists(AdventurePath)) adventureEnabled=JsonSerializer.Deserialize<bool>(File.ReadAllText(AdventurePath));

            var hdPath=Path.Combine(settings.BaseDirectory,"adventure-hd2d.json");if(File.Exists(hdPath))adventureHD2D=JsonSerializer.Deserialize<bool>(File.ReadAllText(hdPath));
            if(File.Exists(AdventureDetailPath)) adventurePixelDetail=Math.Clamp(JsonSerializer.Deserialize<int>(File.ReadAllText(AdventureDetailPath)),0,1);

        }

        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException)

        { log.Write($"Could not load Adventure Mode: {ex.Message}"); }

    }

    private bool townMapOpen;
    private void OpenTownMap()
    {
        if(adventure is null||libraryTools is not null||busy||townMapOpen)return;
        var world=adventure;var townGames=world.TownGames;
        var destinations=world.DestinationTowns;
        var map=new ControllerSheet(this,"Town map / "+world.TownName,ThemeIndex){WrapNavigation=true};
        map.SetRows(destinations.Select((name,i)=>$"Warp to {name}{(i==world.CurrentTownIndex?" (here)":"")}").Append("Find a game in this town"));
        map.Rows.SelectedIndex=world.CurrentTownIndex;
        map.Status.Text="A Warp to town · LB / RB Scroll list · B Back";
        int? targetTown=null;Game? targetGame=null;
        map.Chosen+=i=>{if(i<destinations.Count){targetTown=i;map.Close();return;}var games=new ControllerSheet(map,"Find a game / "+world.TownName,ThemeIndex);games.SetRows(townGames.Select((g,index)=>$"Quarter {index/4+1} / {g.Name}"));games.Status.Text="A Travel to the front door · B Back";games.Chosen+=index=>{targetGame=townGames.ElementAtOrDefault(index);games.Close();map.Close();};games.ShowDialog();};
        townMapOpen=true;var wasPaused=world.Paused;world.Paused=true;
        try{map.ShowDialog();}finally{townMapOpen=false;world.Paused=wasPaused;pad.Reset();}
        if(targetTown is {} town)world.WarpTown(town);else if(targetGame is {} game)world.TravelTo(game);
        pad.Reset();
    }
    private void ToggleAdventureMode() => SetTheme(!adventureEnabled);

    private void SetTheme(bool adventureTheme) => ApplyTheme(adventureTheme ? 1 : 0);

    private void ApplyTheme(int index)

    {

        index = Math.Clamp(index, 0, ThemeKeys.Length - 1);

        if(index==ThemeIndex) return;

        try

        {

            Directory.CreateDirectory(settings.BaseDirectory);

            File.WriteAllText(ThemePreferencePath+".pending",JsonSerializer.Serialize(ThemeKeys[index]));

            File.Move(ThemePreferencePath+".pending",ThemePreferencePath,overwrite:true);

            StopViewportScroll();
            performance.Pause();
            adventureEnabled=index==1;xmbEnabled=index==2;bladesEnabled=index==3;
            horizonEnabled = index == 4;
            switchEnabled = index == 5;

            xmbColumn=0;xmbGameIndex=0;xmbGridCollection=null;bladesPage=index==3&&settingsOpen?2:1;bladesFocus=0;bladesInCollection=false;

            if(index==0&&theme is not null)ResetRecent(recent.ElementAtOrDefault(recentIndex)?.Key);

            CancelHover();

            CloseDetails();

            Render();

            // Other themes skip viewport moves, so the selected shelf can still be offscreen.
            if (index == 0) JumpViewportTo(shelf == Shelf.Recent ? RecentPage : CollectionsPage);

        }

        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)

        { log.Write($"Could not save theme: {ex.Message}"); Status.Text="Theme could not be saved."; UpdateThemePicker(); }

    }

    private void UpdateThemePicker()

    {

        if(ThemePicker.IsDropDownOpen) return;

        updatingThemePicker=true;

        try { ThemePicker.SelectedIndex=ThemeIndex; }

        finally { updatingThemePicker=false; }

    }

    private void ThemePickerOpened(object sender,EventArgs e)

    {

        themeBeforeDropdown=ThemeIndex;

        cancelThemeDropdown=false;

        themeDropdownHandled=false;

        settingsRow=SettingsRow.Theme;

    }

    private void ThemePickerChanged(object sender,SelectionChangedEventArgs e)

    {

        if(updatingThemePicker || cancelThemeDropdown || themeDropdownHandled || !settingsOpen || ThemePicker.SelectedIndex<0 || ThemePicker.IsDropDownOpen) return;

        ApplyTheme(ThemePicker.SelectedIndex);

    }

    private void ThemePickerClosed(object sender,EventArgs e)

    {


        if(!settingsOpen || updatingThemePicker) return;

        if(cancelThemeDropdown || themeDropdownHandled) UpdateThemePicker();

        else ApplyTheme(ThemePicker.SelectedIndex);

    }

    private void NavigateThemePicker(PadAction action)

    {

        if(action is PadAction.Up or PadAction.Down or PadAction.Previous or PadAction.Next)

            ThemePicker.SelectedIndex = Math.Clamp(ThemePicker.SelectedIndex + (action is PadAction.Up or PadAction.Previous ? -1 : 1), 0, ThemeKeys.Length - 1);

        else if(action is PadAction.Play or PadAction.Exit or PadAction.Settings)

        {

            themeDropdownHandled=true;

            cancelThemeDropdown=action!=PadAction.Play;

            if(!cancelThemeDropdown) ApplyTheme(ThemePicker.SelectedIndex);

            if(cancelThemeDropdown)

            {

                updatingThemePicker=true;

                ThemePicker.SelectedIndex=themeBeforeDropdown;

                updatingThemePicker=false;

            }

            ThemePicker.IsDropDownOpen=false;

        }

    }

    private void AdventurePixelDetailClicked(object sender,RoutedEventArgs e) => ChangeAdventurePixelDetail(1);

    private void ChangeAdventurePixelDetail(int step)

    {

        var next=(adventurePixelDetail+step+2)%2;

        try

        {

            Directory.CreateDirectory(settings.BaseDirectory);

            File.WriteAllText(AdventureDetailPath+".pending",JsonSerializer.Serialize(next));

            File.Move(AdventureDetailPath+".pending",AdventureDetailPath,overwrite:true);

            adventurePixelDetail=next;

            Render();

        }

        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)

        { log.Write($"Could not save Adventure pixel detail: {ex.Message}"); Status.Text="Pixel detail could not be saved."; }

    }

    private static Vector AdventureMovement(Vector keyboard,Vector controller) => keyboard.LengthSquared>0 ? keyboard : controller;

    private void RenderAdventure()

    {

        UpdateThemePicker();

        updatingAdventureHD=true;try{AdventureHD2DCheck.IsChecked=adventureHD2D;}finally{updatingAdventureHD=false;}
        AdventureHD2DRow.BorderBrush=settingsRow==SettingsRow.AdventureHD2D?System.Windows.Media.Brushes.White:System.Windows.Media.Brushes.Transparent;
        AdventurePixelDetailButton.Content=PixelDetailNames[adventurePixelDetail];

        AdventurePixelDetailRow.BorderBrush=settingsRow==SettingsRow.AdventurePixelDetail ?

            System.Windows.Media.Brushes.White : System.Windows.Media.Brushes.Transparent;

        ThemeSettingsRow.BorderBrush=settingsRow==SettingsRow.Theme ?

            System.Windows.Media.Brushes.White : System.Windows.Media.Brushes.Transparent;

        if(adventureEnabled && adventure is null && theme is not null)

        {

            adventure=new AdventureWorld(recent,BrowseCollections,theme,DisplayMetadata,

                async game => (await gameMedia.Read(game,library.UserDirectory,theme.MediaIdentity(game).SteamId,closing.Token)).Items.ToArray(),

                async game => {

                    adventureGame=game;

                    try { await Play(); }

                    finally { adventureGame=null; }

                });

            adventure.MovementInput = () => {

                if (!IsActive || busy || !startupComplete || !AdventureInput || WindowState != WindowState.Normal)

                    return default;

                var keyboard = new Vector(

                    (System.Windows.Input.Keyboard.IsKeyDown(System.Windows.Input.Key.Right) || System.Windows.Input.Keyboard.IsKeyDown(System.Windows.Input.Key.D) ? 1 : 0)-

                    (System.Windows.Input.Keyboard.IsKeyDown(System.Windows.Input.Key.Left) || System.Windows.Input.Keyboard.IsKeyDown(System.Windows.Input.Key.A) ? 1 : 0),

                    (System.Windows.Input.Keyboard.IsKeyDown(System.Windows.Input.Key.Down) || System.Windows.Input.Keyboard.IsKeyDown(System.Windows.Input.Key.S) ? 1 : 0)-

                    (System.Windows.Input.Keyboard.IsKeyDown(System.Windows.Input.Key.Up) || System.Windows.Input.Keyboard.IsKeyDown(System.Windows.Input.Key.W) ? 1 : 0));

                return touchMovement.LengthSquared>0?touchMovement:AdventureMovement(keyboard,settings.Input != "keyboard" && pad.Connected ? pad.Movement : default);

            };

            adventure.ChoiceChanged += ()=>{if(themeSounds)dialogueSound.Play();};

            adventure.Stepped+=PlayFootstep;

            adventure.TravelRequested+=OpenTownMap;

            adventure.GameActionLabel=game=>primaryAction?.Key==game.Key ? primaryAction.Label switch{"Resume"=>"Resume the adventure","Install"=>"Install in Steam","Installing"=>"View installation",_=>"Begin the adventure"}:

                !game.IsShortcut&&game.InstallDirectory is null?"Install in Steam":"Begin the adventure";

            AdventureHost.Children.Add(adventure);

        }

        if (adventure is not null)
        {
            if (adventureEnabled && !adventurePlayerRequested) RefreshAdventurePlayer();
            if (!adventureEnabled) adventurePlayerRequested = false;
            if (theme is not null) adventure.UseArtwork(theme);
            adventure.PixelDetail = adventurePixelDetail;
            adventure.HD2D = adventureHD2D;
            adventure.SettingsVisible = settingsOpen;
        }

        var visible=adventureEnabled && !detailsOpen;

        AdventureHost.Visibility=visible ? Visibility.Visible : Visibility.Collapsed;

        SceneSurface.Visibility=visible ? Visibility.Hidden : Visibility.Visible;

        if(visible) { CancelHover(); SceneSurface.Effect=null; }

    }

}

