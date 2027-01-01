// Starts the app, switches between the full window and the strip, keeps the tray icon next to the clock, and passes
// news from Chrome to all three. Nothing is checked regularly: the extension reports every change by itself.
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Cr24Media.Core;
using Microsoft.Win32;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

// Load the Windows libraries that this app calls only from Windows' own folder. Otherwise Windows would look in the app's
// folder first, where a harmful file with the same name could be waiting, for example among downloads.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace Cr24Media;

public partial class App : Application
{
    // The signal by which a second start asks the running copy to show its window.
    private static readonly string InstanceName = @"Local\Cr24Media.Show" + Names.Test;
    // The number by which Windows reports that the shortcut was pressed.
    private const int ToggleKey = 1;
    private readonly Bridge _bridge = new();
    private EventWaitHandle? _showSignal;
    private Forms.NotifyIcon? _tray;
    private MainWindow? _window;
    private StripWindow? _strip;
    private StripBand? _band;
    // Four timers, each running only while there is something to wait for: saving changed settings, removing a message,
    // removing a quiet tab, and noticing that Chrome was opened or closed while it isn't connected.
    private readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromSeconds(0.7) };
    private readonly DispatcherTimer _messageOver = new() { Interval = TimeSpan.FromSeconds(8) };
    private readonly DispatcherTimer _quietOver = new();
    private readonly DispatcherTimer _lookForChrome = new() { Interval = TimeSpan.FromSeconds(3) };
    private int _updateWaiting;
    private Snapshot _snapshot = Snapshot.Empty;
    // The tabs muted by the "mute all" button, so that a second click unmutes only those.
    private readonly HashSet<string> _mutedByButton = [];
    // The same for the videos paused by the "pause all" button.
    private readonly HashSet<string> _pausedByButton = [];
    private bool _chromeIsRunning;
    // When the connection was lost or the app started. An installed extension usually connects within two seconds.
    private long _unconnectedSince = Environment.TickCount64;
    // The volume last chosen for a tab and not sent yet. While a tab is in here, a round of SetVolume is busy with it.
    private readonly Dictionary<string, int?> _volumes = [];
    // The colour and number in the tray icon now. It is only drawn again when they change.
    private (Drawing.Color, int)? _iconShown;

    // Both come from the project file (.csproj), so they are never written down twice.
    public static string VersionLabel => $"Version {typeof(App).Assembly.GetName().Version?.ToString(3)}";
    private static string? ProjectPage => typeof(App).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "RepositoryUrl")?.Value;

    // A message for the user, shown for a few seconds in whichever view is open.
    public string? Message { get; private set; }

    // Chrome is open but no extension has connected.
    public bool ExtensionIsMissing => _chromeIsRunning && _bridge.Profiles.Count == 0 && !StillConnecting;
    private bool StillConnecting => Environment.TickCount64 - _unconnectedSince < 5000;

    // What the full window says while the list is empty.
    public string EmptyText => _bridge.Profiles.Count > 0 ? "No Chrome tab is playing sound."
        : !_chromeIsRunning ? "Chrome is closed. Tabs that play sound appear here once it is open."
        : StillConnecting ? "Connecting to Chrome…"
        : "Chrome is open, but the Cr24 Media extension isn't connected.\n\n" +
          "To install it, open chrome://extensions in Chrome, switch on Developer mode (top right), click \"Load unpacked\" and choose the extension folder. " +
          "Each Chrome profile needs it once.\n\nIf it is already installed, switch to another tab in Chrome to make it connect.";

    // Prepares everything when the app starts: settings, both views, the shortcut, the tray icon and the connection.
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Only one copy runs at a time. A second start just asks the first one to show its window.
        bool first;
        try { _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceName, out first); }
        // Windows doesn't let a normal program signal one that runs as administrator.
        catch (UnauthorizedAccessException)
        {
            MessageBox.Show("Cr24 Media is already running as administrator. Exit it with its triangle icon next to the clock and start it again normally.", "Cr24 Media");
            Shutdown();
            return;
        }
        if (!first)
        {
            // Windows only lets the program the user just started come to the front; pass that right on.
            AllowSetForegroundWindow(-1 /* any program */);
            _showSignal.Set();
            Shutdown();
            return;
        }
        // A mistake in one click or key press must not end the app. Explain it and carry on.
        DispatcherUnhandledException += (_, problem) =>
        {
            problem.Handled = true;
            Say($"Something went wrong, but the app keeps running. If it happens again, exit and restart it. (Details: {problem.Exception.Message})");
        };
        // Show the window whenever a second start gives the signal (see above). -1 means: wait without a time limit.
        ThreadPool.RegisterWaitForSingleObject(_showSignal, (_, _) => Dispatcher.BeginInvoke(ShowWindow), null, -1, false);

        Settings.Load();
        Theme.Apply();
        _window = new MainWindow { Topmost = Settings.Current.AlwaysOnTop };
        _strip = new StripWindow();
        Settings.Current.PropertyChanged += SettingChanged;
        // The band follows the strip's place and height. It is there while either view is open, not only the strip:
        // otherwise all maximized windows would change size each time the strip is expanded or collapsed.
        _strip.Band = _band = new StripBand(_strip.StayInPlace);
        Settings.Current.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName is nameof(Settings.KeepSpace) or nameof(Settings.FontSize) or nameof(Settings.StripLeft) or nameof(Settings.StripTop)) UpdateBand();
        };
        _window.IsVisibleChanged += (_, _) => UpdateBand();
        _strip.IsVisibleChanged += (_, _) => UpdateBand();
        _save.Tick += (_, _) => SaveSettings();
        _messageOver.Tick += (_, _) => { _messageOver.Stop(); Message = null; RefreshViews(); };
        _quietOver.Tick += (_, _) => Update();
        _lookForChrome.Tick += (_, _) => LookForChrome();
        // Follow Windows when the user switches it between dark and light mode, and when monitors change.
        SystemEvents.UserPreferenceChanged += WindowsLookChanged;
        SystemEvents.DisplaySettingsChanged += MonitorsChanged;
        // Windows reports the shortcut to a window, so the full window must exist and pass it on, even while it is hidden.
        HwndSource.FromHwnd(new WindowInteropHelper(_window).EnsureHandle())!.AddHook(OnWindowMessage);
        CreateTray();
        _window.ShowCollapseTip();
        Update();
        // At sign-in a full window would be in the way, so then the app opens as the strip.
        if (e.Args.Contains(Autostart.Argument)) Collapse();
        else ShowWindow();
        RegisterShortcut();
        if (Settings.Current.Problem is { } problem) Say(problem);
        Connect();
    }

    // Makes the app known to Chrome and starts listening for the extension.
    private void Connect()
    {
        // A test copy must not take the place of the copy in real use.
        if (Names.Test == "" && ChromeSetup.Register(Settings.Folder) is { } problem) Say(problem);
        // Reports arrive on another thread and sometimes in bursts. One update on the window's own thread covers them all.
        _bridge.Changed += () =>
        {
            if (Interlocked.Exchange(ref _updateWaiting, 1) == 0) Dispatcher.BeginInvoke(Update);
        };
        try { _bridge.Start(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Say($"The connection to Chrome could not be opened. Exit Cr24 Media, start it again, and restart the PC if that doesn't help. (Details: {e.Message})");
        }
    }

    // Shows what Chrome reported last, and arranges to look again when the next quiet tab has to leave the list.
    private void Update()
    {
        Interlocked.Exchange(ref _updateWaiting, 0);
        _quietOver.Stop();
        var now = DateTime.UtcNow;
        var snapshot = Snapshot.Make(_bridge.Profiles, now, TimeSpan.FromSeconds(Settings.Current.KeepQuietSeconds));
        if (snapshot.NextChangeUtc is { } next)
        {
            // Never less than a little, so that a rounding error can't cause a rapid series of updates.
            _quietOver.Interval = TimeSpan.FromMilliseconds(Math.Clamp((next - now).TotalMilliseconds + 20, 50, 60_000));
            _quietOver.Start();
        }
        if (snapshot.Profiles > 0) _unconnectedSince = Environment.TickCount64;
        _snapshot = snapshot;
        LookForChrome(redraw: false);
        _window!.Show(snapshot);
        _strip!.Show(snapshot);
        UpdateIcon(snapshot);
    }

    // Checks whether Chrome is open, but only while the full window has to explain why nothing is connected.
    private void LookForChrome(bool redraw = true)
    {
        bool needed = _window!.IsVisible && _bridge.Profiles.Count == 0;
        _lookForChrome.IsEnabled = needed;
        if (!needed) return;
        _chromeIsRunning = ChromeSetup.ChromeIsRunning();
        // The explanation also changes with time, from "connecting" to how to install the extension.
        if (redraw) _window.Refresh();
    }

    // Draws the view that is open again, for example with a new message or other colours.
    private void RefreshViews()
    {
        if (_window!.IsVisible) _window.Refresh();
        if (_strip!.IsVisible) _strip.Refresh();
    }

    // Builds the tray icon and its right-click menu.
    private void CreateTray()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Show window", null, (_, _) => ShowWindow());
        var collapse = menu.Items.Add("Collapse to strip", null, (_, _) => Collapse());
        // A tick stands before this one while the strip is hidden. There is nothing to collapse to then.
        var hideStrip = new Forms.ToolStripMenuItem("Hide strip", null, (_, _) => Settings.Current.HideStrip = !Settings.Current.HideStrip);
        menu.Items.Add(hideStrip);
        menu.Opening += (_, _) => (hideStrip.Checked, collapse.Enabled) = (Settings.Current.HideStrip, !Settings.Current.HideStrip);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(new Forms.ToolStripMenuItem(VersionLabel) { Enabled = false });
        menu.Items.Add("Exit", null, (_, _) => Shutdown());
        _tray = new Forms.NotifyIcon { ContextMenuStrip = menu };
        _tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) ShowWindow(); };
    }

    // Shows the full window instead of the strip and gives it the keyboard.
    public void ShowWindow()
    {
        _strip!.Hide();
        _window!.ShowsSettings = false;
        _window.ShowInPlace();
        // The list is not kept up to date while hidden.
        LookForChrome(redraw: false);
        _window.Refresh();
        _window.Activate();
        _window.FocusList();
    }

    // The user switched "Hide strip" next to the clock: the strip and its band go at once, or come back. While the full window
    // is open, the strip waits until that is collapsed, as always.
    private void HideOrShowStrip()
    {
        _window!.ShowCollapseTip();
        if (Settings.Current.HideStrip) _strip!.Hide();
        else if (!_window.IsVisible) Collapse();
        UpdateBand();
    }

    // Shows the strip instead of the full window. Each returns to its own last place.
    public void Collapse()
    {
        if (_strip!.IsVisible) return;
        // While the user has the strip hidden, only the icon next to the clock stays.
        if (!Settings.Current.HideStrip) _strip.ShowOnMonitorOf(_window!);
        _window!.Conceal();
    }

    // The shortcut: collapse if the window is in use, otherwise bring it up from the strip, tray or background.
    private void Toggle()
    {
        if (_window!.IsVisible && _window.IsActive) Collapse();
        else ShowWindow();
    }

    // Asks Chrome to bring a tab to the front, also from a minimized window.
    public async void GoTo(PlayingTab tab)
    {
        // Windows only lets the program the user just clicked come to the front; pass that right on to Chrome.
        AllowSetForegroundWindow(-1 /* any program */);
        if (!await _bridge.AskAsync(tab.Profile, "show", tab.Tab.Id)) SayDisconnected();
        else if (Settings.Current.CollapseAfterSwitch && _window!.IsVisible) Collapse();
    }

    // Mutes a video or tab, or lets it be heard again. The list changes when Chrome confirms it, a moment later.
    public async void ToggleMute(PlayingTab tab)
    {
        // From now on this is the user's own choice for this tab.
        _mutedByButton.Remove(tab.Key);
        foreach (var what in tab.MuteRequests)
            if (!await _bridge.AskAsync(tab.Profile, what, tab.Tab.Id)) { SayDisconnected(); return; }
    }

    // Asks a YouTube tab to "play", "pause", "previous", "next", "like", "unlike", "shuffle" or "unshuffle". The answer is
    // the tab's next report.
    public async void Control(PlayingTab tab, string what)
    {
        // Playing or pausing one video is the user's own choice for it.
        if (what is "play" or "pause") _pausedByButton.Remove(tab.Key);
        if (!await _bridge.AskAsync(tab.Profile, what, tab.Tab.Id)) SayDisconnected();
    }

    // Moves the volume of a YouTube player. Dragging the slider gives many values; the newest one is sent about 20 times a
    // second and those in between are skipped.
    public async void SetVolume(PlayingTab tab, int volume)
    {
        bool busy = _volumes.ContainsKey(tab.Key);
        _volumes[tab.Key] = volume;
        if (busy) return;
        try
        {
            while (_volumes[tab.Key] is { } next)
            {
                _volumes[tab.Key] = null;
                if (!await _bridge.AskAsync(tab.Profile, "volume", tab.Tab.Id, next)) { SayDisconnected(); break; }
                await Task.Delay(50);
            }
        }
        finally { _volumes.Remove(tab.Key); }
        // By then Chrome has reported the real volume, which differs from the slider if the page didn't obey.
        await Task.Delay(Row.OwnVolumeMs + 100);
        if (_window!.IsVisible) _window.Refresh();
    }

    // Mutes every tab in the list, also the paused ones. If all are muted already, it brings back those it muted before.
    public async void ToggleMuteAll()
    {
        bool mute = !_snapshot.AllMuted;
        var tabs = _snapshot.ForMuteAll(_mutedByButton);
        if (mute) _mutedByButton.UnionWith(tabs.Select(t => t.Key));
        else _mutedByButton.Clear();
        // Each tab is muted or unmuted as by its own row's loudspeaker, so that YouTube pages show it. All these tabs are
        // either not muted yet or muted already, so the requests of a tab always go in the wanted direction.
        bool[] answered = await Task.WhenAll(tabs.SelectMany(t => t.MuteRequests.Select(what => _bridge.AskAsync(t.Profile, what, t.Tab.Id))));
        if (answered.Contains(false)) SayDisconnected();
    }

    // Pauses every YouTube video in the list. If all are paused already, it plays again those it paused before.
    public async void TogglePauseAll()
    {
        bool pause = !_snapshot.AllPaused;
        var tabs = _snapshot.ForPauseAll(_pausedByButton);
        if (pause) _pausedByButton.UnionWith(tabs.Select(t => t.Key));
        else _pausedByButton.Clear();
        bool[] answered = await Task.WhenAll(tabs.Select(t => _bridge.AskAsync(t.Profile, pause ? "pause" : "play", t.Tab.Id)));
        if (answered.Contains(false)) SayDisconnected();
    }

    // Gives a "pause all" button the icon and explanation for the current list. Without any YouTube tab it is greyed out,
    // and without any tabs it is hidden.
    public static void ShowPauseAll(Button button, Snapshot snapshot)
    {
        button.Visibility = snapshot.Tabs.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        button.IsEnabled = snapshot.Tabs.Any(t => t.HasPlayer);
        // A play sign while everything is paused, otherwise a pause sign.
        button.Content = snapshot.AllPaused ? "\uE768" : "\uE769";
        string tip = !button.IsEnabled ? "No YouTube videos to pause"
            : snapshot.AllPaused ? "Play the paused YouTube videos" : "Pause all YouTube videos (other sites keep playing)";
        button.ToolTip = tip;
        AutomationProperties.SetName(button, tip);
    }

    // Gives a "mute all" button the icon and explanation for the current list. Without any tabs it is hidden.
    public static void ShowMuteAll(Button button, Snapshot snapshot)
    {
        button.Visibility = snapshot.Tabs.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        // A crossed-out loudspeaker while everything is muted, otherwise a loudspeaker.
        button.Content = snapshot.AllMuted ? "\uE74F" : "\uE767";
        string tip = snapshot.AllMuted ? "All tabs are muted. Click to unmute them." : "Mute all tabs";
        button.ToolTip = tip;
        AutomationProperties.SetName(button, tip);
    }

    // Explains why a click had no effect.
    private void SayDisconnected() => Say("Chrome didn't answer. It may have just been closed. Please try again in a moment.");

    // Opens the folder that the user has to choose in Chrome.
    public void ShowExtensionFolder()
    {
        if (ChromeSetup.ExtensionFolder() is not { } folder)
        {
            Say("The extension folder is missing. Please install or build the app again.");
            return;
        }
        // Selecting the folder in Explorer, instead of opening it, shows the user what to choose.
        try { Process.Start("explorer.exe", $"/select,\"{folder}\"")?.Dispose(); }
        catch (Win32Exception e) { Say($"The folder could not be opened. It is {folder}. (Details: {e.Message})"); }
    }

    // Opens the project's page on GitHub in the user's browser.
    public void ShowProjectPage()
    {
        if (ProjectPage is not { } page) return;
        try { Process.Start(new ProcessStartInfo(page) { UseShellExecute = true })?.Dispose(); }
        catch (Win32Exception e) { Say($"Your browser could not be opened. The page is {page}. (Details: {e.Message})"); }
    }

    // Shows a message for a few seconds in whichever view is open.
    public void Say(string message)
    {
        Message = message;
        _messageOver.Stop();
        _messageOver.Start();
        RefreshViews();
    }

    // Writes the settings file, and tells the user if that fails.
    private void SaveSettings()
    {
        _save.Stop();
        Settings.Current.Save();
        if (Settings.Current.Problem is { } problem) Say(problem);
    }

    // Applies a changed setting right away. Settings not listed here are looked up when they are needed.
    private void SettingChanged(object? sender, PropertyChangedEventArgs e)
    {
        // This one is not kept in the settings file, so there is nothing to save.
        if (e.PropertyName == nameof(Settings.StartWithWindows))
        {
            if (Autostart.Problem is { } problem) Say(problem);
            return;
        }
        // If the settings file could not be read, the user's own choices may still be in it. The app noting where its windows
        // are is no reason to replace it then; only a choice the user makes now is.
        if (Settings.Current.FileIsUnread
            && e.PropertyName is (nameof(Settings.StripLeft) or nameof(Settings.StripTop) or nameof(Settings.WindowPlace))) return;
        // Saved shortly after the last change, so dragging a slider does not write the file dozens of times.
        _save.Stop();
        _save.Start();
        switch (e.PropertyName)
        {
            case nameof(Settings.Theme) or nameof(Settings.FontSize) or nameof(Settings.Transparency):
                RefreshLook();
                break;
            case nameof(Settings.Shortcut):
                RegisterShortcut();
                break;
            case nameof(Settings.HideStrip):
                HideOrShowStrip();
                break;
            case nameof(Settings.AlwaysOnTop):
                _window!.Topmost = Settings.Current.AlwaysOnTop;
                break;
            case nameof(Settings.KeepQuietSeconds):
                Update();
                break;
        }
    }

    // Gives both views the current colours, text size and glass.
    private void RefreshLook()
    {
        Theme.Apply();
        Theme.ApplyGlass(_window!);
        Theme.ApplyGlass(_strip!);
        RefreshViews();
    }

    // A monitor was connected, removed or resized, so the strip and its band may have to move.
    private void MonitorsChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(_strip!.StayInPlace);
        UpdateBand();
    }

    // Reserves the band for the strip, or gives it back. It waits until the app has finished what it is doing, because one
    // view closes just before the other opens, and the band should not disappear in between.
    private void UpdateBand() => Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
    {
        bool wanted = Settings.Current is { KeepSpace: true, HideStrip: false } && (_window!.IsVisible || _strip!.IsVisible);
        _band!.Want(wanted && Settings.Current is { StripLeft: { } left, StripTop: { } top } ? (left, top) : null, Settings.Current.FontSize * 2);
    });

    // The user changed something about how Windows looks. It only matters here if the app follows Windows' dark or light mode.
    private void WindowsLookChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.General && Settings.Current.Theme == ThemeChoice.Automatic)
            Dispatcher.BeginInvoke(RefreshLook);
    }

    // Asks Windows to report the chosen key combination even while another program is in use.
    // This lasts only while the app runs. Windows refuses if another program already uses the combination.
    private void RegisterShortcut()
    {
        IntPtr handle = new WindowInteropHelper(_window!).Handle;
        UnregisterHotKey(handle, ToggleKey);
        const uint alt = 1, ctrl = 2, shift = 4, noRepeat = 0x4000, pageUp = 0x21, f10 = 0x79;
        bool accepted = Settings.Current.Shortcut switch
        {
            ShortcutChoice.CtrlAltPageUp => RegisterHotKey(handle, ToggleKey, ctrl | alt | noRepeat, pageUp),
            ShortcutChoice.CtrlShiftF10 => RegisterHotKey(handle, ToggleKey, ctrl | shift | noRepeat, f10),
            _ => true,
        };
        if (!accepted) Say("Another program already uses this keyboard shortcut. Please choose the other one in the settings.");
    }

    // Receives the messages Windows sends to the full window, and reacts when one says that the shortcut was pressed.
    private IntPtr OnWindowMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int shortcutPressed = 0x0312;
        if (message == shortcutPressed)
        {
            handled = true;
            Toggle();
        }
        return IntPtr.Zero;
    }

    // Shows a triangle, like a play button: green with the number of playing tabs, orange if there are only muted ones, and grey
    // if there is nothing to hear.
    private void UpdateIcon(Snapshot snapshot)
    {
        int playing = snapshot.Count(TabState.Playing), muted = snapshot.Count(TabState.Muted);
        string tip = snapshot.Profiles == 0 ? "Cr24 Media: not connected to Chrome" : $"Cr24 Media: {playing} playing, {muted} muted";
        if (_tray!.Text != tip) _tray.Text = tip;

        // These are the dark-mode colours of Theme.Apply. Change them in both places.
        var color = playing > 0 ? Drawing.Color.FromArgb(61, 220, 132)
            : muted > 0 ? Drawing.Color.FromArgb(255, 123, 84)
            : Drawing.Color.FromArgb(163, 170, 181);
        if (_iconShown == (color, playing)) return;
        _iconShown = (color, playing);

        // Draw the icon in memory; no image file is involved.
        using var bitmap = new Drawing.Bitmap(32, 32);
        using (var g = Drawing.Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TextRenderingHint = Drawing.Text.TextRenderingHint.AntiAlias;
            using var fill = new Drawing.SolidBrush(color);
            g.FillPolygon(fill, [new Drawing.PointF(1, 0), new Drawing.PointF(1, 32), new Drawing.PointF(32, 16)]);
            if (playing > 0)
            {
                using var font = new Drawing.Font("Segoe UI", playing > 9 ? 16 : 24, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
                using var center = new Drawing.StringFormat { Alignment = Drawing.StringAlignment.Center, LineAlignment = Drawing.StringAlignment.Center };
                g.DrawString(playing > 99 ? "99" : playing.ToString(), font, Drawing.Brushes.Black, new Drawing.RectangleF(-5, 0, 31, 33), center);
            }
        }
        // Copy the icon, then release the original: Windows does not free it by itself.
        IntPtr handle = bitmap.GetHicon();
        var old = _tray.Icon;
        using (var temporary = Drawing.Icon.FromHandle(handle)) _tray.Icon = (Drawing.Icon)temporary.Clone();
        _tray.Visible = true;
        DestroyIcon(handle);
        // The old icon may only go once neither the tray nor the window uses it any more.
        _window!.SetIcon(_tray.Icon.Handle);
        old?.Dispose();
    }

    // Cleans up however the app ends: through "Exit" or because Windows shuts down.
    protected override void OnExit(ExitEventArgs e)
    {
        _bridge.Dispose();
        if (_save.IsEnabled) Settings.Current.Save();
        SystemEvents.UserPreferenceChanged -= WindowsLookChanged;
        SystemEvents.DisplaySettingsChanged -= MonitorsChanged;
        // Without this the icon would stay next to the clock until the mouse passes over it.
        _tray?.Dispose();
        // Give the space at the top of the screen back.
        _band?.Dispose();
        base.OnExit(e);
    }

    // Declarations of the Windows functions used above.
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr window, int id);
    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
}
