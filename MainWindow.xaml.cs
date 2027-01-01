// The window that lists the tabs playing sound, goes to a tab when its row is clicked or its number is pressed, mutes
// tabs, and controls YouTube players. It also holds the settings.
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Cr24Media.Core;

namespace Cr24Media;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<Row> _rows = [];
    private Snapshot _snapshot = Snapshot.Empty;
    // Where the app itself put the window. While it is still there, the user has not moved it.
    private Area? _putAt;
    // Set when the monitors changed while the window was open: Windows may have moved it, so its place is not the user's choice.
    private bool _movedByWindows;
    private bool _showsSettings;

    // Prepares the window: the list, the settings panel, and the reactions to messages from Windows.
    public MainWindow()
    {
        InitializeComponent();
        List.ItemsSource = _rows;
        SettingsPanel.DataContext = Settings.Current;
        // The version comes from the project file, through the app itself.
        VersionLink.Content = App.VersionLabel;
        // Press the choice buttons that match the saved settings.
        foreach (RadioButton b in ThemeChoices.Children) b.IsChecked = (string)b.Tag == Settings.Current.Theme.ToString();
        foreach (RadioButton b in ShortcutChoices.Children) b.IsChecked = (string)b.Tag == Settings.Current.Shortcut.ToString();
        SizeChanged += (_, e) => { if (e.WidthChanged) FitPictures(); };
        SourceInitialized += (_, _) =>
        {
            var source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)!;
            source.AddHook(Theme.KeepGlass);
            source.AddHook(CollapseOnTitleClick);
            source.AddHook(MaximizeInsideTaskbar);
            source.AddHook(RememberAfterMove);
            Theme.ApplyGlass(this);
        };
    }

    // The running app, which does the work behind the clicks.
    private static App App => (App)Application.Current;

    // Collapses the window when its title bar is clicked, like old Winamp. Dragging the title bar still moves it.
    private IntPtr CollapseOnTitleClick(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int titleBarPressed = 0x00A1, titleBarDoubleClick = 0x00A3, onTitle = 2;
        if (message is not (titleBarPressed or titleBarDoubleClick) || wParam != onTitle) return IntPtr.Zero;
        handled = true;

        // Let Windows do its normal work first: it moves the window along and returns when the button is released.
        // If neither the mouse nor the window has moved by then, it was a click. (A double click would maximize the
        // window, so that is not passed on.)
        bool moved = false;
        if (message == titleBarPressed)
        {
            GetCursorPos(out var mouseBefore);
            var before = Desktop.PlaceOf(this);
            DefWindowProc(window, message, wParam, lParam);
            GetCursorPos(out var mouseAfter);
            var after = Desktop.PlaceOf(this);
            moved = Math.Abs(mouseAfter.X - mouseBefore.X) >= 4 || Math.Abs(mouseAfter.Y - mouseBefore.Y) >= 4 || after != before;
        }
        // Collapse once Windows has finished with this mouse press.
        if (!moved) Dispatcher.BeginInvoke(App.Collapse);
        return IntPtr.Zero;
    }

    // The window has no close button, but Windows can still ask it to close, with Alt+F4 or from the taskbar. That collapses it
    // to the strip, like every other way; only "Exit" next to the clock ends the app.
    // This also runs when the app ends, so the last place is remembered then too. The strip comes a moment later and not
    // right here, because an app that is ending never gets to that and so doesn't show it once more.
    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = true;
        Conceal();
        Dispatcher.BeginInvoke(App.Collapse);
    }

    // Says what the collapse button does: without the strip, only the icon next to the clock is left.
    public void ShowCollapseTip()
    {
        bool hidden = Settings.Current.HideStrip;
        CollapseButton.ToolTip = hidden ? "Hide the window (Esc). The icon next to the clock opens it again." : "Collapse to a strip (Esc)";
        System.Windows.Automation.AutomationProperties.SetName(CollapseButton, hidden ? "Hide the window" : "Collapse to strip");
    }

    // Hides the window and remembers where it was.
    public void Conceal()
    {
        RememberPlace();
        Hide();
    }

    // Shows the window with the size, position and monitor it had when it was last hidden, also after a restart.
    public void ShowInPlace()
    {
        Area? target = null;
        // A window that is still maximized or minimized from before is put back correctly by Windows itself.
        if (!IsVisible && WindowState == WindowState.Normal && Settings.Current.WindowPlace is { Width: > 0, Height: > 0 } saved)
        {
            // Otherwise WPF would centre the window again when it appears for the first time.
            WindowStartupLocation = WindowStartupLocation.Manual;
            Desktop.Move(this, Placement.Fit(new(saved.Left, saved.Top, saved.Left + saved.Width, saved.Top + saved.Height), Desktop.Monitors()));
            if (saved.Maximized) WindowState = WindowState.Maximized;
            else target = Desktop.PlaceOf(this);
        }
        bool appears = !IsVisible;
        Show();
        // Back to its former size, which can also be maximized.
        if (WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(this);
        // The first time after a monitor was disconnected and connected again, showing the window can move it to another
        // monitor, although it was put in the right place just before. So the place is checked again once it is there, and
        // once more when Windows and WPF have finished with it.
        if (appears && target is { } wanted)
        {
            PutBack(wanted);
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () => PutBack(wanted));
        }
        if (appears) (_putAt, _movedByWindows) = (target ?? CurrentPlace().Place, false);
    }

    // Moves the shown window to where it belongs, unless it is already there, or hidden or maximized by now.
    private void PutBack(Area wanted)
    {
        if (IsVisible && WindowState == WindowState.Normal && Desktop.PlaceOf(this) != wanted) Desktop.Move(this, wanted);
    }

    // Notes the window's place in the settings. If its monitor was missing and the app had to put it somewhere else, the
    // old place is kept until the user moves the window, so it returns there once the monitor is back.
    private void RememberPlace()
    {
        if (!IsVisible || _movedByWindows) return;
        var (place, maximized) = CurrentPlace();
        if (place == _putAt && maximized == Settings.Current.WindowPlace?.Maximized) return;
        Settings.Current.WindowPlace = new(place.Left, place.Top, place.Width, place.Height, maximized);
    }

    // Where the window is. For a maximized or minimized one, this is the place it goes back to.
    private (Area Place, bool Maximized) CurrentPlace() =>
        WindowState == WindowState.Normal ? (Desktop.PlaceOf(this), false) : Desktop.NormalPlaceOf(this);

    // Windows sends this message when the user stops moving or resizing the window. Remembering the place right away
    // means that it isn't lost if the app or the PC stops unexpectedly.
    private IntPtr RememberAfterMove(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int moveOrResizeEnded = 0x0232;
        // Sent when a monitor is disconnected or connected, or its resolution changes. Without this, closing the window
        // afterwards would save the place Windows moved it to, and it would not return to its monitor.
        const int displayChanged = 0x007E;
        if (message == displayChanged) _movedByWindows = true;
        // The user moved or resized the window, so this place is wanted again.
        if (message == moveOrResizeEnded)
        {
            _movedByWindows = false;
            RememberPlace();
        }
        return IntPtr.Zero;
    }

    // Uses the tray icon's current picture for the window and taskbar too. Windows gets the same icon as the tray, so the caller
    // must keep it until the next one is set. WPF's own "Icon" property would make a new copy at every change and release it
    // only much later, so that they pile up.
    public void SetIcon(IntPtr icon)
    {
        const int setIcon = 0x0080, small = 0, large = 1;
        IntPtr window = new WindowInteropHelper(this).EnsureHandle();
        SendMessage(window, setIcon, small, icon);
        SendMessage(window, setIcon, large, icon);
    }

    // Shows the newest list, or keeps it for later while the window is hidden.
    public void Show(Snapshot snapshot)
    {
        _snapshot = snapshot;
        if (IsVisible) Refresh();
    }

    // Leaves out the cover pictures in a narrow window. Otherwise the buttons that appear when the mouse is on a row would push
    // its title, its status and its loudspeaker out of the window. Larger text needs more room.
    private void FitPictures()
    {
        double needed = 640 + 16 * (Settings.Current.FontSize - Settings.NormalFont);
        var wanted = ActualWidth > 0 && ActualWidth < needed ? Visibility.Collapsed : Visibility.Visible;
        if ((Visibility)Resources["PictureVisibility"] != wanted) Resources["PictureVisibility"] = wanted;
    }

    // Changes the visible list to match the newest one. Rows are reused, so that selection and scroll position are kept.
    public void Refresh()
    {
        // Here too, because the text size can change while the window is open.
        FitPictures();
        var tabs = _snapshot.Tabs;
        var keys = tabs.Select(t => t.Key).ToHashSet();
        for (int i = _rows.Count - 1; i >= 0; i--)
            if (!keys.Contains(_rows[i].Key)) _rows.RemoveAt(i);
        for (int i = 0; i < tabs.Count; i++)
        {
            int at = i;
            while (at < _rows.Count && _rows[at].Key != tabs[i].Key) at++;
            if (at == _rows.Count) _rows.Insert(i, new Row(tabs[i].Key));
            else if (at != i) _rows.Move(at, i);
            // Tabs 1 to 9 get their own digit and the tenth gets 0, in the order of the keys on the keyboard.
            _rows[i].Show(tabs[i], i < 9 ? $"{i + 1}" : i == 9 ? "0" : "", _snapshot.Profiles > 1);
        }

        Empty.Visibility = tabs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (tabs.Count == 0)
        {
            EmptyText.Text = App.EmptyText;
            ShowExtension.Visibility = App.ExtensionIsMissing ? Visibility.Visible : Visibility.Collapsed;
        }

        App.ShowPauseAll(PauseAll, _snapshot);
        App.ShowMuteAll(MuteAll, _snapshot);

        ShowSummary();
    }

    // The bottom line: a recent message if there is one, otherwise the totals, or a word about the settings while they are open.
    private void ShowSummary()
    {
        int playing = _snapshot.Count(TabState.Playing), muted = _snapshot.Count(TabState.Muted);
        Summary.Text = App.Message ?? (ShowsSettings ? "Every change is applied and saved at once."
            : _snapshot.Profiles == 0 ? "Not connected to Chrome"
            : $"{playing} playing" + (muted > 0 ? $"  ·  {muted} muted" : "") + (_snapshot.Profiles > 1 ? $"  ·  {_snapshot.Profiles} Chrome profiles" : ""));
    }

    // A click on a row goes to its tab.
    private void RowClicked(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem { DataContext: Row row }) App.GoTo(row.Tab);
    }

    // Releasing the mouse on the volume slider or between the buttons above it is not a click on the row, which would go to
    // the tab.
    private void ControlsReleased(object sender, MouseButtonEventArgs e) => e.Handled = true;

    // The buttons of a YouTube row. Play, like and shuffle do the opposite of what the row shows now.
    private void PreviousClicked(object sender, RoutedEventArgs e) => Control(sender, _ => "previous");
    private void NextClicked(object sender, RoutedEventArgs e) => Control(sender, _ => "next");
    private void PlayClicked(object sender, RoutedEventArgs e) => Control(sender, row => row.Paused ? "play" : "pause");
    private void LikeClicked(object sender, RoutedEventArgs e) => Control(sender, row => row.Liked ? "unlike" : "like");
    private void ShuffleClicked(object sender, RoutedEventArgs e) => Control(sender, row => row.Shuffled ? "unshuffle" : "shuffle");

    // Finds the row that the clicked button belongs to, and passes on what "what" says for it.
    private static void Control(object sender, Func<Row, string> what)
    {
        if (sender is Button { DataContext: Row row }) App.Control(row.Tab, what(row));
    }

    // The loudspeaker of a row.
    private void MuteClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: Row row }) App.ToggleMute(row.Tab);
    }

    // The button that helps to install the extension. It is only there while the extension is missing.
    private void ShowExtensionClicked(object sender, RoutedEventArgs e) => App.ShowExtensionFolder();

    // Keyboard control while this window is in use.
    private void KeyPressed(object sender, KeyEventArgs e)
    {
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        int number = e.Key switch
        {
            >= Key.D0 and <= Key.D9 => e.Key - Key.D0,
            >= Key.NumPad0 and <= Key.NumPad9 => e.Key - Key.NumPad0,
            _ => -1,
        };

        // Ctrl with +, - or 0: larger, smaller or normal text.
        if (ctrl && (e.Key is Key.OemPlus or Key.Add)) Settings.Current.FontSize++;
        else if (ctrl && (e.Key is Key.OemMinus or Key.Subtract)) Settings.Current.FontSize--;
        else if (ctrl && number == 0) Settings.Current.FontSize = Settings.NormalFont;
        // The settings hide the list, so Esc and Backspace first close them. The other keys of the list do nothing there.
        else if (ShowsSettings && e.Key is (Key.Escape or Key.Back)) ToggleSettings();
        else if (ShowsSettings) return;
        // A digit alone: go to that tab; 0 means the tenth.
        else if (number >= 0 && Keyboard.Modifiers == ModifierKeys.None)
        {
            int index = number == 0 ? 9 : number - 1;
            if (index < _snapshot.Tabs.Count) App.GoTo(_snapshot.Tabs[index]);
            else App.Say($"There is no tab number {index + 1}.");
        }
        else if (e.Key == Key.Escape) App.Collapse();
        else if (e.Key == Key.Enter && List.IsKeyboardFocusWithin && List.SelectedItem is Row row) App.GoTo(row.Tab);
        // M: mute the selected tab, or let it be heard again.
        else if (e.Key == Key.M && Keyboard.Modifiers == ModifierKeys.None && List.SelectedItem is Row chosen) App.ToggleMute(chosen.Tab);
        else return;
        e.Handled = true;
    }

    // Puts the keyboard in the list, so that number keys and arrows work at once.
    public void FocusList() => List.Focus();

    // Whether the settings fill the window. The list behind them stays as it is and comes back when they are closed. Opening
    // the window from the strip or the tray closes them too.
    public bool ShowsSettings
    {
        get => _showsSettings;
        set
        {
            if (_showsSettings == value) return;
            _showsSettings = value;
            Views.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
            SettingsPanel.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            Heading.Text = value ? "Settings" : "Cr24 Media";
            Gear.Tag = value ? "Open" : null;
            Gear.ToolTip = value ? "Close the settings (Esc)" : "Settings";
            if (value) { SettingsPanel.ScrollToTop(); Settings.Current.CheckStartWithWindows(); }
            ShowSummary();
        }
    }

    // Opens or closes the settings and gives the keyboard to what is visible then.
    private void ToggleSettings()
    {
        ShowsSettings = !ShowsSettings;
        if (ShowsSettings) SettingsPanel.Focus();
        else FocusList();
    }

    // The version number at the top of the settings.
    private void VersionClicked(object sender, RoutedEventArgs e) => App.ShowProjectPage();

    // The buttons in the title bar, from left to right.
    private void PauseAllClicked(object sender, RoutedEventArgs e) => App.TogglePauseAll();
    private void MuteAllClicked(object sender, RoutedEventArgs e) => App.ToggleMuteAll();
    private void SettingsClicked(object sender, RoutedEventArgs e) => ToggleSettings();
    private void CollapseClicked(object sender, RoutedEventArgs e) => App.Collapse();

    // The choices of colours and shortcut. Each button carries the name of the setting's value in its Tag.
    private void ThemeChosen(object sender, RoutedEventArgs e) =>
        Settings.Current.Theme = Enum.Parse<ThemeChoice>((string)((RadioButton)sender).Tag);
    private void ShortcutChosen(object sender, RoutedEventArgs e) =>
        Settings.Current.Shortcut = Enum.Parse<ShortcutChoice>((string)((RadioButton)sender).Tag);

    // A window without a standard title bar would cover the taskbar when maximized. Windows asks for the maximized
    // size with this message; answer with the part of the monitor that is not taken by the taskbar.
    private static IntPtr MaximizeInsideTaskbar(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int askSizeLimits = 0x0024;
        if (message != askSizeLimits) return IntPtr.Zero;
        var screen = System.Windows.Forms.Screen.FromHandle(window);
        var limits = Marshal.PtrToStructure<SizeLimits>(lParam);
        limits.MaxX = screen.WorkingArea.Left - screen.Bounds.Left;
        limits.MaxY = screen.WorkingArea.Top - screen.Bounds.Top;
        limits.MaxWidth = screen.WorkingArea.Width;
        limits.MaxHeight = screen.WorkingArea.Height;
        Marshal.StructureToPtr(limits, lParam, false);
        return IntPtr.Zero;
    }

    // The part of Windows' answer form (MINMAXINFO) up to the fields filled in above.
    [StructLayout(LayoutKind.Sequential)]
    private struct SizeLimits { public int Reserved1, Reserved2, MaxWidth, MaxHeight, MaxX, MaxY; }

    // Declarations of the Windows functions used for the icon and the click on the title bar.
    private record struct Point(int X, int Y);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")] private static extern IntPtr DefWindowProc(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
}
