using Microsoft.Win32;
using StreamyDeckyDuck.PluginHosting;
using StreamyDeckyDuck.Tray;
using StreamyDeckyDuck.Devices;
using StreamyDeckyDuck.Weather;
using StreamyDeckyDuck.Windows;

namespace StreamyDeckyDuck;

internal static class Program
{
    private const string Title = "StreamyDeckyDuck";

    /// <summary>
    /// Runs the deck with an icon near the clock. If this copy already runs, opens its settings instead.
    /// "--settings file" uses another settings file and "--no-deck" leaves the deck alone. "--quit" closes the running copy,
    /// and "--quit-this" only does if that is this one. "--check-plugin folder" tries out a plugin, see <see cref="PluginCheck"/>.
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--check-plugin", ..])
        {
            using var output = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
            return PluginCheck.Run(args[1..], output);
        }

        // Two copies would both act on every key press.
        var copy = Installation.Of(AppContext.BaseDirectory);
        using var onlyCopy = new Mutex(false, $@"Local\{copy.Name}");
        using var showSettings = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\{copy.Name}.Settings");
        using var quit = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\{copy.Name}.Quit");
        var isOnlyCopy = TryTake(onlyCopy, TimeSpan.Zero);
        var running = isOnlyCopy ? null : copy.FindRunning();
        var isOther = running is not null && !running.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);
        if (args is ["--quit"] or ["--quit-this"])
        {
            return isOnlyCopy || (isOther && args[0] == "--quit-this") || Quit() ? 0 : 1;
        }

        ApplicationConfiguration.Initialize();
        Application.SetColorMode(SystemColorMode.Dark);
        if (!isOnlyCopy)
        {
            if (!isOther)
            {
                showSettings.Set();
                return 0;
            }

            if (!Ask($"Another copy is already running:\n{running}\n\nOnly one can use the deck. Close that one and start this one instead?"))
            {
                return 0;
            }

            if (!Quit())
            {
                MessageBox.Show("The other copy did not close. Quit it from its icon near the clock, then try again.", Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 1;
            }
        }

        var autostart = new Autostart(Registry.CurrentUser, Environment.ProcessPath!, copy.Name);
        var isFirstStart = false;
        string settingsPath;
        if (args is ["--settings", var path, ..])
        {
            settingsPath = Path.GetFullPath(path);
        }
        else if (copy.FindSettings() is { } existing)
        {
            settingsPath = existing;
        }
        else
        {
            isFirstStart = copy.UserFolder is not null;
            settingsPath = copy.CreateSettings(isFirstStart ? AskForSettings(running, autostart.Entry) : null);
        }

        var log = new FileLog(Path.Combine(Path.GetDirectoryName(settingsPath)!, "logs", "deck.log"), TimeProvider.System);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => log.Write($"The app stopped: {e.ExceptionObject}");
        Application.ThreadException += (_, e) => log.Write($"Something went wrong in a window: {e.Exception}");
        log.Write($"Started {Application.ProductVersion} from {AppContext.BaseDirectory}");

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        var controller = new DeckController(
            settingsPath, new WindowsActions(log.Write), new WeatherSource(http.GetStringAsync, TimeProvider.System, log.Write), TimeProvider.System, log.Write);
        controller.Plugins.Discover(Path.Combine(AppContext.BaseDirectory, "plugins"), controller.PluginServices);
        if (copy.PluginFolder is { } added)
        {
            controller.Plugins.Discover(added, controller.PluginServices);
        }

        Func<IDeck?> openDeck = args.Contains("--no-deck") ? () => null : ElgatoDeck.OpenFirst;
        var runner = new DeckRunner(controller, openDeck, ElgatoDeck.IsElgatoAppRunning, TimeProvider.System, log.Write);

        using var windows = new WindowsFormsSynchronizationContext();
        using var app = new TrayApp(controller, runner, settingsPath, copy, autostart, log);
        var onSettings = ThreadPool.RegisterWaitForSingleObject(showSettings, (_, _) => windows.Post(_ => app.ShowSettings(), null), null, Timeout.Infinite, executeOnlyOnce: false);
        var onQuit = ThreadPool.RegisterWaitForSingleObject(quit, (_, _) => windows.Post(_ => app.ExitThread(), null), null, Timeout.Infinite, executeOnlyOnce: false);
        if (isFirstStart)
        {
            windows.Post(_ => app.ShowSettings(), null); // Windows may hide the new icon, so show that something happened
        }

        Application.Run(app);
        onSettings.Unregister(null);
        onQuit.Unregister(null);
        log.Write("Stopped");
        return 0;

        bool Quit()
        {
            quit.Set();
            return TryTake(onlyCopy, TimeSpan.FromSeconds(10));
        }
    }

    /// <summary>Offers the settings of another copy on this PC. Null for a fresh start.</summary>
    private static string? AskForSettings(params string?[] otherPrograms)
    {
        foreach (var program in otherPrograms)
        {
            if (program is not null && File.Exists(program) && Installation.Of(Path.GetDirectoryName(program)!).FindSettings() is { } settings)
            {
                return Ask($"Another copy has settings here:\n{settings}\n\nStart with a copy of them? The other copy keeps its own. Choose No for a fresh start.")
                    ? settings : null;
            }
        }

        return null;
    }

    private static bool Ask(string question) =>
        MessageBox.Show(question, Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    private static bool TryTake(Mutex mutex, TimeSpan wait)
    {
        try
        {
            return mutex.WaitOne(wait);
        }
        catch (AbandonedMutexException)
        {
            return true; // the previous copy ended without closing properly
        }
    }
}
