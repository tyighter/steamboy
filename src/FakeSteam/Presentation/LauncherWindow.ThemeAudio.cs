using System.Text.Json;

using System.Windows;

using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow

{

    private readonly NavigationSound xmbSound=new(style:1),bladeSound=new(style:2),footstepSound=new(style:3);

    private NavigationSound? ambience;private bool preparingAmbience;private bool themeSounds=true,adventureAmbience=true;

    private sealed record AudioOptions(bool ThemeSounds=true,bool AdventureAmbience=true);

    private void ToggleThemeSoundsClicked(object sender,RoutedEventArgs e){themeSounds=!themeSounds;SaveAudioOptions();Render();}
    private void ToggleAmbienceClicked(object sender,RoutedEventArgs e){adventureAmbience=!adventureAmbience;SaveAudioOptions();Render();}
    internal static bool StartupSoundEnabled()
    {
        try { return ReadAudioOptions(PortableStorage.RuntimeDirectory).ThemeSounds; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return true; }
    }

    private static AudioOptions ReadAudioOptions(string directory)
    {
        var path = Path.Combine(directory, "audio-options.json");
        return File.Exists(path) ? JsonSerializer.Deserialize<AudioOptions>(File.ReadAllText(path)) ?? new() : new();
    }

    private void LoadAudioOptions(){try{var options=ReadAudioOptions(settings.BaseDirectory);themeSounds=options.ThemeSounds;adventureAmbience=options.AdventureAmbience;}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or JsonException){log.Write(ex.Message);}}

    private void SaveAudioOptions(){File.WriteAllText(Path.Combine(settings.BaseDirectory,"audio-options.json"),JsonSerializer.Serialize(new AudioOptions(themeSounds,adventureAmbience)));UpdateThemeAudio();}

    private void PlayThemeNavigation(){if(!startupComplete||!themeSounds)return;(adventureEnabled?dialogueSound:xmbEnabled?xmbSound:bladesEnabled?bladeSound:navigationSound).Play();}

    private void PlayFootstep(){if(themeSounds&&IsActive&&!settingsOpen&&!busy&&libraryTools is null)footstepSound.Play();}

    private bool WantsAmbience=>!desktopMode&&adventureAmbience&&adventureEnabled&&startupComplete&&IsActive&&!detailsOpen&&!settingsOpen&&!busy&&WindowState==WindowState.Normal;

    private async void UpdateThemeAudio(){

        if(!WantsAmbience){ambience?.Stop();return;}

        if(ambience is not null){ambience.PlayLoop();return;}if(preparingAmbience)return;preparingAmbience=true;

        try{await Task.Run(()=>NavigationSound.Prepare(4));if(!closing.IsCancellationRequested){ambience=new NavigationSound(style:4);if(WantsAmbience)ambience.PlayLoop();}}catch(Exception ex)when(ex is IOException or InvalidOperationException){log.Write("Adventure ambience: "+ex.Message);}finally{preparingAmbience=false;}

    }

    private void DisposeThemeAudio(){xmbSound.Dispose();bladeSound.Dispose();footstepSound.Dispose();ambience?.Dispose();}

}

