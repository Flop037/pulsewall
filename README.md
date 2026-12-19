# Pulsewall

A live music visualizer that lives on your Windows wallpaper, behind the desktop icons.
It reacts to whatever is playing (Spotify, YouTube, VLC, games) and shows the current track.

Built by Filip Siebert with C# / .NET 10 and WPF.

## Features
- **Wallpaper layer.** It renders behind the desktop icons on Windows 10 and on Windows 11, including the newer "raised desktop" shell. It re-attaches by itself if Explorer restarts or monitors change.
- **Three visualizer styles.** All of them use the system audio through WASAPI loopback and a 2048-point FFT, grouped into log-spaced bands.
  - **Bars:** they rise fast, fall with gravity, and have floating peak caps.
  - **Ring:** mirrored spokes around a circle, with the bass at the top.
  - **Wave:** a smooth filled curve through the band levels.
- **Clock widget.** There are three styles: Stacked (big time and date), Minimal, and Mono (with seconds). It uses fonts that ship with Windows, a localised date, and 24-hour or 12-hour time. It updates exactly on the minute, so it costs nothing in between.
- **Now playing card.** It shows the title, artist and cover art from the Windows media session, so it needs no accounts or per-app plugins.
- **Widget positions.** Each widget can sit in any corner or in the centre; for example, the clock can go inside the ring.
- **Multiple monitors.** It can cover the main monitor only, or all monitors. Each monitor's own wallpaper and fit mode is reproduced (Fill, Fit, Stretch, Centre, Tile, Span).
- **Start with Windows.** This uses the per-user Run key, so it needs no admin rights and shows in Task Manager → Startup apps.
- **Auto-pause.** It stops drawing and capturing while a full-screen game, video or slideshow is open on a covered monitor.
- **Tray icon.** Left-click it to open settings; right-click it to pause or quit.
- **Live settings.** Changes apply instantly and are saved to `%LOCALAPPDATA%\Pulsewall\settings.json`.
- **Idle cost.** Rendering stops during silence, so idle CPU is close to zero. While music plays it uses about 2% of an 8-core laptop CPU.
- **Privacy.** Audio is analysed in memory only. Nothing is recorded or sent anywhere.

## Diagnostics
Set `PULSEWALL_DIAG=1` before starting. The app then logs audio, render and monitor stats once per second to `%LOCALAPPDATA%\Pulsewall\log.txt`.

## Build and run
```powershell
dotnet build
dotnet test
dotnet run --project src/Pulsewall
```
This needs the .NET 10 SDK. If it is installed per-user, set `DOTNET_ROOT` to its folder and add that folder to `PATH`.

## Layout
```
src/Pulsewall.Core   pure logic (FFT, bands, smoothing, settings, clock text, full-screen rules); unit-tested
src/Pulsewall        WPF app: wallpaper host, visualizer, widgets, audio, media session, tray, settings UI
tests/               xUnit tests for Core
```

## How the wallpaper trick works
Explorer creates a hidden `WorkerW` window when it receives the undocumented message `0x052C`.
- **Classic layout.** The `WorkerW` is a top-level window behind the icon view, and the app becomes its child.
- **Newer Windows 11 layout.** The icon view (`SHELLDLL_DefView`) is a transparent child of `Progman`. The app becomes a child of `Progman`, placed just below the icon view.

## Roadmap
- ~~v2: clock widget, ring and wave visualizers, multiple monitors, start with Windows, auto-pause in full-screen games~~ (done)
- v3: synced lyrics, a full-screen now-playing view, profiles.
