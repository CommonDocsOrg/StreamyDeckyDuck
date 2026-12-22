# For AI agents and new developers

StreamyDeckyDuck is a Windows tray app (C#, .NET 10, Windows Forms) that runs a 15-key Stream Deck. It is an unofficial project under
GPL-3.0 only.

**Writing a plugin? Read [docs/plugin-guide.md](docs/plugin-guide.md) and nothing else.** A plugin needs no change to this project.

## Layout

| Path | What |
| --- | --- |
| `Program.cs`, `DeckController.cs`, `Installation.cs` | Start, the main loop, and where a copy keeps its files |
| `Contracts/` | The library that plugins are built against. Changing it can break every plugin |
| `PluginHosting/` | Loads and runs plugins, and checks them |
| `Plugins/` | The plugins that come with the app. The code of `NotepadTools` is in `Examples/` |
| `Examples/` | The examples in the plugin guide. The tests build them, and compare them with the guide |
| `SensorHelper/` | A separate program with administrator rights. Raise its `Version` with every change |
| `Keys/`, `Devices/`, `Windows/`, `Weather/`, `Tray/` | Keys, the deck, Windows, weather, and the icon and settings window |
| `installer/` | The setup program |
| `Tests/` | xunit tests. They need neither a deck nor administrator rights |

## Commands

```powershell
dotnet build StreamyDeckyDuck.csproj -c Release    # warnings are errors
dotnet test Tests -c Release
.\update-app.ps1                                   # builds, and restarts the copy in app\ that the user runs
.\installer\make-installer.ps1                     # makes dist\StreamyDeckyDuck-Setup-0.0.1.exe
app\StreamyDeckyDuck.exe --check-plugin <folder> --pictures <folder> --press <key> | Out-Host
```

## A plugin is done when

1. It builds without warnings.
2. `--check-plugin` ends with `OK: no problems found` and exit code 0, with its keys and tiles pressed and its actions run.
3. You looked at the pictures and every text can be read on a 72 x 72 key.
4. It copes with being offline, with empty settings and with finding nothing.
5. It leaves the bottom row, Back and Home to the user. Taking them over is discouraged unless the page is an immersive experience that needs
   the whole deck. Then it also works with `--check-plugin ... --refuse`.

## Do not

- Commit `deck-settings.json`, its backups, `data/`, `logs/` or `dist/`, or anything personal: names, places, paths, PC details, keys or tokens.
  Tests, examples and pictures use made-up data.
- Ask for administrator rights, or give the sensor helper commands to follow.
- Block: no `Thread.Sleep`, `.Result` or `.Wait()` in a plugin or on the deck's thread.
- Change the app to make a single plugin work.
- Let a plugin receive, delay or block the Home key, or tell plugins the titles of windows.
- Run `update-app.ps1`, `--quit` or the setup program without asking: they close the copy that the user is using.
- Put real app logos in pictures or code.
