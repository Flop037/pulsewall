# Pulsewall

A live music visualizer that lives on your Windows wallpaper, behind the desktop icons.
It reacts to whatever is playing (Spotify, YouTube, games, anything with sound), and adds widgets: a clock, now playing, a music player, an app launcher, weather, your calendar and more.

Built by Filip Siebert with C# / .NET 10 and WPF.

![Visualizer settings](docs/settings-visualizer.png)

## Download
1. Get `Pulsewall.zip` from the [latest release](../../releases/latest) and unzip it anywhere, for example your Documents folder.
2. Run `Pulsewall.exe`. Nothing else needs installing.
3. The first time, Windows may say **"Windows protected your PC"**, because the app isn't signed with a paid certificate. Click **More info → Run anyway**.
4. Settings opens. The visualizer appears behind your desktop icons as soon as music plays.

To remove it: Settings → General → **Quit Pulsewall**, untick "Start with Windows" first if you turned it on, then delete the folder. Your settings are in `%LOCALAPPDATA%\Pulsewall`.

**Needs:** Windows 10 (version 2004 or newer) or Windows 11, 64-bit.

## Features
- **Seven visualizer styles:** Bars, Ring, Wave, Orb, Orbit, Mountains and Strings, each with shapes and tuning. The Orb swells and sends shockwaves on bass hits.
- **Animated backgrounds** (Glow, Aurora, Gradient, Dust, Solid) that can react to the music, or keep your own wallpaper.
- **Colours:** 14 built-in palettes, a colour picker, palettes of 1–5 colours, and separate colours for the visualizer and the background.
- **Widgets you can drag anywhere and resize (50–200%):**
  - clock (three styles), now playing card, music player with previous / play-pause / next;
  - app launcher with your installed apps' real icons;
  - calendar events from any iCal link (Google, Outlook, iCloud);
  - weather from Open-Meteo (free, no account);
  - calendar, CPU & RAM, battery, note, countdown;
  - a widget builder for your own widgets, with text, tokens like `{time}` or `{song}`, fonts and colours.
- **Saved layouts** you can switch between.
- **Multiple monitors:** pick which screens it covers.
- **Start with Windows** and **auto-pause** while a full-screen game or video is open.
- **Light on your PC:** drawing stops during silence, so idle CPU is close to zero.

![Colours](docs/settings-colours.png)
![Widgets](docs/settings-widgets.png)

## Privacy
- Audio is analysed in memory only. Nothing is recorded or sent anywhere.
- Weather sends only the city you type (and then its map position) to Open-Meteo.
- The calendar link stays on your PC and is never written to the log.
- No accounts, no tracking, no ads.

## Build from source
```powershell
dotnet build
dotnet test
dotnet run --project src/Pulsewall
```
This needs the .NET 10 SDK. To make the standalone exe for a release, run `.\build\publish.ps1`; it writes `artifacts\Pulsewall.zip`.

Set `PULSEWALL_DIAG=1` before starting to log audio, render and monitor stats once per second to `%LOCALAPPDATA%\Pulsewall\log.txt`.

## Layout
```
src/Pulsewall.Core   pure logic (FFT, bands, smoothing, settings, widget text, iCal, weather); unit-tested
src/Pulsewall        WPF app: wallpaper host, visualizer, widgets, audio, media session, tray, settings UI
tests/               xUnit tests for Core
```

## How the wallpaper trick works
Explorer creates a hidden `WorkerW` window when it receives the undocumented message `0x052C`.
- **Classic layout.** The `WorkerW` is a top-level window behind the icon view, and the app becomes its child.
- **Newer Windows 11 layout.** The icon view (`SHELLDLL_DefView`) is a transparent child of `Progman`. The app becomes a layered child of `Progman`, placed just below the icon view.

Widgets you click (the music player and the app launcher) are small separate windows kept just above the wallpaper and below all your apps.

## Licence
MIT, see [LICENSE](LICENSE). Third-party licences are in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
