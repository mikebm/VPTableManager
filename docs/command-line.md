# Launching a table from the command line

VP Table Manager can play a single table without opening its window. The Pinball Lobby starts every table this way, and you can use it too, from a shortcut, a script or another front end.

## Play one table

```powershell
VPTableManager.exe --play "C:\Tables\Medieval Madness.vpx" --vr
```

This plays the table the same way the **Play** button does, waits for it to close, then exits. The app's window never opens.

- `--play <table>` has to come first, with the table's path right after it.
- The table has to be one the app already lists in **My Tables**, and you need to use the full path it shows for it. Otherwise you get *Table not found in the manager's folders*.
- Add `--vr` to play in VR, or `--cabinet` to play on a pinball cabinet. Leave both out to play on the desktop.
- It counts as a play, just like the **Play** button, so it shows up in your play history.
- The exit code is `0` when the table ran and closed, and `1` when it couldn't start.

It works for every kind of table the app supports (VPX, Future Pinball, Pinball FX and M), as long as that game is set up in the app first.

The program used to be `VrTableManager.exe`. That file is still there and passes its arguments on, so shortcuts and front ends set up with it should keep working.

## Options

| Option | What it does |
|---|---|
| `--vr` | Play in VR instead of on the desktop. |
| `--cabinet` | Play on a pinball cabinet, with the [cabinet settings](vpx-settings.md). |
| `--settings <file>` | Use a different `settings.json` instead of `%APPDATA%\VPTableManager\settings.json`. Play history is kept next to whichever one you use. |
| `--return <exe>` | Start this program when the table closes. |
| `--return-arg <arg>` | One argument for the `--return` program. Repeat it for each argument, in order. |
| `--status <file>` | Write the launch's progress (starting, running, exited, failed) to this JSON file. |
| `--lobby-pid <pid>` | The process id of a Pinball Lobby waiting on this launch. If it's still open when the table closes, `--return` is skipped, so you don't end up with two lobbies. |

The lobby uses `--status` and `--lobby-pid`. You won't usually need them.

## Play a table, then land in the Pinball Lobby

The lobby can't start a table from the lobby's command line. Its `--select` option just picks that table in the ring. To go straight into a table and land in the lobby when you quit, have VP Table Manager play the table and start the lobby afterwards with `--return`. That's what the lobby itself does when you pick a table.

The lobby is `PinballLobby\bin\PinballLobby.exe`, in the folder you unzipped VP Table Manager to. Anything after a lone `--` is passed to the lobby:

```powershell
VPTableManager.exe --play "C:\Tables\Medieval Madness.vpx" --vr `
  --return "<VP Table Manager folder>\PinballLobby\bin\PinballLobby.exe" `
  --return-arg -- --return-arg "--select=C:\Tables\Medieval Madness.vpx"
```

Put in your folder path, and use `PinballLobby.exe`, not `PinballLobby.console.exe`. The `--select` at the end brings the lobby back on the table you just played.

## Start the lobby

```powershell
VPTableManager.exe --lobby --cabinet
```

Starts the lobby without opening VP Table Manager's window: `--cabinet` for a pinball cabinet's screens, `--vr` for a headset (or a desktop window when none is running). With neither, the mode picked on My Tables decides.

## Pinball Lobby options


These go after `--` on the lobby's command line, for example `PinballLobby.exe -- --select=<table>`.

| Option | What it does |
|---|---|
| `--cabinet` | The cabinet lobby (see [On a pinball cabinet](pinball-lobby.md#on-a-pinball-cabinet)). Put `--xr-mode off` before the `--` with it, so no VR software is started. |
| `--select=<table>` | Start with this table picked (its full path, as My Tables shows it). Without it, the lobby opens on the table you played last. |
| `--settings=<file>` | Use a different VP Table Manager `settings.json`. |
| `--state=<file>` | Use a different file for the lobby state (filter, height). |
