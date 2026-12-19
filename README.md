# Pulsewall

A live music visualizer that lives on your Windows wallpaper, behind the desktop icons.
It reacts to whatever is playing (Spotify, YouTube, VLC, games) and shows the current track.

Built by Filip Siebert with C# / .NET 10 and WPF.

## Features (MVP)
- **Wallpaper layer.** It renders behind the desktop icons on Windows 10 and on Windows 11, including the newer "raised desktop" shell. It re-attaches by itself if Explorer restarts.
- **Bars visualizer.** It takes the system audio through WASAPI loopback and runs a 2048-point FFT, grouped into log-spaced bands. Bars rise fast and fall with gravity, with floating peak caps.
- **Now playing card.** It shows the title, artist and cover art from the Windows media session, so it needs no accounts or per-app plugins.
- **Tray icon.** Left-click it to open settings; right-click it to pause or quit.
- **Settings.** You can change the colour (presets or hex), bar count, height, sensitivity, and the card's on/off state and corner. They are saved to `%LOCALAPPDATA%\Pulsewall\settings.json`.
- **Idle cost.** Rendering stops when there is no sound, so idle CPU is close to zero.
- **Privacy.** Audio is analysed in memory only. Nothing is recorded or sent anywhere.

## Build and run
```powershell
dotnet build
dotnet test
dotnet run --project src/Pulsewall
```
This needs the .NET 10 SDK. If it is installed per-user, set `DOTNET_ROOT` to its folder and add that folder to `PATH`.

## Layout
```
src/Pulsewall.Core   pure logic (FFT, band mapping, smoothing, settings); unit-tested
src/Pulsewall        WPF app: wallpaper host, audio, media session, tray, settings UI
tests/               xUnit tests for Core
```

## How the wallpaper trick works
Explorer creates a hidden `WorkerW` window when it receives the undocumented message `0x052C`.
- **Classic layout.** The `WorkerW` is a top-level window behind the icon view, and the app becomes its child.
- **Newer Windows 11 layout.** The icon view (`SHELLDLL_DefView`) is a transparent child of `Progman`. The app becomes a child of `Progman`, placed just below the icon view.

## Roadmap
- v2: clock widget, ring and wave visualizers, multiple monitors, start with Windows, auto-pause in full-screen games.
- v3: synced lyrics, a full-screen now-playing view, profiles.
