// The narrow strip shown when the window is collapsed. Click it to expand; drag it to move it along the top edge of any
// monitor; drag one of its ends to change its width. It shows how many tabs are playing, and the title if there is only one.
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Cr24Media.Core;
using Forms = System.Windows.Forms;

namespace Cr24Media;

public partial class StripWindow : Window
{
    private Snapshot _snapshot = Snapshot.Empty;
    // Everything visible at the last drawing, to notice whether anything changed.
    private object? _shown;
    // When the strip was last shown, see JustAppeared.
    private long _appearedAt;
    // True while the user moves the strip or changes its width. The strip must not move by itself then.
    private bool _dragging;
    // Where the mouse and the strip were when the user began to drag one of its ends.
    private int _mouseAtStart;
    private Area _placeAtStart;
    // Waits until the monitors have settled after a change before the strip is drawn afresh.
    private DispatcherTimer? _redraw;

    // Knows where the strip of the other app is, so that they don't cover each other.
    public StripBand? Band { get; set; }

    // Prepares the strip and gives it the glass look as soon as Windows has created it.
    public StripWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            var source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)!;
            source.AddHook(Theme.KeepGlass);
            source.AddHook(FollowSize);
            Theme.ApplyGlass(this);
        };
    }

    // The running app, which does the work behind the clicks.
    private static App App => (App)Application.Current;

    // Alt+F4 would close the strip for good, and a closed window can never be shown again. Exiting the app still works,
    // because closing can't be refused then.
    protected override void OnClosing(CancelEventArgs e) => e.Cancel = true;

    // Shows the newest list, or keeps it for later while the strip is hidden.
    public void Show(Snapshot snapshot)
    {
        _snapshot = snapshot;
        if (IsVisible) Refresh();
    }

    // Updates the counts and the text.
    public void Refresh()
    {
        SetWidth();
        int playing = _snapshot.Count(TabState.Playing), muted = _snapshot.Count(TabState.Muted), quiet = _snapshot.Count(TabState.Quiet), paused = _snapshot.Count(TabState.Paused);
        // Mention what matters most: a message, then playing tabs, then muted ones.
        // A title is only shown if it is the only one of its kind; naming one of several would be arbitrary.
        var mention = playing > 0 ? _snapshot.Tabs.Where(t => t.State == TabState.Playing).ToList()
            : _snapshot.Tabs.Where(t => t.State == TabState.Muted).ToList();
        string text = App.Message
            ?? (mention.Count == 1 ? mention[0].FullName
            : playing > 1 ? $"{playing} tabs are playing"
            : muted > 1 ? $"{muted} tabs are muted"
            : _snapshot.Profiles == 0 ? "Not connected to Chrome" : "Nothing is playing");
        // Pointing at the text shows it in full, or all titles if it only says how many there are.
        string tip = App.Message == null && mention.Count > 1 ? string.Join("\n", mention.Select(t => t.FullName)) : text;

        var now = (playing, muted, quiet, paused, text, tip, Theme.IsDark);
        if (now.Equals(_shown)) return;
        _shown = now;

        Fill(Playing, PlayingDot, PlayingCount, Tone.Playing, playing);
        Fill(Muted, MutedDot, MutedCount, Tone.Muted, muted);
        Fill(Quiet, QuietDot, QuietCount, Tone.Quiet, quiet);
        Fill(Paused, PausedDot, PausedCount, Tone.Quiet, paused);
        App.ShowMuteAll(MuteAll, _snapshot);
        App.ShowPauseAll(PauseAll, _snapshot);
        Divider.Visibility = ShowIf(playing + muted + quiet + paused > 0);
        Now.Text = text;
        Now.ToolTip = tip;
        AutomationProperties.SetName(this, $"{playing} tabs playing, {muted} muted, {quiet} quiet, {paused} paused. {text}");
    }

    // Shows one triangle or pause icon with its count, or neither if the count is zero.
    private static void Fill(UIElement item, Shape dot, TextBlock number, Tone tone, int count)
    {
        item.Visibility = ShowIf(count > 0);
        dot.Fill = Theme.Dot(tone);
        number.Text = count.ToString();
    }

    // Something hidden takes up no room; the text gets it, so the strip itself keeps its width.
    private static Visibility ShowIf(bool condition) => condition ? Visibility.Visible : Visibility.Collapsed;

    // The strip can appear right under the mouse. After a double click on the window's title bar, the second click would
    // land on it and undo the first, so clicks are ignored for half a second.
    private bool JustAppeared => Environment.TickCount64 - _appearedAt < 500;

    // The pause button at the right end.
    private void PauseAllClicked(object sender, RoutedEventArgs e)
    {
        if (!JustAppeared) App.TogglePauseAll();
    }

    // The loudspeaker button at the right end.
    private void MuteAllClicked(object sender, RoutedEventArgs e)
    {
        if (!JustAppeared) App.ToggleMuteAll();
    }

    // Appears where the user left it. The very first time, that is the top centre of the monitor the main window is on.
    public void ShowOnMonitorOf(Window main)
    {
        _appearedAt = Environment.TickCount64;
        Refresh();
        var monitor = StripBand.AreaOf(main);
        bool first = Settings.Current is not { StripLeft: not null, StripTop: not null };
        // Go to the right monitor before appearing, because its scaling decides how wide the strip becomes.
        if (first) Desktop.Move(this, monitor, keepSize: true);
        else StayInPlace();
        Show();
        // The first time, Windows reserves room for a title bar the strip does not have. Asking again gives the right size.
        SizeToContent = SizeToContent.Manual;
        SizeToContent = SizeToContent.WidthAndHeight;
        UpdateLayout();
        if (first) RememberPlace(monitor.Left + (monitor.Width - Desktop.PlaceOf(this).Width) / 2, monitor.Top);
        StayInPlace();
    }

    // Gives the strip the width the user chose, or the normal one. It is never too narrow for a few words of text, and never
    // wider than its monitor.
    private void SetWidth()
    {
        if (_dragging) return;
        double font = Settings.Current.FontSize;
        Bar.MinWidth = font * 25;
        Bar.Width = Math.Max(Bar.MinWidth, Settings.Current.StripWidth ?? font * 39);
        if (Settings.Current is { StripLeft: { } left, StripTop: { } top })
            Bar.MaxWidth = Math.Max(Bar.MinWidth, (StripBand.AreaAt(left, top).Width - 2 * StripBand.GapAt(left, top)) / Scale);
    }

    // How many real pixels one of WPF's units has on this monitor.
    private double Scale => VisualTreeHelper.GetDpi(this).DpiScaleX;

    // Dragging an end of the strip. The mouse's real position on the screen is used, because positions within the strip shift
    // while it changes.
    private void EndMoved(object sender, DragDeltaEventArgs e) => Resize(sender == LeftEnd, Forms.Cursor.Position.X);
    private void EndReleased(object sender, DragCompletedEventArgs e) => FinishResize(sender == LeftEnd);

    private void EndPressed(object sender, DragStartedEventArgs e)
    {
        _dragging = true;
        (_mouseAtStart, _placeAtStart) = (Forms.Cursor.Position.X, Desktop.PlaceOf(this));
    }

    // Follows the mouse. The other end stays where it is, and the end being dragged stops at the edge of the monitor.
    private void Resize(bool left, int mouse)
    {
        var (start, area) = (_placeAtStart, StripBand.AreaOf(this));
        int gap = StripBand.GapAt(start.Left, start.Top), moved = mouse - _mouseAtStart;
        int wanted = start.Width + (left ? -moved : moved);
        int most = left ? start.Right - area.Left - gap : area.Right - gap - start.Left;
        Bar.Width = Math.Max(Bar.MinWidth, Math.Min(wanted, most) / Scale);
        UpdateLayout();
        if (left) Desktop.Move(this, start with { Left = start.Right - Desktop.PlaceOf(this).Width }, keepSize: true);
    }

    // Remembers the new width, or treats it as a click on the strip if the end wasn't moved.
    private void FinishResize(bool left)
    {
        _dragging = false;
        var now = Desktop.PlaceOf(this);
        if (Math.Abs(now.Width - _placeAtStart.Width) < 4)
        {
            SetWidth();
            if (!JustAppeared) App.ShowWindow();
        }
        else
        {
            Settings.Current.StripWidth = Bar.ActualWidth;
            // Dragging the right end doesn't change the place, so the saved one stays, even if the strip had to move aside.
            if (left) RememberPlace(now.Left, _placeAtStart.Top);
        }
        StayInPlace();
    }

    // Tells a click from a drag: a click leaves the strip where it was and expands it.
    private void Pressed(object sender, MouseButtonEventArgs e)
    {
        if (JustAppeared) return;
        var before = Desktop.PlaceOf(this);
        _dragging = true;
        try { DragMove(); } // returns when the mouse button is released
        // After a very quick click the button is already up again. That is simply a click.
        catch (InvalidOperationException) { }
        finally { _dragging = false; }
        var after = Desktop.PlaceOf(this);
        if (Math.Abs(after.Left - before.Left) < 4 && Math.Abs(after.Top - before.Top) < 4) App.ShowWindow();
        else
        {
            var monitor = StripBand.AreaOf(this);
            RememberPlace(Math.Max(monitor.Left, Math.Min(after.Left, monitor.Right - after.Width)), monitor.Top);
        }
        StayInPlace();
    }

    // Notes the strip's place in the settings, so it returns there after a restart.
    private static void RememberPlace(int left, int top) => (Settings.Current.StripLeft, Settings.Current.StripTop) = (left, top);

    // Keeps the strip in its place when its size or the monitors change. Its size changes with the text size, the user's
    // choice of width and the monitor's scaling. Windows sends this message once the strip really has its new size. WPF's own
    // "SizeChanged" comes too early: the old width would be used, and a growing strip would stick out of the screen.
    private IntPtr FollowSize(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int moved = 0x0003, resized = 0x0005, displayChanged = 0x007E, scalingChanged = 0x02E0;
        if (message is displayChanged or scalingChanged) RedrawSoon();
        // Something else can move the strip too: Windows pushes windows out of the band while monitors disconnect and
        // return, for example after standby. Such a move is undone. The strip's own moves end here without a change.
        // Moved right after this message, because Windows is still busy with the window.
        if (message is moved or resized) Dispatcher.BeginInvoke(DispatcherPriority.Send, StayInPlace);
        return IntPtr.Zero;
    }

    // After a monitor was disconnected and connected again, the strip can keep a picture made for the other monitor:
    // parts of it are missing, or it is stretched with too large text, although its size is right. Hiding the window for
    // a moment makes it draw everything again. Each further change restarts the wait, so this happens once.
    private void RedrawSoon()
    {
        if (_redraw == null)
        {
            _redraw = new() { Interval = TimeSpan.FromSeconds(2) };
            _redraw.Tick += async (_, _) =>
            {
                _redraw.Stop();
                if (!IsVisible) return;
                const int hide = 0, showWithoutFocus = 8;
                IntPtr window = new WindowInteropHelper(this).Handle;
                ShowWindow(window, hide);
                await Task.Delay(200);
                // The app may have hidden the strip meanwhile; then it stays hidden.
                if (IsVisible) ShowWindow(window, showWithoutFocus);
                StayInPlace();
            };
        }
        _redraw.Stop();
        _redraw.Start();
    }

    // Puts the strip where the user left it, against the top edge of that monitor. It moves aside only as far and as long
    // as needed: when it is too wide for that place, or while the monitor is disconnected.
    public void StayInPlace()
    {
        if (_dragging || Settings.Current is not { StripLeft: { } left, StripTop: { } top }) return;
        // The strip may have come to a wider or narrower monitor.
        SetWidth();
        UpdateLayout();
        Area now = Desktop.PlaceOf(this), monitor = StripBand.AreaAt(left, top);
        int x = Placement.Strip(left, now.Width, monitor, StripBand.GapAt(left, top)), y = monitor.Top;
        // The saved place stays the goal, so the strip returns to it when the other one no longer needs the room.
        if (Band != null) x = Band.MakeRoom(x, y, IsVisible ? now.Width : 0);
        if ((now.Left, now.Top) != (x, y)) Desktop.Move(this, new(x, y, x, y), keepSize: true);
    }

    // Asks Windows to hide or show a window, without WPF treating the strip as closed or reopened.
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int how);
}
