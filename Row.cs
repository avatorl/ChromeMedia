// One line in the window's list: a tab that plays sound, is muted, or has gone quiet.
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Cr24Media.Core;

namespace Cr24Media;

public sealed class Row(string key) : INotifyPropertyChanged
{
    // Identifies the row between updates, so it changes in place instead of flickering.
    public string Key { get; } = key;
    public PlayingTab Tab { get; private set; } = null!;

    // The texts of the row, and what a screen reader says.
    public string Title { get; private set; } = "";
    public string Detail { get; private set; } = "";
    public string Status { get; private set; } = "";
    public string Spoken => $"{Title}, {Status}, {Detail}";

    // The site's own icon, as in Chrome's tab, which stands before the title, and the cover picture of a YouTube tab. Both
    // are empty if there is none. The texts are what they were made from, to notice a new one.
    public ImageSource? Icon { get; private set; }
    public Brush? Picture { get; private set; }
    private string _iconText = "", _pictureText = "";

    // A sign for the kind of site, from Windows' own icon font: a music note for YouTube Music, a TV for YouTube and a
    // globe for everything else. It stands in for a missing icon and for a missing cover picture. The site's name comes from
    // the extension, without "www.".
    public string Sign => Tab.Tab.Site switch
    {
        "music.youtube.com" => "\uEC4F",
        "youtube.com" or "m.youtube.com" => "\uE7F4",
        _ => "\uE774",
    };
    public Visibility SignForIcon => Icon == null ? Visibility.Visible : Visibility.Collapsed;
    public Visibility SignForPicture => Picture == null ? Visibility.Visible : Visibility.Collapsed;

    // For this long after the user moved the slider, it stays where they put it. Reports from Chrome arrive a little late
    // and would otherwise pull it back while it is being dragged.
    public const int OwnVolumeMs = 1000;
    private long _ownVolumeUntil;
    private int _volume;

    // The volume slider, from 0 to 100. Only YouTube players have one. Setting it means that the user moved it.
    public bool HasVolume => Tab.Tab.Volume != null;
    public Visibility VolumeVisibility => Shown(HasVolume);
    public string VolumeTip => $"Volume: {_volume}%";
    public double Volume
    {
        get => _volume;
        set
        {
            int chosen = (int)Math.Round(value);
            if (chosen == _volume) return;
            _volume = chosen;
            // What is on the screen no longer matches the last report, so the next one must be shown even if it is the same.
            _shown = default;
            _ownVolumeUntil = Environment.TickCount64 + OwnVolumeMs;
            PropertyChanged?.Invoke(this, new(nameof(VolumeTip)));
            ((App)Application.Current).SetVolume(Tab, chosen);
        }
    }

    // The buttons for a YouTube player. A button the page doesn't have keeps its place but can't be seen, so that the others
    // don't move. Play and pause share a button, and so do like and unlike, and shuffle on and off.
    public bool HasControls => Tab.Tab.Controls != null;
    public Visibility ShuffleVisibility => Shown(Tab.Tab.Controls?.Shuffled != null);
    public Visibility PreviousVisibility => Shown(Tab.Tab.Controls?.Previous == true);
    public Visibility NextVisibility => Shown(Tab.Tab.Controls?.Next == true);
    public Visibility LikeVisibility => Shown(Tab.Tab.Controls?.Liked != null);

    // Whether shuffle is on, the video is paused and the user likes it, and what the three buttons for that show and say.
    public bool Shuffled => Tab.Tab.Controls?.Shuffled == true;
    public string ShuffleTip => Shuffled ? "Shuffle is on. Click to switch it off" : "Shuffle";
    public bool Paused => Tab.Tab.Player == "paused";
    public string PlayIcon => Paused ? "\uE768" : "\uE769";
    public string PlayTip => Paused ? "Play" : "Pause";
    public bool Liked => Tab.Tab.Controls?.Liked == true;
    public string LikeTip => Liked ? "You like this. Click to remove your like" : "Like";

    // The key that goes to this tab ("1" to "9", then "0"), or nothing for later ones.
    public string Number { get; private set; } = "";
    public Visibility NumberVisibility => Number == "" ? Visibility.Collapsed : Visibility.Visible;

    // A paused tab has a pause icon instead of the triangle.
    public Visibility PauseVisibility => Tab.State == TabState.Paused ? Visibility.Visible : Visibility.Collapsed;
    public Visibility TriangleVisibility => Tab.State == TabState.Paused ? Visibility.Collapsed : Visibility.Visible;

    // The colour of the triangle or pause icon, and of the status text.
    public Brush Dot { get; private set; } = Brushes.Transparent;
    public Brush Ink { get; private set; } = Brushes.Transparent;

    // The row's loudspeaker, crossed out while the tab or video is muted, and what it says when the mouse is on it.
    public string MuteIcon => Tab.Silenced ? "\uE74F" : "\uE767";
    public string MuteTip => (Tab.Silenced, Tab.HasPlayer) switch
    {
        (false, true) => "Mute this video (M)",
        (false, false) => "Mute this tab (M)",
        (true, true) => "Unmute this video (M)",
        (true, false) => "Unmute this tab (M)",
    };

    // What is on the screen now, to notice whether anything changed.
    private (PlayingTab, string, bool, Brush, int) _shown;

    public event PropertyChangedEventHandler? PropertyChanged;

    // Fills the row. The profile number is only worth showing if there are several profiles.
    // It is redrawn only if something visible differs from last time. An empty name means that every value may have changed.
    public void Show(PlayingTab tab, string number, bool showProfile)
    {
        var tone = tab.State switch { TabState.Playing => Tone.Playing, TabState.Muted => Tone.Muted, _ => Tone.Quiet };
        if (Environment.TickCount64 >= _ownVolumeUntil) _volume = tab.Tab.Volume ?? 0;
        var now = (tab, number, showProfile, Theme.Dot(tone), _volume);
        if (now.Equals(_shown)) return;
        _shown = now;

        Tab = tab;
        Number = number;
        Title = tab.Title;
        // Reading a picture takes a moment, so it is only done for a new one.
        if (tab.Tab.Picture != _pictureText) Picture = Cover(ReadPicture(_pictureText = tab.Tab.Picture));
        if (tab.Tab.Icon != _iconText) Icon = ReadPicture(_iconText = tab.Tab.Icon);
        Status = tab.StatusText;
        (Dot, Ink) = (Theme.Dot(tone), Theme.Ink(tone));
        Detail = string.Join("  ·  ", new[]
        {
            tab.Tab.Channel,
            tab.Tab.Site,
            tab.Tab.Incognito ? "Incognito" : "",
            showProfile ? $"Chrome profile {tab.Profile}" : "",
        }.Where(part => part != ""));
        PropertyChanged?.Invoke(this, new(string.Empty));
    }

    // Hides something without giving up its place.
    private static Visibility Shown(bool there) => there ? Visibility.Visible : Visibility.Hidden;

    // Turns the text from the extension back into a picture. A damaged one counts as missing.
    private static BitmapImage? ReadPicture(string text)
    {
        if (text == "") return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            // Read everything now, so that the data can be released.
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = new MemoryStream(Convert.FromBase64String(text));
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is FormatException or NotSupportedException or IOException or ArgumentException or InvalidOperationException
            or System.Runtime.InteropServices.COMException) { return null; }
    }

    // Prepares a cover picture for its wide place with round corners. A square album cover stands complete in the middle.
    private static ImageBrush? Cover(BitmapImage? image)
    {
        if (image == null) return null;
        var brush = new ImageBrush(image) { Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
        brush.Freeze();
        return brush;
    }
}
