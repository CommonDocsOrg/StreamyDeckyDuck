# Writing a plugin for StreamyDeckyDuck

A plugin adds live keys, whole pages of keys, and its own settings to StreamyDeckyDuck. It is a .NET class library (a DLL) and a
`plugin.json` file, together in one folder. This guide is all you need, whether you are a person or an AI agent. You do not
need a Stream Deck: the app can run your plugin without one, report mistakes and save pictures of its keys.

**In short:** copy the Counter example, change it, `dotnet build`, run `--check-plugin`, copy the output to the plugins folder, restart
the app, and put the key on the deck in Settings > Keys.

## 1. What you need

- 64-bit Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download). The app does not need the SDK, but building a plugin does.
  Check with `dotnet --version`: it must start with 10.
- StreamyDeckyDuck, in one of two ways. The rest of the guide uses these two PowerShell variables, so set them first:

Installed with the setup program:

```powershell
$deck = "$env:LOCALAPPDATA\Programs\StreamyDeckyDuck"
$plugins = "$env:LOCALAPPDATA\StreamyDeckyDuck\plugins"
```

Built from source (run `update-app.ps1` in the project once; change the path to yours):

```powershell
$deck = "C:\path\to\StreamyDeckyDuck\app"
$plugins = "$deck\plugins"
```

| | Installed | From source |
| --- | --- | --- |
| The library to build against | `$deck\StreamyDeckyDuck.Plugins.dll`, with its comments in the `.xml` beside it | the same |
| The examples | `$deck\plugin-kit` | `Examples` in the project |
| Your finished plugins | `$plugins` (also: right-click the duck > Open plugins folder). Updating or removing the app keeps them | `$plugins`. `update-app.ps1` keeps them |
| Settings | `%LOCALAPPDATA%\StreamyDeckyDuck\deck-settings.json` | `deck-settings.json` in the project |
| Log | `%LOCALAPPDATA%\StreamyDeckyDuck\logs\deck.log` | `logs\deck.log` in the project |

## 2. Your first plugin, from an empty folder

Make a folder anywhere outside the app, for example `C:\MyPlugins\Counter`, and put these three files in it. They are also in the
examples folder, ready to copy.

`Counter.csproj`

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <TargetFramework>net10.0-windows</TargetFramework>
    <UseWindowsForms>true</UseWindowsForms>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <EnableDynamicLoading>true</EnableDynamicLoading>
    <!-- The folder with StreamyDeckyDuck.exe. For a copy built from source: dotnet build -p:DeckFolder=C:\path\to\StreamyDeckyDuck\app -->
    <DeckFolder Condition="'$(DeckFolder)' == ''">$(LocalAppData)\Programs\StreamyDeckyDuck</DeckFolder>
  </PropertyGroup>

  <ItemGroup>
    <!-- Private="false": the app has its own copy, and that is the one that must be used. -->
    <Reference Include="StreamyDeckyDuck.Plugins" HintPath="$(DeckFolder)\StreamyDeckyDuck.Plugins.dll" Private="false" />
    <None Update="plugin.json" CopyToOutputDirectory="PreserveNewest" />
  </ItemGroup>

</Project>
```

`plugin.json`

```json
{
  "contract": 1,
  "id": "counter",
  "name": "Counter",
  "version": "1.0",
  "description": "Counts how often you press its key.",
  "entry": "Counter.dll",
  "keys": [ { "id": "count", "label": "Counter" } ],
  "settings": [
    { "name": "total", "label": "Count", "type": "note" },
    { "name": "reset", "label": "Start again at 0", "type": "action", "confirm": "Set the count back to 0?" }
  ]
}
```

`CounterPlugin.cs`

```csharp
using StreamyDeckyDuck.Plugins;

namespace Counter;

public sealed class CounterPlugin : DeckPlugin
{
    private IPluginHost host = null!;
    private int count;

    public override void Start(IPluginHost pluginHost)
    {
        host = pluginHost;
        count = Load();
        host.SetAction("reset", () => Change(0));
        Show();
    }

    // Saved at every change, because the next object of this class may read it before this one has stopped.
    private void Change(int to)
    {
        count = to;
        File.WriteAllText(SaveFile, $"{count}");
        Show();
    }

