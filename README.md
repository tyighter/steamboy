# Introducing SteamBoy

[Download SteamBoy](https://github.com/tyighter/steamboy/releases/latest) · [Windows setup](docs/playtest.md) · [Build from source](docs/build.md) · [License](LICENSE)

![SteamBoy 3D library with EarthBound selected](docs/steamboy-screenshot.png)

[Customize the included PNG artwork](docs/playtest.md#replace-png-artwork)

## What is it?

SteamBoy is essentially a gaming frontend that operates on top of Steam Big Picture, handing off to the Steam overlay when you launch a game. It's designed to be navigated entirely with a controller, and it's got a lot of little features geared towards recomps, and classic console games.

## Why?

Because I really like Steam's overlay and controller stuff, but Steam Big Picture can be slow and somewhat limited. You can add non-Steam games, but it doesn't particularly like them.

The idea behind SteamBoy is that a game library should feel like a game library, regardless of where those games came from. Whether it's a Steam game, an Epic game, a recompilation, an emulated game, or some standalone executable, it should get proper artwork, metadata, screenshots, trailers, and a place in your library. Everything should be on more or less equal footing.

## Why don’t you use playnite or something like that?

I don’t want to.

![Pokémon Pokopia details with cover art and a gameplay preview](docs/screenshots/steamboy-02.png)

## How does it work?

It should automatically link up with your existing Steam library and collections. It can also detect installed Epic games.

Want to add something new? Place a shortcut in the appropriate folder in SteamBoy's shortcuts directory, and it'll find it, identify it, and sort it accordingly. If you put a shortcut into the N64 folder, for example, it'll import it, put it in an N64 collection, and treat it as an N64 game. It will use the shortcut name to help find the right game, so try and name it good. There’s also a file picker in the app that can import an exe.

SteamBoy also integrates with Steam's own shortcuts, artwork, and collections rather than keeping everything completely separate.

## What do you mean by treating it as an N64 game?

It'll dress the cover art you've selected for the game up like an N64 game box, complete with an era-appropriate ESRB rating. For N64 games, you can also select which of the classic wireframe badges you want on the box: single-player, multiplayer, Controller Pak, Rumble Pak, Transfer Pak, and Expansion Pak.

When you launch the game, it'll show a 3D model of an N64 cartridge, using the game's horizontal artwork as the cartridge label.

The same principle applies to other consoles, with their own distinctive packaging, discs, and cartridges. There are even special cover treatments for certain console exclusives and Pokémon games.

And because the platform a game is presented as doesn't necessarily have anything to do with how it's actually running, your native PC port of an N64 game can sit quite happily alongside your emulated N64 games.

![N64 cover badge settings over the 1080° Snowboarding details page](docs/screenshots/steamboy-03.png)

## Does that work for every console?

As of now, SteamBoy has platform-specific artwork and packaging support for:

- Nintendo: NES, SNES, N64, GameCube, Wii, Wii U, Switch, and Switch 2.
- Nintendo handhelds: Game Boy, Game Boy Color, Game Boy Advance, DS, and 3DS.
- PlayStation: PS1, PS2, PS3, PS4, PS5, PSP, and Vita.
- Xbox: Xbox and Xbox 360.
- PC: Steam and Epic Games.

![Advance Wars details in SteamBoy with Game Boy Advance cartridge art and gameplay screenshots](docs/screenshots/advance-wars.png)

The automatic cover overlays are optional.

![Platform collections with the Nintendo 64 collection selected](docs/screenshots/steamboy-04.png)

## What about those 3D game boxes?

Games can be displayed as either flat covers or 3D boxes with platform-specific proportions.

There's an Asset Workbench that lets you individually customize the artwork on the visible faces of a box. You can pull artwork from LaunchBox, supply your own images, generate spines using game logos and background colours, or just use a solid colour.

You can also adjust image positioning, rotation, and cropping to get things looking the way you want.

![Asset Workbench editing the 3D Mario Kart 8 Deluxe box](docs/screenshots/steamboy-05.png)

Don't particularly fancy going through your entire library looking for games that are missing spine artwork? There's a wizard that scans your library and presents you with suggested artwork to approve one game at a time.

## Are there themes?

You betcha.

The themes aren't just different colour schemes. They're entirely different dashboard layouts, inspired by classic console interfaces, including Xbox 360 Blades, and PlayStation's XMB.

They have their own layouts, animations, navigation styles, and ways of presenting your game library.

![XMB-style theme with Advance Wars 2 selected](docs/screenshots/steamboy-06.png)

![Xbox 360 Blades-style theme showing favourites and recently played games](docs/screenshots/steamboy-07.png)

![Adventure theme showing the game library as a pixel-art village](docs/screenshots/steamboy-08.png)

There are also options for adjusting things like cover spacing, presentation, and whether your game boxes are displayed in 2D or 3D.

## What about animated backgrounds?

Open **Settings → Wallpaper → Wallpaper Engine** to browse installed wallpapers. Choose **Use live scene** or **Use live wallpaper** to display a scene or web wallpaper as Wallpaper Engine renders it. Use **Wallpaper alignment** to frame the top, center, or bottom of the wallpaper. SteamBoy also accepts an MP4, a folder of MP4s, or a static image.

## Can I add games and change launch options from within the interface?

Yes. You can import games, change their launch options and arguments, correct their metadata matches, override their platform, and customize their artwork.

The intention is that you shouldn't have to leave the couch and go digging around on your desktop every time you want to change something.

![Launch options for Pokémon Alpha Sapphire](docs/screenshots/steamboy-09.png)

## That sounds cool, but don't you think it seems like a hassle to leave Big Picture Mode to find a picture and then come back to apply it?

I do!

That's why, if you supply your SteamGridDB API key, you can browse SteamGridDB and directly apply artwork from there, all within SteamBoy, using your controller.

You can do this for covers, horizontal artwork, logos, hero images, and other supported assets.

![Browsing SteamGridDB cover art for 1080° Snowboarding](docs/screenshots/steamboy-10.png)

## What about trailers?

SteamBoy supports game trailers from youtube and can cache them locally, so you're not constantly downloading the same videos every time you browse your library.

## What if my games are in Recomp Launcher?

This integration is experimental for now, but there's a dedicated menu that shows the games you've installed through Recomp Launcher, along with information about their respective projects and installation statuses.

In theory, you should be able to import a game into SteamBoy with a single click, provided it's marked as ready to play in Recomp Launcher.

Sometimes, however, you might have set up a recomp outside of Recomp Launcher, and Recomp Launcher will still insist that it needs setup. If you know the game is actually working, there's a manual import button that opens the game's folder in a file picker so you can select the appropriate executable yourself.

![Recomp Launcher integration in SteamBoy](docs/screenshots/steamboy-11.png)

## My game got imported, but SteamBoy thinks it's something else. What now?

There's a button to fix the match. You can search for the correct game without having to remove and reimport it.

You can also manually change how a game is presented if, for example, you want a remake or a native PC port to appear as a game for its original console.

## There’s not a lot of screen shots for this one game?

Activate the screenshotter from the details page of the game. For the next session, it’ll grab a screenshot every five minutes (or the number you specified in settings). When you’re done playing, it’ll ask you to pick the good ones, and it’ll add that to that game’s metadata.

## Do I still get all the benefits of Steam Input?

That's the whole idea.

SteamBoy isn't intended to replace Steam altogether. I like Steam Input, the Steam overlay, and the ability to configure controllers on a per-game basis. I just wanted a better interface for getting to my games, particularly the ones that didn't come from the Steam store.

SteamBoy handles the presentation and library management while still making use of Steam's existing functionality.

![Steam Input controller layout for Perfect Dark](docs/screenshots/steamboy-12.png)

## So, who is this for?

Probably people like me, who have accumulated a ridiculous collection of games from different platforms, enjoy tinkering with recompilations and native PC ports, spend an unreasonable amount of time making their game libraries look nice, and miss when console dashboards had a bit of personality.

I wanted something that felt like a console rather than a PC running a bunch of different launchers.

## Who made it?

Codex did the coding, I made all the main visual assets (Cover overlays/cartridges/collection covers, etc). The pixel graphics for the adventure theme came from decomped games and some of it is generated.

## Where did you get that poster?

I either made it myself or I found it on Steamgrid.

