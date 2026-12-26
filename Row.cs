// One line in the window's list: a tab that plays sound, is muted, or has gone quiet.
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using ChromeMedia.Core;

namespace ChromeMedia;

public sealed class Row(string key) : INotifyPropertyChanged
{
    // Identifies the row between updates, so it changes in place instead of flickering.
    public string Key { get; } = key;
    public PlayingTab Tab { get; private set; } = null!;

    // The texts of the row, its tooltip, and what a screen reader says.
    public string Title { get; private set; } = "";
    public string Detail { get; private set; } = "";
    public string Status { get; private set; } = "";
    public string Tip { get; private set; } = "";
    public string Spoken => $"{Title}, {Status}, {Detail}";

    // A sign for the kind of site, from Windows' own icon font: a music note for YouTube Music, a TV for YouTube and a
    // globe for everything else. The site's name comes from the extension, without "www.".
    public string SiteIcon => Tab.Tab.Site switch
    {
        "music.youtube.com" => "\uEC4F",
        "youtube.com" or "m.youtube.com" => "\uE7F4",
        _ => "\uE774",
    };

    // The key that goes to this tab ("1" to "9", then "0"), or nothing for later ones.
    public string Number { get; private set; } = "";
    public Visibility NumberVisibility => Number == "" ? Visibility.Collapsed : Visibility.Visible;

    // The colour of the triangle and of the status text.
    public Brush Dot { get; private set; } = Brushes.Transparent;
    public Brush Ink { get; private set; } = Brushes.Transparent;

    // A crossed-out loudspeaker or a loudspeaker, from Windows' own icon font.
    public string MuteIcon => Tab.Tab.Muted ? "\uE74F" : "\uE767";
    public string MuteTip => Tab.Tab.Muted ? "Unmute this tab (M)" : "Mute this tab (M)";

    // What is on the screen now, to notice whether anything changed.
    private (PlayingTab, string, bool, Brush) _shown;

    public event PropertyChangedEventHandler? PropertyChanged;

    // Fills the row. The profile number is only worth showing if there are several profiles.
    // It is redrawn only if something visible differs from last time. An empty name means that every value may have changed.
    public void Show(PlayingTab tab, string number, bool showProfile)
    {
        var tone = tab.State switch { TabState.Playing => Tone.Playing, TabState.Muted => Tone.Muted, _ => Tone.Quiet };
        var now = (tab, number, showProfile, Theme.Dot(tone));
        if (now.Equals(_shown)) return;
        _shown = now;

        Tab = tab;
        Number = number;
        Title = tab.Title;
        Status = tab.StatusText;
        (Dot, Ink) = (Theme.Dot(tone), Theme.Ink(tone));
        Detail = string.Join("  ·  ", new[]
        {
            tab.Tab.Channel,
            tab.Tab.Site,
            tab.Tab.Incognito ? "Incognito" : "",
            showProfile ? $"Chrome profile {tab.Profile}" : "",
        }.Where(part => part != ""));
        Tip = $"{Title}\n{Detail}\nClick to go to this tab" + (number != "" ? $" (or press {number})" : "");
        PropertyChanged?.Invoke(this, new(string.Empty));
    }
}