    private string SaveFile => Path.Combine(host.DataFolder, "count.txt");

    // A missing or damaged file counts as 0.
    private int Load() => File.Exists(SaveFile) && int.TryParse(File.ReadAllText(SaveFile), out var saved) ? saved : 0;

    private void Show()
    {
        host.SetKey("count", new Tile("Counter", Draw, Press: () => Change(count + 1)));
        host.SetNote("total", $"Pressed {count} times.");
    }

    private void Draw(Graphics g)
    {
        g.DrawText("Counter", new RectangleF(2, 4, 68, 18), 13, FontStyle.Regular, host.Theme.GridText, wrap: false);
        g.DrawText($"{count}", new RectangleF(2, 24, 68, 42), 34, FontStyle.Bold, host.Theme.ClockText, wrap: false);
    }
}
```

Build it. Always give `DeckFolder`: without it, the project looks only for an installed copy.

```powershell
cd C:\MyPlugins\Counter
dotnet build -c Release -p:DeckFolder="$deck"
```

Check it, pressing its key twice (see [Checking](#8-checking-without-a-deck)):

```powershell
& "$deck\StreamyDeckyDuck.exe" --check-plugin bin\Release\net10.0-windows --pictures pictures --press count --press count | Out-Host
$LASTEXITCODE
```

It must end with `OK: no problems found` and `0`. Look at `pictures\key-count.png`: it shows a 2.

Install it and restart the app, which looks for plugins only when it starts:

```powershell
Copy-Item bin\Release\net10.0-windows "$plugins\Counter" -Recurse
Start-Process "$deck\StreamyDeckyDuck.exe" -ArgumentList '--quit' -Wait
Start-Process "$deck\StreamyDeckyDuck.exe"
```

The log now has the line `Plugin found: Counter 1.0`. Click the duck, choose Keys, drag **Counter** from the list on the right onto the
deck, and save.

## 3. The project file

Use the one above and change the names. What matters:

- `net10.0-windows` and `UseWindowsForms`: keys are drawn with `System.Drawing`. `ImplicitUsings` then brings in its names.
- `EnableDynamicLoading`: puts the NuGet packages that you use beside your DLL.
- `Private="false"` on the reference to `StreamyDeckyDuck.Plugins.dll`: the app always uses its own copy, so yours would only be in the way.

You can use NuGet packages. Each plugin gets its own copies, so two plugins can use different versions of a library.

## 4. plugin.json

Comments and trailing commas are allowed. Names in the file are case-sensitive.

| Field | Required | Meaning |
| --- | --- | --- |
| `contract` | yes | The version of the plugin interface: `1` |
| `id` | yes | Letters `a-z`, `A-Z`, digits and `-` only. It names your settings and data folder, so never change it later. Must be unique |
| `name` | yes | For people |
| `version` | yes | Any text, such as `"1.0"` |
| `entry` | yes | The file name of your DLL, without a path |
| `description` | no | One or two sentences, shown in the settings. Say here if the plugin sends anything to the internet |
| `keys` | no, but a plugin needs one, or `apps`, for the user to get to it | A list of `{ "id", "label" }`: keys that the user can place on any page |
| `pages` | no | A list of `{ "id", "label" }`, and optionally `"list"`: whole pages of up to 8 keys at a time |
| `settings` | no | A list, see below |
| `apps` | no | Windows apps that the plugin has tools for, see [Tools for an app](#tools-for-an-app) |
| `appPage` | no | The id of the page with those tools, if it is not the first |

`"list"` on a page names a `folders` or `picks` setting. Use it if the page has one tile for each item of that setting, in the same order,
from the first place. The user can then arrange that page by dragging.

### Settings

Each has `name` (for your code), `label` (for the user) and `type`. The app makes the controls in Settings > Plugins.

| `type` | What the user gets | `default` | Other fields | In your code |
| --- | --- | --- | --- | --- |
| `text` | A text box | a text | | `GetText` |
| `number` | A number box | a number | `min` (0 if left out), `max` (100) | `GetNumber`, always within `min` and `max` |
| `choice` | A list to choose one from | one of the options | `options`: a list of texts. Required | `GetText` |
| `toggle` | A check box | `true` or `false` | | `GetToggle` |
| `folders` | A list of folders to add, remove and order | a list of paths | | `GetList` |
| `pick` | One item from a list that your code supplies, or none | an item's id, or `""` | | `SetChoices`, `GetText` |
| `picks` | Several such items, in the user's order | a list of ids | | `SetChoices`, `GetList` |
| `action` | A button | none | `confirm`: a question to ask first | `SetAction` |
| `note` | A text that your code can change | none | | `SetNote` |

Your code cannot change the user's settings. If a key of yours changes something, keep that in `DataFolder`.

- A number can have decimals: the box shows 2 if `min`, `max` or the value has any, and otherwise none. `GetNumber` returns a `double`.
- A note is empty until you set it, and is not kept when the plugin stops, so set it in every `Start`. An open settings window follows it.
- Pressing an action's button runs your `Action` in the running plugin, like the press of a key. It is not a change of settings, so the plugin
  is not restarted.

Without a `default`, texts are `""`, lists are empty, toggles are off and numbers are their `min`.

The user's choices are in `deck-settings.json`, under `"plugins": { "<id>": { "enabled": true, "settings": { "<name>": <value> } } }`.
A value of the wrong kind is ignored, with a line in the log, and the default is used.

### Tools for an app

A plugin can have a page that goes with an app, such as formatting keys for an editor:

```json
"apps": [ "notepad.exe" ],
"pages": [ { "id": "tools", "label": "Notepad tools" } ]
```

`apps` has program names, without a path, or app IDs or package names from `Get-StartApps`. While one of them is in front, the user gets to the
page in one of two ways. They choose which, for all plugins under Settings > General, or for yours alone:

- **By itself.** The page opens 0.3 seconds after the app comes to the front, and the deck goes back to where it was afterwards. If the user leaves
  the page meanwhile, it stays away until they come back to the app. Nothing moves while a key is held.
- **With the Home key,** which is the default. It shows the app's icon with a small house: one press opens your page.

Your code does nothing for this. In a tile's `Press`, use `SendKeys("Ctrl+B")` to press a shortcut in the app. It is sent only if the app is in
front at that moment. Look at the result, and say on the key what is wrong: `AppNotInFront`, `AppIsAdministrator` (Windows does not let normal
programs type into it), `KeysHeld` (the user holds Ctrl, for example), `Taken` (another program on this PC has the shortcut for itself) or `Refused`.
A shortcut is any of Ctrl, Shift and Alt, and then one of: a letter, a digit, F1 to F24, Enter, Esc, Tab, Space, Backspace, Insert, Delete, Home,
End, PageUp, PageDown, Left, Right, Up, Down, Plus, Minus, Comma, Period. The Windows key cannot be sent.

You are never told a window's title or what is in it. See `NotepadTools` in the examples folder. It also comes
with the app, so give your copy another `id` in `plugin.json`: of two plugins with the same `id`, the app skips the second.

### Using the whole deck: please don't, unless you must

**Replacing the bottom row, Back or Home is discouraged.** People know those keys without looking, and a deck where they move is hard to use. Do it only
if the page is an immersive experience that would not work otherwise, such as one picture over all keys or a game. A lack of space is no reason:
a page with more than 8 tiles gets a "More" key.

If you must, declare it for the page, each with a reason that the user reads:

```json
{
  "id": "sky", "label": "Aurora",
  "takeOver": { "bottomRow": true, "back": true, "reason": "One moving picture covers all the keys." },
  "hideHome": { "reason": "The picture also covers this key." }
}
```

Then give the tiles with `SetBars(page, new Bars(BottomRow, Back, Home))`. All three are optional.

- `BottomRow` has up to 5 tiles. The first is where the clock normally is. The user's keys stay in places without one.
- `Home` is only a picture. **The Home key always works,** and your plugin is never told of it: a press, a double press or a hold goes Home, even if
  your plugin hangs. After that, your `ShowPage` does nothing until the user presses one of your keys or opens your tools.
- While Home is hidden, the app fades its picture in and out for a second, when the page opens and every 20 seconds, so that people know where it is.
- **The user can refuse** both, under Settings > Plugins. `CanTakeOver(page)` is false then. The page must still be usable, so put anything that is
  needed on its own 8 places.
- The user's keys come back when the page is left and when the plugin stops. None are replaced if the user has no Home key.

See `Aurora` in the examples folder. It moves only once a second: every key that changes is sent to the deck over USB.

## 5. Life of a plugin

1. When the app starts, it reads every `plugin.json`. No code of yours runs yet.
2. If the plugin is on, which is how new ones start, the app makes an object of your one public class derived from `DeckPlugin` and
   calls `Start(host)`. Keep `host`, show your first tiles, set up repeated work with `Every`, and return.
3. It then runs until the user turns it off, changes its settings or the colors, or closes the app. `Stop()` is called, and `host.Stopping`
   is cancelled. The app does not wait for `Stop`.
4. **After any change of its settings, a new object is made and `Start` is called again.** So read settings in `Start`; there is no event for
   changes. Fields start afresh. Keep what must survive in files in
   `host.DataFolder`, and **save when something changes, not in `Stop`**: the new object may start before the old one has stopped. Counter shows
   how.

### Threads and time

- All calls into your plugin (`Start`, `Stop`, presses, `Every`, actions) are made on its own thread, one at a time. You need no locks.
  The code after an `await` comes back to that thread too, unless you use `ConfigureAwait(false)`.
- **Each call must return within 5 seconds**, or the plugin is stopped. Time spent in `await` does not count; time spent blocking does. So
  never use `Thread.Sleep`, `.Result` or `.Wait()`, and move slow work that cannot be awaited to `Task.Run`.
- A slow plugin delays only its own keys.
- A press can be asynchronous: `Press: async () => { await Send(); Show(); }`. An exception in it stops the plugin, like any other.
- All members of `host` can be used from any thread. But an exception on a `Thread` that you made yourself closes the whole app, so
  do not make any.

### When something goes wrong

- An exception from any call, or from the task of an `Every`, stops the plugin. So does taking too long. The others carry on.
- Its keys then show "stopped, press to retry", Settings > Plugins shows the reason, and the log has `Plugin <name> stopped: <reason>`.
  Pressing the key starts the plugin again.
- After a stall or a shortage of memory, which may pass, the app starts the plugin again by itself: 5 seconds after the slow call has ended, then after
  30 seconds, then after 2 minutes, and then only by a press. It never does so after another exception.
- **On a busy PC, anything that asks Windows or the disk can take many seconds:** files, icons, `GetRunningApps()`. In `Start` that is fine for a little.
  In repeated work use `host.Every(interval, () => Task.Run(Update))`: members of `host` work from there too. Check `host.Stopping` before you save.
- So catch what you expect, such as `HttpRequestException` while offline, and show it on the key. Do not catch everything: a mistake that stops
  the plugin is easy to find.

## 6. Everything a plugin can use

Namespace `StreamyDeckyDuck.Plugins`.

### Tiles

```csharp
new Tile(string Name, Action<Graphics> Draw, Action? Press = null, Color? Background = null)
```

`Name` is a short text for the log. `Draw` paints the key. It is called once, at once, inside `SetKey` or `SetPage`; do not keep the `Graphics`.
`Press` runs when the key goes down. Without `Background`, the theme's `GridBackground` is used. A tile does not change by itself: call
`SetKey` or `SetPage` again to change it. A picture that is the same as before is not sent to the deck, so doing that every second is fine.
Holding and double-tapping are not reported to plugins.

**Pages.** The deck's left and bottom bars stay in place, so all 8 places are yours: the user goes back with the bar's Back and Home keys. The
settings window offers only your `keys` for the deck, so a page needs a key of yours that calls `ShowPage`, or an app that it goes with.

### `IPluginHost`

```csharp
// Showing things
void SetKey(string key, Tile tile);
void SetPage(string page, IReadOnlyList<Tile> tiles);
Tile CreateShortcut(string target, string label);
void ShowPage(string page);
void ShowHome();
void GoBack();
bool IsKeyDown { get; }
Theme Theme { get; }

