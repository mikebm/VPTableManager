# Developing VP Table Manager

This page is for working on the code. If you just want to play, the [README](README.md) and the guides in [docs](docs) are what you need.

## What you need

- Windows
- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Godot 4.7.2 .NET](https://godotengine.org/download) for the Pinball Lobby. It has to be the .NET edition, since the lobby is C#.
- A headset with an OpenXR runtime, and the pinball games themselves, if you want to play. You don't need any of that to build, run the tests, or open the lobby on the desktop.
- Optional: Visual Studio Build Tools with **Desktop development with C++**, for the two UEVR plugins in `Plugins\` (Pinball FX / M in VR). Build them with `Plugins\PfxFix\build.ps1` and `Plugins\PfxPanels\build.ps1` before building the app; without them the app builds and runs, minus those two features. `scripts\release.ps1` needs them.

## Build and run

```powershell
dotnet build VPTableManager.slnx
```

```powershell
dotnet run --project VPTableManager
```

```powershell
godot --path PinballLobby
```

Open the manager once before the lobby. It saves where its exe is, and the lobby launches tables through it. Without a headset the lobby opens in a window with keyboard controls.

## Tests

All tests of both apps (xUnit):

```powershell
dotnet test SmokeTest
```

One test class, or tests by name:

```powershell
dotnet test SmokeTest --filter "FullyQualifiedName~PupPackTests"
```

The Pinball Lobby's own self-test:

```powershell
godot --headless --path PinballLobby -- --selftest
```

The tests leave GitHub alone by default: they use the catalog the app saved (downloading it only when there's none), and the checks against GitHub's API are reported as skipped unless `VPTM_LIVE=1` is set, which is set by `scripts/release.ps1`. GitHub allows 60 unauthenticated API calls an hour per address, and the app itself needs some of those. Checks against real VPX tables are skipped by default; set `VPTM_TEST_TABLES_DIR` to a table folder to run them explicitly. The tests change global state, so they run one at a time.

Running the app or the lobby from source renames the files of an install from before the rename, the same as installing a release does. The tests and the release script don't: they set `VPTM_RENAME_ONLY_UNDER` to the temp folder, and nothing outside it is renamed.

## Projects

| Project | What it is |
| --- | --- |
| [VPTableManager](VPTableManager/README.md) | The Avalonia desktop app: browsing, installing, setup and launching. |
| [VPTableManager.Core](VPTableManager.Core/VPTableManager.Core.csproj) | Everything that isn't UI: models, installs, engines, play tracking and the lobby's logic. The lobby uses it too. |
| [PinballLobby](PinballLobby/README.md) | The Godot C# Pinball Lobby. |
| [LegacyLauncher](LegacyLauncher/LegacyLauncher.csproj) | `VrTableManager.exe`: starts `VPTableManager.exe`, for shortcuts and updates from before the rename. |
| [SmokeTest](SmokeTest/SmokeTest.csproj) | xUnit tests for both apps. |
| [tools/IconGen](tools/IconGen/IconGen.csproj) | Makes the app icon. |

[PinballLobby/CABINETS.md](PinballLobby/CABINETS.md) explains how the lobby reads a table's cabinet, picks its art, builds the playfield's depth and picks its 3D toys.

## Pinball Lobby options for development

These go after `--` on the lobby's command line, for example `godot --path PinballLobby -- --borrow-all`. Use `PinballLobby.console.exe` (or Godot's console exe) for the ones that print, so the output shows in the terminal.

| Option | What it does |
|---|---|
| `--selftest` | Run the in-engine self-test and quit. |
| `--screenshot=<png>` | Desktop only (`--xr-mode off`): save one frame and quit. `--pitch`, `--fov` and `--cam-y` move the camera; `--shot-wait=<seconds>` waits longer than the default 6 for pictures still downloading. |
| `--perf-trace[=steps]` | Step through the tables on its own and print every slow frame. |
| `--borrow-all` | Show every table on the default cabinet. |
| `--no-depth` | Show the playfield video flat, to compare. |
| `--toys` | Show the 3D toys from each table on its playfield (every table in view), in place of parallax on every table, whatever Setup says (Setup's "Playfield depth: 3D toys"). `--toy-budget=<vertices>` changes the most a table's toys may have (1,700,000); the log says why a table gets none. |
| `--toy-stats` | Print draw calls, triangles and video memory every 2 seconds, to compare with and without `--toys`. |
| `--dump-cabinet=<table.vpx>` | Save that table's VR cabinet as the default cabinet, then quit. |
| `--prepare-tables` | Read every table's cabinet and pictures into the cache, then quit. Setup's PREPARE TABLES runs this. |

A ROM table's attract music is recorded by the manager, not the lobby: `VPTableManager.exe --record-rom-audio <rom> <table folder> <table.vpx> <seconds> <pinmame64.dll>` records one ROM into `%APPDATA%\VPTableManager\pinball-lobby\attract-audio` and exits with 0 (recorded), 10 (gave nothing, remembered) or 11 (failed, tried again later). GENERATE ATTRACT MUSIC and the other ways in run several of these at once (`RomAudioBatch`); the lobby's fallback runs one. Set `VPTM_DATA_DIR` to record into a test cache instead of yours.

From source, the manager starts the lobby in the Godot editor it downloads to `%LOCALAPPDATA%\VPTableManager\godot\`. To return to it with `--play … --return`, point `--return` at that `Godot_v…_mono_win64.exe` and add `--return-arg --path --return-arg "<repo>\PinballLobby"` before the `--`.

## Adding VPMU machines

When a new VPMU version comes out, run [`scripts/update-vpmu-machines.ps1`](scripts/update-vpmu-machines.ps1) and look at the diff:

```powershell
.\scripts\update-vpmu-machines.ps1
```

- **Stern SPIKE 2:** it writes `Spike2Machines.cs` from the list in VPMU's latest release. New versions of a listed machine need no change.
- **Other makers:** it lists the games that Get ROM has no page for. To add one, put the maker's page and the file's name in `VpmuUpdate.cs`. That only works for a game made from one file that the maker has on its site.

## Releasing

[`scripts/release.ps1`](scripts/release.ps1) builds a Windows release and publishes it on GitHub:

```powershell
.\scripts\release.ps1 -Version 1.0.0 -NoPublish   # build and zip only, into artifacts\release
.\scripts\release.ps1 -Version 1.0.0              # also tag v1.0.0 and create the GitHub release
```

It runs the tests (`dotnet test SmokeTest`), publishes the manager for win-x64 with a .NET laid out beside it (`host`, `shared`), exports the Pinball Lobby with the `Windows` preset into `PinballLobby\bin` to run on that same .NET (so players don't need .NET or Godot), builds `VrTableManager.exe` (LegacyLauncher) beside `VPTableManager.exe`, and attaches `VPTableManager-<version>-win-x64.zip` to the release, with a second copy named `VrTableManager-<version>-win-x64.zip` for the updater in 0.20.3 and earlier (every release needs it), each with its `.sha256`. The release notes end with GitHub's generated change list. The export needs Godot's .NET export templates installed. The working tree has to be clean and pushed. Other options: `-Draft`, `-Prerelease`, `-Notes "…"` or `-NotesFile notes.md`, `-SkipTests`, `-Repo owner/name`.

For GitHub it uses `GITHUB_TOKEN` or `GH_TOKEN` if set, then the GitHub CLI's sign-in, then the credential Git already has for github.com. The token needs `contents: write` on the repo.
