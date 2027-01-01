// The user's choices, and the one small file they are kept in.
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cr24Media;

public enum ThemeChoice { Automatic, Dark, Light }

// The keyboard shortcuts offered to show or collapse the window from any program.
// Ctrl+Alt+letter is avoided on purpose: on many keyboards it types accented letters.
public enum ShortcutChoice { CtrlAltPageUp, CtrlShiftF10, Off }

// Where the full window was, in screen pixels. For a maximized window this is the place it goes back to.
public sealed record SavedPlace(int Left, int Top, int Width, int Height, bool Maximized);

public sealed class Settings : INotifyPropertyChanged
{
    // The limits of the sliders in the settings panel; MainWindow.xaml uses them too. The sliders only accept numbers of the
    // type "double", also for whole seconds.
    // 20 is the largest text with which nothing is cut off or overlaps, also in the smallest window (measured in every view).
    public const double SmallestFont = 12, LargestFont = 20, NormalFont = 16, LongestKeepQuiet = 60;

    private static readonly JsonSerializerOptions Format = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    // The app's own folder. The small file that tells Chrome about the relay is kept here too.
    public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Cr24Media" + Core.Names.Test);
    private static readonly string FilePath = Path.Combine(Folder, "settings.json");

    public static Settings Current { get; private set; } = new();

    // A plain-language message if the settings could not be loaded or saved.
    [JsonIgnore] public string? Problem { get; private set; }

    // True while the settings file could not be read and has not been replaced yet.
    [JsonIgnore] public bool FileIsUnread { get; private set; }

    public event PropertyChangedEventHandler? PropertyChanged;

    private ThemeChoice _theme;
    private ShortcutChoice _shortcut;
    private double _fontSize = NormalFont, _transparency = 45;
    private int _keepQuietSeconds = 10;
    private bool _keepSpace, _alwaysOnTop, _collapseAfterSwitch;
    private int? _stripLeft, _stripTop;
    private double? _stripWidth;
    private SavedPlace? _windowPlace;

    // Dark, light, or the same as Windows.
    public ThemeChoice Theme { get => _theme; set => Set(ref _theme, value); }
    // The keys that show or collapse the window from any program.
    public ShortcutChoice Shortcut { get => _shortcut; set => Set(ref _shortcut, value); }

    // The text size in the window and the strip, in whole steps. Everything else grows with it.
    public double FontSize { get => _fontSize; set => Set(ref _fontSize, Math.Clamp(Math.Round(value), SmallestFont, LargestFont)); }

    // From 0 (solid) to 100 (clearest glass).
    public double Transparency { get => _transparency; set => Set(ref _transparency, Math.Clamp(value, 0, 100)); }

    // Whether other windows open below the strip instead of behind it. See StripBand.cs.
    public bool KeepSpace { get => _keepSpace; set => Set(ref _keepSpace, value); }

    // Whether the strip and its band stay away until the user wants them back. Switched in the menu of the icon next to the clock.
    public bool HideStrip { get => _hideStrip; set => Set(ref _hideStrip, value); }
    private bool _hideStrip;

    // Whether the full window stays in front of other windows. The strip always does.
    public bool AlwaysOnTop { get => _alwaysOnTop; set => Set(ref _alwaysOnTop, value); }

    // How many seconds a tab stays in the list after a short sound, such as a message tone; 0 removes it at once.
    // Tabs that played for longer stay until they are closed.
    public int KeepQuietSeconds { get => _keepQuietSeconds; set => Set(ref _keepQuietSeconds, (int)Math.Clamp(value, 0, LongestKeepQuiet)); }

    // Whether the full window makes way for the strip after the user went to a tab.
    public bool CollapseAfterSwitch { get => _collapseAfterSwitch; set => Set(ref _collapseAfterSwitch, value); }

    // Whether Windows starts the app at sign-in. Kept in Windows' own startup list, not in the settings file.
    [JsonIgnore]
    public bool StartWithWindows
    {
        get => Autostart.IsOn;
        set
        {
            Autostart.Set(value);
            CheckStartWithWindows();
        }
    }

    // Makes the settings panel look again, because the user can also change this in Task Manager.
    public void CheckStartWithWindows() => PropertyChanged?.Invoke(this, new(nameof(StartWithWindows)));

    // Where the user left the strip, in screen pixels; empty until it has been shown.
    public int? StripLeft { get => _stripLeft; set => Set(ref _stripLeft, value); }
    public int? StripTop { get => _stripTop; set => Set(ref _stripTop, value); }

    // The width the user gave the strip, in WPF's units, which are pixels at 100% scaling; empty until they change it.
    public double? StripWidth { get => _stripWidth; set => Set(ref _stripWidth, value); }

    // Where the full window was when it was last moved, collapsed or hidden; empty until then.
    public SavedPlace? WindowPlace { get => _windowPlace; set => Set(ref _windowPlace, value); }

    // Loads the saved choices. Without a readable file the normal settings are used.
    public static void Load()
    {
        try
        {
            if (File.Exists(FilePath)) Current = JsonSerializer.Deserialize<Settings>(ReadPatiently(), Format) ?? new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            Current = new() { FileIsUnread = true, Problem = $"Your saved settings could not be read, so the normal ones are used. Changing any setting saves a new file. ({FilePath})" };
        }
    }

    // Reads the settings file. Another program, such as a virus scanner, may be using it for a moment, especially right
    // after signing in to Windows. So it is tried up to five times within half a second.
    private static string ReadPatiently()
    {
        for (int attempt = 1; ; attempt++)
            try { return File.ReadAllText(FilePath); }
            catch (Exception e) when (attempt < 5 && e is (IOException or UnauthorizedAccessException)) { Thread.Sleep(100); }
    }

    // WARNING: replaces the app's own settings file. The path is fixed and belongs to this app only, so no other
    // file can be hit. The new text is written next to it first, so a crash halfway cannot damage the old one.
    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(FilePath + ".new", JsonSerializer.Serialize(this, Format));
            File.Move(FilePath + ".new", FilePath, overwrite: true);
            Problem = null;
            FileIsUnread = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Problem = $"Your settings could not be saved, so they will be lost when you exit. Check that you can write to {Folder}.";
        }
    }

    // Stores a new value and tells the rest of the app, but only if it really changed.
    private void Set<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new(name));
    }
}