// Working
void Every(TimeSpan interval, Func<Task> work, string? whileVisible = null);
void Open(string target, string arguments = "", bool newWindow = false);
Task<WeatherReport> GetWeatherAsync(string location, TemperatureUnit unit);
TimeProvider Time { get; }
CancellationToken Stopping { get; }
string DataFolder { get; }
void Log(string message);

// Settings
string GetText(string setting);
double GetNumber(string setting);
bool GetToggle(string setting);
IReadOnlyList<string> GetList(string setting);
void SetChoices(string setting, IReadOnlyList<Choice> choices);
void SetDefault(string setting, IReadOnlyList<string> items);
void SetAction(string setting, Action action);
void SetNote(string setting, string text);

// Tools for an app
bool IsLinkedAppInFront { get; }
SendKeysResult SendKeys(string shortcut);
void SetBars(string page, Bars bars);
bool CanTakeOver(string page);

// Apps on this PC
AppInfo? GetForegroundApp();
IReadOnlyList<AppInfo> GetRunningApps();
IReadOnlyList<AppInfo> GetPinnedApps();
IReadOnlyList<AppInfo> GetInstalledApps();
Bitmap? ReadIcon(string target, int size);
```

| Member | What it does |
| --- | --- |
| `SetKey(key, tile)` | Shows a tile on one of your `keys` |
| `SetPage(page, tiles)` | Shows all tiles of one of your `pages`. With more than 8, the last place becomes a "More" key |
| `CreateShortcut(target, label)` | A tile with the icon of an app, file or folder that opens it. Targets are as for `Open` |
| `Every(interval, work, whileVisible)` | Runs `work` (a `Func<Task>`) at once and then at every interval. With `whileVisible`, the id of a key or page, only while that is on the deck, and at once when it appears. It never runs twice at the same time. Leave `whileVisible` out for work that must go on when nothing of yours is on the deck, such as the end of a timer; for that, keep the time at which it ends rather than counting |
| `ShowPage(page)`, `ShowHome()`, `GoBack()` | Changes the page on the deck |
| `Open(target, arguments, newWindow)` | Opens a program, file, folder, link or installed app (`shell:AppsFolder\ID`). If it has windows already, brings up the last used one, or the next if that is in front. `newWindow: true` always opens a new one |
| `IsKeyDown` | True while any key is held. Wait with moving tiles around until it is false |
| `GetText`, `GetNumber`, `GetToggle`, `GetList` | Settings, see above |
| `SetChoices(setting, choices)` | What a `pick` or `picks` offers: a list of `Choice(Id, Label)` |
| `SetDefault(setting, items)` | Replaces the default of a `folders` or `picks` setting, if it depends on this PC |
| `SetAction(setting, action)` | What the button of an `action` does |
| `SetNote(setting, text)` | The text of a `note` |
| `Theme` | The user's colors, see below. A change restarts the plugin |
| `Time` | The clock, a `TimeProvider`. `Time.GetUtcNow()` and `Time.GetLocalNow()` give the time. If you write tests with a host of your own, they can set it |
| `Stopping` | A `CancellationToken`, cancelled when the plugin stops. Pass it to every request and delay |
| `Log(message)` | Writes a line to the log, with your plugin's name |
| `DataFolder` | A folder for your own files, made when first used. Kept when the plugin or the app is updated |
| `IsLinkedAppInFront` | True while one of your `apps` is in front |
| `SendKeys(shortcut)` | Presses a shortcut in your app, if that is in front. See [Tools for an app](#tools-for-an-app) |
| `SetBars(page, bars)`, `CanTakeOver(page)` | Replaces the user's bars, if it must be. See [above](#using-the-whole-deck-please-dont-unless-you-must) |
| `GetForegroundApp()` | The app in front, as `AppInfo(Id, Name)`, or null. `Open(app.Id)` activates it |
| `GetRunningApps()` | Apps with a taskbar window, last used first |
| `GetPinnedApps()`, `GetInstalledApps()` | Apps on the taskbar and in the Start menu. All four are empty in the first seconds |
| `ReadIcon(target, size)` | A `Bitmap` that you must dispose, or null |
| `GetWeatherAsync(location, unit)` | A `WeatherReport` for a ZIP code or city. Kept for 15 minutes. Throws `WeatherException`, whose message fits on a key |

Using a key, page or setting that `plugin.json` does not declare throws an `ArgumentException`.

### Drawing

Every key is a square of **72 x 72**. Draw as if it had exactly that size.

```csharp
g.DrawText("61°", new RectangleF(2, 20, 68, 40), 30, FontStyle.Bold, host.Theme.ClockText, wrap: false);
g.DrawIconAndLabel("Lights", host.Theme.GridText, area => { using var b = new SolidBrush(host.Theme.BarIcon); g.FillEllipse(b, area); });
WeatherArt.Draw(g, report.Current.Code, report.Current.IsDay, new RectangleF(4, 4, 32, 32), host.Theme, host.Theme.GridBackground);
```

- `DrawText` centers the text in its area. The number is the largest font size in pixels: it shrinks the text until it fits, down to 9.
- `DrawIconAndLabel` gives you a square area for the icon, 44 wide, or 36 if the label needs two lines, and puts the label below it.
- `WeatherArt` also has `Describe(code)` and `SkyFor(code)`.
- Everything else of `System.Drawing.Graphics` works. Dispose the pens, brushes, fonts and bitmaps that you make.

| Theme color | Meant for |
| --- | --- |
| `GridBackground` | The background of your keys |
| `GridText` | Labels |
| `ClockText` | Values and other bright text |
| `BarIcon` | The accent: icons and bars |
| `BarBackground`, `BarIconInactive` | Dim surfaces, and what is off |
| `WeatherIcon` | Weather pictures |
| `MutedBackground`, `MutedIcon` | Something that needs attention |

**Make it readable.** A key is about as big as a fingertip and is seen from arm's length:

- One value per key, 24 pixels or larger and bold. Labels 12 to 14. Nothing under 11.
- At most 3 lines, and about 9 letters in a line. Shorten: "CPU temp", not "Processor temperature".
- Use the theme's colors, not your own, so that it fits when the user changes them.
- Keep 2 pixels free at the edges. Look at the pictures from the checker at their real size.

## 7. A complete example: page, settings and refresh

World clock shows one time zone on a key. Pressing it opens a page with all of the chosen ones, which the user can pick, order and
drag. Its project file is that of Counter with the names changed.

`plugin.json`

```json
{
  "contract": 1,
  "id": "world-clock",
  "name": "World clock",
  "version": "1.0",
  "description": "The time in other places, on a key and a page.",
  "entry": "WorldClock.dll",
  "keys": [ { "id": "open", "label": "World clock" } ],
  "pages": [ { "id": "clocks", "label": "World clock", "list": "zones" } ],
  "settings": [
    { "name": "zones", "label": "Places", "type": "picks", "default": [ "UTC", "Eastern Standard Time", "Tokyo Standard Time" ] },
    { "name": "hours24", "label": "24-hour clock", "type": "toggle", "default": false }
  ]
}
```

`WorldClockPlugin.cs`

```csharp
using System.Globalization;
using StreamyDeckyDuck.Plugins;

