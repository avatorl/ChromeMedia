// What the app knows about the tabs, and which of them belong in the list. No Windows calls and no connection to the UI.
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cr24Media.Core;

// Paused is only known for YouTube. Quiet means that nothing can be heard for another reason, or that the reason is unknown.
public enum TabState { Playing, Paused, Muted, Quiet }

// The buttons a YouTube page offers. Liked is empty if there is nothing to like, and Shuffled if the page has no
// shuffle button (only YouTube Music has one).
public sealed record MediaControls(bool Previous, bool Next, bool? Liked, bool? Shuffled = null);

// One tab as the extension reported it. QuietSinceUtc is empty while the tab plays.
// Stays is true if it played long enough to be more than a short sound, so that it is kept while it is paused.
// Channel, Player, PlayerMuted, Volume, Picture and Controls are only known for YouTube. Player is "playing", "paused" or
// "muted" (in the page's own player), PlayerMuted says that the player is muted (also while paused), Volume is the position
// of its slider (0 to 100), and Picture is a small JPEG picture written as text (Base64).
// Icon is the site's own icon, as in Chrome's tab: a small PNG picture written as text, or empty if there is none.
public sealed record TabReport(int Id, string Title, string Channel, string Site, string Player, bool Muted, bool Incognito,
    DateTime SinceUtc, DateTime? QuietSinceUtc, bool Stays, int? Volume = null, string Picture = "",
    MediaControls? Controls = null, bool PlayerMuted = false, string Icon = "");

// Everything reported by one Chrome profile. The number tells the profiles apart; Chrome doesn't give their names.
public sealed record ProfileReport(int Number, IReadOnlyList<TabReport> Tabs);

// One tab as it is shown.
public sealed record PlayingTab(int Profile, TabReport Tab, TabState State)
{
    // Tab numbers are only unique within a profile.
    public string Key => $"{Profile}/{Tab.Id}";
    // Muted in the page's own player, which is separate from Chrome's mute of the whole tab.
    public bool PlayerMuted => Tab.PlayerMuted || Tab.Player == "muted";
    // Muted in either way. Then the row's loudspeaker unmutes instead of muting.
    public bool Silenced => Tab.Muted || PlayerMuted;
    // True if the page has a player that the extension can reach, which only YouTube pages have.
    public bool HasPlayer => Tab.Player != "";
    // What the row's loudspeaker asks for. It mutes the video itself where it can, so that the page shows it, and the whole
    // tab elsewhere. Unmuting ends both kinds of mute, so that the video is heard again.
    public IReadOnlyList<string> MuteRequests => !Silenced ? [HasPlayer ? "muteplayer" : "mute"]
        : [.. Tab.Muted ? ["unmute"] : Array.Empty<string>(), .. PlayerMuted ? ["unmuteplayer"] : Array.Empty<string>()];
    // What the tab is doing, in words. "Muted site" is Chrome's own name for a muted tab, which tells it from a video that is
    // muted in its player. Chrome only reports silence; for YouTube the reason is known too.
    public string StatusText => State switch
    {
        TabState.Playing => "Playing",
        TabState.Paused => "Paused",
        TabState.Muted => "Muted site",
        _ => Tab.Player == "muted" ? "Muted in player" : "Quiet",
    };

    // The parts in the order chosen by the user: title, channel, site. Unknown parts are left out.
    public string FullName => string.Join("  ·  ", new[] { Title, Tab.Channel, Tab.Site }.Where(part => part != "").Distinct());
    public string Title => Tab.Title != "" ? Tab.Title : Tab.Site != "" ? Tab.Site : "Untitled tab";
}

// The list at one moment. NextChangeUtc is when a short sound has to disappear, if there is one.
public sealed record Snapshot(IReadOnlyList<PlayingTab> Tabs, int Profiles, DateTime? NextChangeUtc)
{
    public static readonly Snapshot Empty = new([], 0, null);

    // How many tabs are playing, paused, muted or quiet.
    public int Count(TabState state) => Tabs.Count(t => t.State == state);

    // True if there are tabs and all of them are muted, in either way. Then the "mute all" button brings the sound back instead.
    public bool AllMuted => Tabs.Count > 0 && Tabs.All(t => t.Silenced);

    // The tabs that the "mute all" button acts on: those not muted yet, or, if all are muted, those it muted before
    // ("mutedByButton"). So a tab that the user muted separately stays muted, unless there is nothing else to unmute.
    public IReadOnlyList<PlayingTab> ForMuteAll(IReadOnlySet<string> mutedByButton)
    {
        if (!AllMuted) return Tabs.Where(t => !t.Silenced).ToList();
        var before = Tabs.Where(t => mutedByButton.Contains(t.Key)).ToList();
        return before.Count > 0 ? before : Tabs;
    }

