using StreamyDeckyDuck.Tray;
using StreamyDeckyDuck.Devices;
using StreamyDeckyDuck.Weather;
using StreamyDeckyDuck.Windows;

namespace StreamyDeckyDuck;

internal static class Program
{
    /// <summary>
    /// Runs the deck with an icon near the clock. If it already runs, opens its settings instead.
    /// "--settings file" uses another settings file, and "--quit" closes the running copy.
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        // Two copies would both act on every key press.
        using var onlyCopy = new Mutex(false, @"Local\StreamyDeckyDuck");
        using var showSettings = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\StreamyDeckyDuck.Settings");
        using var quit = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\StreamyDeckyDuck.Quit");
        var isOnlyCopy = TryTake(onlyCopy, TimeSpan.Zero);
        if (args is ["--quit"])
        {
            if (!isOnlyCopy)
            {
                quit.Set();
            }

            return isOnlyCopy || TryTake(onlyCopy, TimeSpan.FromSeconds(10)) ? 0 : 1;
        }

        if (!isOnlyCopy)
        {
            showSettings.Set();
            return 0;
        }

        var settingsPath = args is ["--settings", var path] ? Path.GetFullPath(path) : SettingsFile.FindOrCreate(AppContext.BaseDirectory);
        var log = new FileLog(Path.Combine(Path.GetDirectoryName(settingsPath)!, "logs", "deck.log"), TimeProvider.System);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => log.Write($"The app stopped: {e.ExceptionObject}");
        Application.ThreadException += (_, e) => log.Write($"Something went wrong in a window: {e.Exception}");
        ApplicationConfiguration.Initialize();
        Application.SetColorMode(SystemColorMode.Dark);
        log.Write($"Started from {AppContext.BaseDirectory}");

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        var controller = new DeckController(
            settingsPath, new WindowsActions(log.Write), new WeatherSource(http.GetStringAsync, TimeProvider.System, log.Write), TimeProvider.System, log.Write);
        controller.Plugins.Discover(Path.Combine(AppContext.BaseDirectory, "plugins"), controller.PluginServices);
        var runner = new DeckRunner(controller, ElgatoDeck.OpenFirst, ElgatoDeck.IsElgatoAppRunning, TimeProvider.System, log.Write);

        using var windows = new WindowsFormsSynchronizationContext();
        using var app = new TrayApp(controller, runner, settingsPath, log);
        var onSettings = ThreadPool.RegisterWaitForSingleObject(showSettings, (_, _) => windows.Post(_ => app.ShowSettings(), null), null, Timeout.Infinite, executeOnlyOnce: false);
        var onQuit = ThreadPool.RegisterWaitForSingleObject(quit, (_, _) => windows.Post(_ => app.ExitThread(), null), null, Timeout.Infinite, executeOnlyOnce: false);
        Application.Run(app);
        onSettings.Unregister(null);
        onQuit.Unregister(null);
        log.Write("Stopped");
        return 0;
    }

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