namespace WorldClock;

public sealed class WorldClockPlugin : DeckPlugin
{
    private IPluginHost host = null!;
    private IReadOnlyList<TimeZoneInfo> zones = [];
    private string format = "";

    public override void Start(IPluginHost pluginHost)
    {
        host = pluginHost;
        format = host.GetToggle("hours24") ? "HH:mm" : "h:mm";
        host.SetChoices("zones", [.. TimeZoneInfo.GetSystemTimeZones().Select(zone => new Choice(zone.Id, zone.DisplayName))]);
        zones = [.. host.GetList("zones").Select(Find).OfType<TimeZoneInfo>()];

        // Show something at once, then keep it up to date while it is on the deck.
        ShowKey();
        ShowPage();
        host.Every(TimeSpan.FromSeconds(1), () => { ShowKey(); return Task.CompletedTask; }, whileVisible: "open");
        host.Every(TimeSpan.FromSeconds(1), () => { ShowPage(); return Task.CompletedTask; }, whileVisible: "clocks");
    }

    private TimeZoneInfo? Find(string id)
    {
        if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone))
        {
            return zone;
        }

        host.Log($"there is no time zone \"{id}\"");
        return null;
    }

    private void ShowKey() => host.SetKey("open", zones.Count > 0
        ? Clock(zones[0], () => host.ShowPage("clocks"))
        : new Tile("World clock", g => g.DrawText("Pick places in Settings", new RectangleF(3, 3, 66, 66), 15, FontStyle.Regular, host.Theme.GridText, wrap: true)));

    private void ShowPage() => host.SetPage("clocks", [.. zones.Select(zone => Clock(zone, null))]);

    private Tile Clock(TimeZoneInfo zone, Action? press)
    {
        var name = zone.Id.Replace(" Standard Time", "");
        var now = TimeZoneInfo.ConvertTime(host.Time.GetUtcNow(), zone);
        return new Tile(name, g =>
        {
            g.DrawText(name, new RectangleF(2, 3, 68, 18), 13, FontStyle.Regular, host.Theme.GridText, wrap: false);
            g.DrawText(now.ToString(format, CultureInfo.CurrentCulture), new RectangleF(1, 21, 70, 30), 26, FontStyle.Bold, host.Theme.ClockText, wrap: false);
            g.DrawText(now.ToString("ddd", CultureInfo.CurrentCulture), new RectangleF(2, 51, 68, 18), 13, FontStyle.Regular, host.Theme.BarIcon, wrap: false);
        }, press);
    }
}
```

### Reading something from the internet

Inside your plugin class, with `private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };`:

```csharp
host.Every(TimeSpan.FromMinutes(5), async () =>
{
    try
    {
        var text = await Http.GetStringAsync("https://example.com/value", host.Stopping);
        ShowValue(text);
    }
    catch (HttpRequestException)
    {
        ShowValue("offline");
    }
    catch (TaskCanceledException) when (!host.Stopping.IsCancellationRequested)
    {
        ShowValue("slow");
    }
}, whileVisible: "open");
```

## 8. Checking without a deck

```powershell
& "$deck\StreamyDeckyDuck.exe" --check-plugin <folder> [--pictures <folder>] [--press <key>] [--press <page>/<number>] [--action <setting>] [--set <name>=<value>] [--data <folder>] [--seconds <1 to 600>] [--refuse] | Out-Host
$LASTEXITCODE
```

- `<folder>` is the build output, with `plugin.json` and the DLL.
- `--pictures` saves `key-<id>.png` and `page-<id>.png`, at twice the real size.
- `--press` presses a key of yours, or a tile of a page counted from 1. Repeat it for more.
- `--action` does what the button of an `action` setting does, without its question. It and `--press` run in the order given.
- `--set` tries a value for a setting, as JSON or plain text: `--set hours24=true`, `--set location=Paris`, or for lists in PowerShell 7
  `--set 'zones=["UTC"]'`. In Windows PowerShell 5.1, write `\"` for each `"`.
  Numbers outside `min` and `max` are limited, as in the app.
- `--data` keeps the plugin's files in a folder of your choice. Run it twice with the same one to see that your plugin remembers things.
- `--seconds` watches longer than the usual 3 seconds, for something that takes time.
- `--refuse` runs it as if the user refused the bars and hiding Home. Try this too if your page uses them.
- A page that uses the bars also gets a picture of the whole deck, `deck-<id>.png`. Press its keys with `<page>/bottom1` to `bottom5` and `<page>/back`.
- If the plugin has `apps`, the first of them counts as being in front. `SendKeys` is only reported.
- `| Out-Host` makes PowerShell wait for the result. Without it you see nothing.

It runs your plugin for real for about 3 seconds, with everything counting as visible. It then lists the names of all tiles and the text of each note, and ends with
`OK: no problems found`, or with a line starting with `PROBLEM:` for each mistake. The exit code is 0 for no problems, 1 for problems and 2
for a wrong command.

It does not touch a running copy, the deck or any settings. The data folder is a temporary one unless you give one, and `Open` is only reported. The weather is made
up. Anything else your plugin does by itself, such as a web request or writing a file, really happens.

## 9. Installing, updating and debugging

- **Install:** copy the whole output folder to `$plugins\<YourPlugin>`, so that `plugin.json` is directly in that folder. Restart the app.
- **Update:** the app keeps the DLL in use while it runs, so quit it first (`--quit`, or right-click the duck > Quit), copy the files, and start it.
  "Reload settings and plugins" in the duck's menu restarts plugins with new settings, but does not load a new DLL.
- **Turn off or remove:** Settings > Plugins, or quit the app and delete the folder.
- **Log:** right-click the duck > Open log. `Plugin found: ...` says that it was found, and `Plugin in <folder> skipped: ...` why it was not used.
- **Without a deck:** start the app with `--no-deck` to work with its settings window only.
- **Debugger:** put `System.Diagnostics.Debugger.Launch();` at the start of `Start` while you develop, or attach to `StreamyDeckyDuck.exe`. The 5
  seconds pass while you are stopped at a breakpoint, so the plugin is stopped when you continue late. Press its key to start it again.

## 10. Common mistakes

| Message | What to do |
| --- | --- |
| `there is no plugin.json in <folder>` | Give the build output folder. Is `CopyToOutputDirectory` in the project file? |
| `it is made for contract 2, but this app has 1` | Use `"contract": 1`, or a version of the app that has yours |
| `"entry" is missing` | Add the field. The same message comes for `id`, `name`, `version`, `label` and `type` |
| `"id" may only have letters, digits and -` | No spaces, dots or underscores |
| `the "entry" Other.dll is not in <folder>` | The DLL has the name of the project file. Build again |
| `the DLL must have one public DeckPlugin class, but it has 0` | Make the class `public`, and derive it from `DeckPlugin`. |
| `there is already a plugin with the id "counter"` | Another folder has the same `id`, perhaps an old copy |
| `plugin.json does not declare a key "count"` | The id in the code and in `plugin.json` differ. The same for pages, and for settings, where the type must also fit the method |
| `nothing was shown for the key "b". Call SetKey("b", ...) in Start` | Show something at once, even if it is only "..." |
| `"colour" is not a type of setting. Use text, number, choice, toggle, folders, pick, picks, action or note` | Use one of those |
| `the "default" of the setting "a" must be a number` | Match the type: `5`, not `"5"` |
| `the "list" of page "p" must be a folders or picks setting` | Name a setting of that type, or remove `"list"` |
| `"apps" has "editor". Use a program name such as "notepad.exe", without a path, or an app ID from Get-StartApps` | Task Manager > Details has program names |
| `"apps" needs a page to open` | Add one to `"pages"`, and check `"appPage"` |
| `"takeOver" of page "p" needs a "reason", which the user sees` | Say why the page cannot do without. The same for `"hideHome"` |
| `the page "p" declares "takeOver" but never calls SetBars("p", ...)` | Remove `"takeOver"`, or call it in `Start` |
| `it did not respond for 5 seconds while ...` | Something in that call blocks. Use `await`, or `Task.Run` |

Other things that go wrong:

- **It works once and then forgets:** a change of settings made a new object. Save to `DataFolder`, as Counter does.
- **The key never changes:** a tile is drawn once. Call `SetKey` again.
- **`Every` never runs:** `whileVisible` must be the id of a key or page that is on the deck.

## 11. Safety, privacy and license

- **A plugin has all the rights of the user, and there is no sandbox.** Only install plugins that you trust, and read the code of what an AI wrote for
  you. The app never downloads plugins.
- Do not ask for administrator rights. The app does not have them, and a plugin must not either.
- Say in `description` what you send where. Do not send anything that the user would not expect, and collect nothing.
- Never write passwords or keys into the code, `plugin.json` or the log. Values of `text` settings are stored unencrypted.
- StreamyDeckyDuck is under GPL-3.0 only, and a plugin runs inside it. The Free Software Foundation
  [regards such plugins as part of one combined program](https://www.gnu.org/licenses/gpl-faq.html#GPLPlugins). So if you share yours, plan to do
  so under GPL-3.0 or a compatible license, with its source. What you only use yourself you do not have to share. This is a summary, not legal advice.

## 12. Done means

- [ ] `dotnet build` gives no warnings.
- [ ] `--check-plugin` ends with `OK: no problems found` and exit code 0, with each kind of tile pressed and each action run.
- [ ] You looked at the pictures, and every text can be read.
- [ ] What it must remember is still there in a second run with the same `--data`.
- [ ] It shows something useful when offline, when a setting is empty and when nothing was found.
- [ ] It leaves the bottom row, Back and Home alone, or cannot do without them and also works with `--refuse`.
- [ ] No blocking calls, no administrator rights, no personal data in the files.