    // True if there is a YouTube tab and none of them is running. Then the "pause all" button plays again instead. Other
    // sites don't count, because the extension can't pause them.
    public bool AllPaused => Tabs.Any(t => t.HasPlayer) && Tabs.All(t => !t.HasPlayer || t.Tab.Player == "paused");

    // The tabs that the "pause all" button acts on: those still running, or, if all are paused, those it paused before
    // ("pausedByButton"). So a video that the user paused separately stays paused, unless there is nothing else to play.
    public IReadOnlyList<PlayingTab> ForPauseAll(IReadOnlySet<string> pausedByButton)
    {
        var players = Tabs.Where(t => t.HasPlayer).ToList();
        if (!AllPaused) return players.Where(t => t.Tab.Player != "paused").ToList();
        var before = players.Where(t => pausedByButton.Contains(t.Key)).ToList();
        return before.Count > 0 ? before : players;
    }

    // Combines all profiles in one list. A tab keeps its place while it plays, because the order is that of starting.
    // Paused and muted tabs stay until they are closed. Only tabs that made a short sound leave after the chosen time.
    public static Snapshot Make(IReadOnlyList<ProfileReport> profiles, DateTime nowUtc, TimeSpan keepShort)
    {
        var tabs = new List<PlayingTab>();
        DateTime? next = null;
        foreach (var profile in profiles)
            foreach (var tab in profile.Tabs)
            {
                if (tab is { QuietSinceUtc: { } quiet, Stays: false, Muted: false })
                {
                    var leaves = quiet + keepShort;
                    if (leaves <= nowUtc) continue;
                    if (next == null || leaves < next) next = leaves;
                }
                // Paused comes first, also if the tab or the player is muted too (chosen by the user).
                var state = tab is { Player: "paused", QuietSinceUtc: not null } ? TabState.Paused
                    : tab.Muted ? TabState.Muted
                    : tab.QuietSinceUtc != null ? TabState.Quiet : TabState.Playing;
                tabs.Add(new(profile.Number, tab, state));
            }
        tabs.Sort((a, b) => (a.Tab.SinceUtc, a.Profile, a.Tab.Id).CompareTo((b.Tab.SinceUtc, b.Profile, b.Tab.Id)));
        return new(tabs, profiles.Count, next);
    }
}

// Translates between the messages and the records above.
internal static class Messages
{
    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web);

    // The message as the extension writes it. Times are milliseconds since 1970.
    private sealed record TabsMessage(string? Type, List<TabMessage?>? Tabs);
    private sealed record TabMessage(int Id, string? Title, string? Channel, string? Site, string? Player, bool Muted, bool Incognito, double Since, double? QuietSince, bool Stays,
        double? Volume, string? Picture, MediaControls? Controls, bool PlayerMuted, string? Icon);
    // Value is only written for requests that need one.
    private sealed record Request(string Do, int Tab, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Value);

    // Reads a list of tabs. Returns nothing for any other message, for example from a newer extension.
    public static List<TabReport>? ReadTabs(byte[] message)
    {
        try
        {
            var read = JsonSerializer.Deserialize<TabsMessage>(message, Format);
            if (read is not { Type: "tabs", Tabs: { } tabs }) return null;
            return tabs.OfType<TabMessage>().Select(t => new TabReport(t.Id, OneLine(t.Title), OneLine(t.Channel), OneLine(t.Site), t.Player ?? "",
                t.Muted, t.Incognito, Time(t.Since), t.QuietSince is { } q ? Time(q) : null, t.Stays,
                t.Volume is { } v ? (int)Math.Clamp(v, 0, 100) : null, t.Picture ?? "", t.Controls, t.PlayerMuted, t.Icon ?? "")).ToList();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentOutOfRangeException) { return null; }
    }

    // Writes a request to the extension. It can "show", "mute" or "unmute" a tab. In a YouTube tab it can also "muteplayer" or
    // "unmuteplayer" (the page's own mute), set the "volume" to a value from 0 to 100, or press a button: "play", "pause",
    // "previous", "next", "like", "unlike", "shuffle" or "unshuffle".
    public static byte[] Write(string what, int tab, int? value = null) => JsonSerializer.SerializeToUtf8Bytes(new Request(what, tab, value), Format);

    // Turns the browser's way of writing a time into .NET's.
    private static DateTime Time(double milliseconds) => DateTime.UnixEpoch.AddMilliseconds(milliseconds);

    // A title can contain line breaks, but a row has room for one line only.
    private static string OneLine(string? text) => (text ?? "").ReplaceLineEndings(" ").Trim();
}
