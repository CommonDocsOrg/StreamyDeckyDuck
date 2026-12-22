using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using StreamyDeckyDuck.Keys;

namespace StreamyDeckyDuck.Tray;

/// <summary>The icon near the clock and its menu. The deck runs on a thread of its own, so a slow window cannot delay keys.</summary>
internal sealed class TrayApp : ApplicationContext
{
    private readonly DeckController controller;
    private readonly DeckRunner runner;
    private readonly string settingsPath;
    private readonly Installation copy;
    private readonly Autostart autostart;
    private readonly FileLog log;
    private readonly Icon duck = CreateIcon();
    private readonly NotifyIcon tray;
    private readonly ToolStripMenuItem status = new() { Enabled = false };
    private readonly System.Windows.Forms.Timer refresh = new() { Interval = 500 };
    private readonly ManualResetEventSlim stop = new();
    private readonly Thread deckThread;
    private SettingsWindow? window;

    public TrayApp(DeckController controller, DeckRunner runner, string settingsPath, Installation copy, Autostart autostart, FileLog log)
    {
        this.controller = controller;
        this.runner = runner;
        this.settingsPath = settingsPath;
        this.copy = copy;
        this.autostart = autostart;
        this.log = log;

        var menu = new ContextMenuStrip();
        menu.Items.AddRange(
        [
            status,
            new ToolStripSeparator(),
            new ToolStripMenuItem("Settings...", null, (_, _) => ShowSettings()),
            new ToolStripMenuItem("Reload settings and plugins", null, (_, _) => controller.Reload()),
            .. copy.PluginFolder is null ? Array.Empty<ToolStripItem>() : [new ToolStripMenuItem("Open plugins folder", null, (_, _) => OpenPlugins())],
            new ToolStripMenuItem("Open log", null, (_, _) => OpenLog()),
            new ToolStripSeparator(),
            new ToolStripMenuItem("Quit", null, (_, _) => ExitThread()),
        ]);
        tray = new NotifyIcon { Icon = duck, ContextMenuStrip = menu, Visible = true };
        tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                ShowSettings();
            }
        };
        refresh.Tick += (_, _) => ShowStatus();
        refresh.Start();
        ShowStatus();
        SystemEvents.SessionEnding += OnSessionEnding;
        deckThread = new Thread(RunDeck) { IsBackground = true, Name = "Deck" };
        deckThread.Start();
    }

    public void ShowSettings()
    {
        if (window is null)
        {
            try
            {
                window = new SettingsWindow(controller, new SettingsEditor(settingsPath), autostart, duck);
            }
            catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(ex.Message, "StreamyDeckyDuck", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            window.FormClosed += (_, _) => window = null;
            window.Show();
        }

        window.WindowState = window.WindowState == FormWindowState.Minimized ? FormWindowState.Normal : window.WindowState;
        window.Activate();
    }

    protected override void ExitThreadCore()
    {
        SystemEvents.SessionEnding -= OnSessionEnding;
        refresh.Stop();
        tray.Visible = false; // or it stays until the mouse passes over it
        stop.Set();
        deckThread.Join(TimeSpan.FromSeconds(5));
        tray.Dispose();
        base.ExitThreadCore();
    }

    private void OnSessionEnding(object sender, SessionEndingEventArgs e) => ExitThread();

    private void ShowStatus()
    {
        var text = runner.Status;
        status.Text = text.Replace("&", "&&");
        const int longest = 127;
        var tip = $"StreamyDeckyDuck: {text}";
        tray.Text = tip.Length > longest ? tip[..longest] : tip;
    }

    private void OpenPlugins()
    {
        var folder = Directory.CreateDirectory(copy.PluginFolder!).FullName;
        Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true })?.Dispose();
    }

    private void OpenLog()
    {
        if (File.Exists(log.Path))
        {
            Process.Start(new ProcessStartInfo(log.Path) { UseShellExecute = true })?.Dispose();
        }
    }

    private void RunDeck()
    {
        var wait = TimeSpan.Zero;
        while (!stop.Wait(wait))
        {
            try
            {
                wait = runner.Step();
            }
            catch (Exception ex)
            {
                log.Write($"Something went wrong, trying again: {ex}");
                wait = TimeSpan.FromSeconds(1);
            }
        }

        controller.Plugins.End();
        runner.Close();
    }

    private static Icon CreateIcon()
    {
        using var bitmap = Ui.ToBitmap(DuckImage.Create(32));
        var handle = bitmap.GetHicon();
        using var borrowed = Icon.FromHandle(handle);
        var icon = (Icon)borrowed.Clone();
        DestroyIcon(handle);
        return icon;
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);
}
