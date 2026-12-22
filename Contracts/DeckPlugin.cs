namespace StreamyDeckyDuck.Plugins;

/// <summary>
/// Base class of a plugin. The plugin's DLL must contain exactly one public class derived from it,
/// with a constructor without parameters.
/// </summary>
/// <remarks>
/// Every call into the plugin is made on the plugin's own thread, one at a time. A call that throws, or does
/// not return within a few seconds, stops the plugin: its keys show an error, and pressing one starts it again.
/// A new object is made each time the plugin starts, including after its settings change.
/// </remarks>
public abstract class DeckPlugin
{
    /// <summary>The version of this library's contract. A plugin's manifest must name the same one.</summary>
    public const int ContractVersion = 1;

    /// <summary>Show the first tiles and set up any refreshing here, then return.</summary>
    public abstract void Start(IPluginHost host);

    /// <summary>Called when the plugin is turned off, restarted, or the app closes.</summary>
    public virtual void Stop()
    {
    }
}

/// <summary>What a key shows and does.</summary>
/// <param name="Name">Short name for the log.</param>
/// <param name="Draw">Draws on a 72x72 grid. Called once, before the call that was given the tile returns.</param>
/// <param name="Press">Called on the plugin's thread when the key is pressed.</param>
/// <param name="Background">The grid background if null.</param>
public sealed record Tile(string Name, Action<Graphics> Draw, Action? Press = null, Color? Background = null);

/// <summary>One thing the user can pick in a "picks" setting.</summary>
public sealed record Choice(string Id, string Label);

/// <summary>An app with a taskbar button, or one that can have one.</summary>
/// <param name="Id">What <see cref="IPluginHost.Open"/> takes. It stays the same between runs.</param>
public sealed record AppInfo(string Id, string Name);

/// <summary>What the app does for a plugin. All members can be used from any thread.</summary>
public interface IPluginHost
{
    Theme Theme { get; }

    /// <summary>Cancelled when the plugin stops. Pass it to anything that takes long.</summary>
    CancellationToken Stopping { get; }

    /// <summary>The time. Tests can replace it.</summary>
    TimeProvider Time { get; }

    void Log(string message);

    // ---- Settings, as declared in the manifest. Each returns the declared default if the user has not set it.

    string GetText(string setting);
    double GetNumber(string setting);
    bool GetToggle(string setting);

    /// <summary>For "folders" and "picks" settings, in the user's order.</summary>
    IReadOnlyList<string> GetList(string setting);

    /// <summary>Supplies what a "pick" or "picks" setting offers, for example the sensors found on this PC.</summary>
    void SetChoices(string setting, IReadOnlyList<Choice> choices);

    /// <summary>What to do when the button of an "action" setting is pressed.</summary>
    void SetAction(string setting, Action action);

    /// <summary>Changes the text of a "note" setting, for example to say how something is going.</summary>
    void SetNote(string setting, string text);

    /// <summary>
    /// Replaces the default of a "folders" or "picks" setting, for when it depends on this PC. What the user has set stays.
    /// </summary>
    void SetDefault(string setting, IReadOnlyList<string> items);

    /// <summary>A folder for the plugin's own files. It is kept when the plugin is updated.</summary>
    string DataFolder { get; }

    // ---- Showing things. Keys whose picture did not change are not sent to the deck again.

    /// <summary>
    /// Sets one of the plugin's keys, which the user can place anywhere on the Home page or another page.
    /// It stays live: call this again to change it.
    /// </summary>
    void SetKey(string key, Tile tile);

    /// <summary>Sets everything on one of the plugin's pages. More than 8 tiles are split, with a key to see the rest.</summary>
    void SetPage(string page, IReadOnlyList<Tile> tiles);

    /// <summary>A tile that looks and works like the app's own shortcut keys. See <see cref="Open"/> for the target.</summary>
    Tile CreateShortcut(string target, string label);

    // ---- Doing things

    /// <summary>
    /// Runs the work now and then at every interval, on the plugin's thread. Work that is still running is not started again.
    /// </summary>
    /// <param name="whileVisible">
    /// A page or key name: the work then only runs while that is on the deck, and at once when it appears.
    /// </param>
    void Every(TimeSpan interval, Func<Task> work, string? whileVisible = null);

    /// <summary>Shows one of the plugin's pages.</summary>
    void ShowPage(string page);

    void ShowHome();
    void GoBack();

    /// <summary>
    /// Opens a program, file, folder, link or installed app ("shell:AppsFolder\ID"). If it already has windows, brings
    /// up the most recent one, or the next one if it is in front.
    /// </summary>
    void Open(string target, string arguments = "", bool newWindow = false);

    /// <summary>True while any key of the deck is held down.</summary>
    bool IsKeyDown { get; }

    // ---- Tools for an app, for plugins with "apps" in plugin.json

    /// <summary>True while one of the plugin's apps is in front.</summary>
    bool IsLinkedAppInFront { get; }

    /// <summary>
    /// Presses a keyboard shortcut such as "Ctrl+Shift+X" in the plugin's app, only if that is in front. Use it for a press of a key.
    /// </summary>
    SendKeysResult SendKeys(string shortcut);

    /// <summary>
    /// Replaces the user's own keys at the left and the bottom while the page shows. plugin.json must declare it, and the user can
    /// refuse, so the page must work without it. Discouraged, unless the page is an experience that needs the whole deck.
    /// </summary>
    void SetBars(string page, Bars bars);

    /// <summary>False if the user does not allow the page to use the bottom row and Back. Put what matters on the page then.</summary>
    bool CanTakeOver(string page);

    // ---- Apps. In the first seconds, while the app is still reading the Start menu, these are null or empty.

    /// <summary>The app whose window is in front. Null for the desktop, the Start menu and this app itself.</summary>
    AppInfo? GetForegroundApp();

    /// <summary>Apps with a taskbar window, most recently used first.</summary>
    IReadOnlyList<AppInfo> GetRunningApps();

    /// <summary>Apps pinned to the taskbar, in no particular order. Windows does not list all of them.</summary>
    IReadOnlyList<AppInfo> GetPinnedApps();

    /// <summary>The apps in the Start menu, by name.</summary>
    IReadOnlyList<AppInfo> GetInstalledApps();

    /// <summary>The icon Windows shows for a target, or null. The caller disposes it.</summary>
    Bitmap? ReadIcon(string target, int size);

    /// <summary>
    /// The weather for a ZIP code or city. Kept for 15 minutes and shared with the clock, so it can be called often.
    /// </summary>
    /// <exception cref="WeatherException">There is no reading at all, for example because the PC is offline.</exception>
    Task<WeatherReport> GetWeatherAsync(string location, TemperatureUnit unit);
}
