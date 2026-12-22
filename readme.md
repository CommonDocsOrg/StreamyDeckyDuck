# StreamyDeckyDuck

A Windows app that runs a 15-key Elgato Stream Deck without Elgato's software: a clock with the weather, media keys, app
shortcuts, your most used apps, PC stats and plugins, with a settings window where you drag the keys into place.

This is an unofficial project. It is not affiliated with, endorsed by or supported by Elgato or Corsair. "Elgato" and
"Stream Deck" are their trademarks.

![Home page](docs/home.png)

## What you need

- A Stream Deck with 15 keys (5 x 3). It is tested with the MK.2. Others with 15 keys should work; other sizes do not.
- 64-bit Windows (tested on Windows 11) and the [.NET 10 SDK](https://dotnet.microsoft.com/download) to build it.

## Build and start

```powershell
git clone https://github.com/CommonDocsOrg/StreamyDeckyDuck
cd StreamyDeckyDuck
powershell -ExecutionPolicy Bypass -File .\update-app.ps1
```

This builds the app, puts it in the `app` folder and starts it. Run the last line again after changing the code. The first start
copies `deck-settings.sample.json` to `deck-settings.json`, which is yours to change and is not part of the repository.

The app appears as a duck near the clock. Click the duck for settings, where you can also set your weather location and have
it start with Windows. Right-click it for the connection status, the log and Quit.

Only one program can use the deck. While Elgato's Stream Deck app runs, this one waits, and it connects when that is closed.

## Keys

- **Left column:** Back, Home, and the clock with the weather. Press the clock for the Weather page.
- **Bottom row:** play/pause (hold: previous track), next track, volume down (double tap: mute on/off, hold: mute), volume up.
  The volume down key turns pink while the sound is muted.
- **The other 8 keys:** the current page.

An app key brings up the app's most recent window if it is open. Press again for its next window, and so on.
A folder key does the same for a File Explorer window whose visible tab shows that folder.

## Settings

![Settings window](docs/settings.png)

The window covers the most used settings. Everything is in `deck-settings.json`, which you can also edit; the deck updates
when it is saved, and problems are written to `logs\deck.log`. In JSON, each `\` in a path is written `\\`.
Saving in the window keeps everything in the file except comments. A file in an older format is updated, and a copy of it is kept.

| Setting | Meaning |
| --- | --- |
| `brightness` | 1 to 100. Leave it out to keep the deck's own |
| `weather` | For the clock. `location`: a ZIP code or city, such as `"10001, US"` or `"Paris, France"`; blank turns it off. `unit`: `fahrenheit` or `celsius` |
| `gestures` | `holdMs` and `doubleTapMs`, in milliseconds |
| `colors` | `"#RRGGBB"` for each part |
| `leftBar`, `bottomBar` | 3 and 4 keys |
| `plugins` | For each plugin id: `enabled`, and `settings` with what its `plugin.json` declares |
| `pages` | Each has a `name` and up to 8 `keys`, left to right, then the second row. One must be named `home` |

Kinds of key:

| `type` | Settings |
| --- | --- |
| `app` | `open`: a program, file, folder, `.lnk` shortcut or link. Optional: `label`, `arguments`, and `"newWindow": true` to always open a new window |
| `plugin` | `plugin`: the plugin's id. Optional: `key`, if it has more than one |
| `page` | `page`: the name of the page to open, or `plugin:<id>` for a plugin's page. Optional: `label`, and `icon`: `"sparkle"` or a file to take the icon from |
| `media` | `action`, and optionally `hold` and `doubleTap`: `playPause`, `next`, `previous`, `volumeUp`, `volumeDown`, `mute` (on/off) or `muteOn` |
| `clock` | Optional `page` to open when pressed, and `format`: a [.NET time format](https://learn.microsoft.com/dotnet/standard/base-types/custom-date-and-time-format-strings), such as `"HH:mm"` |
| `back`, `home`, `empty` | None |

To add an installed app, find its ID with this command and use `"shell:AppsFolder\\<ID>"` as `open`:

```powershell
Get-StartApps
```

## Plugins

| Favorite Folders | Weather | PC stats |
| --- | --- | --- |
| ![Favorite Folders](docs/favorite-folders.png) | ![Weather](docs/weather.png) | ![PC stats](docs/pc-stats.png) |

**Arranging keys:** in Settings > Keys, drag keys around the picture of the deck, drag new ones in from the list, or drop
in a program, folder or website link. Dragging a key off the deck removes it. By keyboard: arrows select, Ctrl+arrows move,
Delete removes, Ctrl+Z undoes. A plugin's page can be arranged if its `plugin.json` page has `"list"` with the name of
the `folders` or `picks` setting that it shows, one tile for each item from the first spot.

**Top apps** gives the four apps you use most a key each. While it is on, it counts how often you open or switch to an app,
with recent use counting more. `data\top-apps\usage.json` holds only each app's name, ID and score, and never leaves this PC.
Its settings can keep an app on a key, leave apps out, and clear the history.

**PC stats** shows live readings, every 2 seconds while they are on the deck. Choose and order them in its settings, or drag
them in Settings > Keys. It uses [LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) 0.9.6
(MPL-2.0).

## The sensor helper (optional)

Windows only lets administrators read the temperature, power and clock of the CPU, the motherboard's sensors and case fans, and
drive temperatures. The app itself never has administrator rights. If you want these readings, Settings > Plugins > PC stats has
buttons to install and remove a small helper that does. Windows asks for your permission each time. It needs the
[PawnIO](https://pawnio.eu) driver, which you install yourself.

Exactly what it does:

- Installing copies one program to `C:\Program Files\StreamyDeckyDuck Sensors`, where only administrators can change it, and adds a
  Windows service, `StreamyDeckyDuckSensors`, that runs it as the system account with most of its rights taken away: it cannot
  load drivers or act as other users. Removing deletes both.
- It reads sensors every 2 seconds and sends the readings over a one-way pipe that only the account that installed it can read,
  and only on this PC.
- It takes no commands, runs no plugins, uses no network, and never changes fan speeds or any other hardware setting.
- The app starts it when PC stats is on the deck, and it stops 2 minutes after it was last used.
- The app checks that the pipe belongs to that service, and treats anything odd as no reading.
- `update-app.ps1` does not touch the installed helper. Raise `Version` in `SensorHelper.csproj` with every change to it; the
  settings then say that it needs updating.

## Plugins and safety

**A plugin runs inside the app with your full user rights, and can do anything on this PC that you can.** There is no sandbox.
Only add plugins you trust.
The app loads them only from its own `plugins` folder and never downloads any.

A plugin that throws, or does not respond for 5 seconds, is stopped. Its keys then say so, and pressing one starts it again.

To add one that is already built, put its folder in `app\plugins` and start the app again. To write one:

1. Copy `Plugins\FavoriteFolders` to `Plugins\MyPlugin` and rename the `.csproj` file.
2. In `plugin.json`, change `id`, `name` and `entry` (the DLL), and list its keys, pages and settings.
   Settings can be `text`, `number`, `choice`, `toggle`, `folders`, `pick` or `picks` (one or several items from a list the
   plugin supplies), `action` (a button) or `note` (text that the plugin changes).
3. Write one public class that derives from `DeckPlugin`. `Contracts\DeckPlugin.cs` describes everything it can use.
4. Run `update-app.ps1`, then add its key under Settings > Keys.

**License and your plugins:** plugins use this app's GPL-3.0 code and run inside it. The Free Software Foundation
[regards such plugins as part of one combined program](https://www.gnu.org/licenses/gpl-faq.html#GPLPlugins), so if you share a plugin,
plan to do so under GPL-3.0 or a license compatible with it, with its source. A plugin that you only use yourself needs no
license, and you do not have to share it. This is a summary, not legal advice.

## What leaves your PC

Only weather requests: the place you typed goes to Open-Meteo to find its coordinates, and those go to it for the forecast.
Leave both weather locations blank for none. There is no account, no tracking and no automatic update.

## Tests

```powershell
dotnet test Tests
```

Set `DECK_PICTURES` to a folder to save pictures of the settings window there.

## License and credits

Copyright (C) 2026 StreamyDeckyDuck contributors. This is free software under the GNU General Public License, version 3 only
([LICENSE](LICENSE)). It comes with no warranty.

The libraries it uses are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

[Weather data by Open-Meteo.com](https://open-meteo.com/), [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/), rounded by the
app. Places by [GeoNames](https://www.geonames.org/). Open-Meteo's free service is
[for non-commercial use only](https://open-meteo.com/en/terms); that limits the service, not this app's code. For commercial use,
get a plan from them or turn the weather off.
