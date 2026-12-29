// Checks the logic with made-up tabs, and the real relay with this program playing the part of Chrome.
// The exit code is the number of failures. The app can keep running: the tests use a channel of their own.
using System.Diagnostics;
using System.Text;
using Cr24Media.Core;

// Must come before anything else. The relays started below inherit it.
Environment.SetEnvironmentVariable("CR24MEDIA_TEST", ".test");

int failures = 0;
void Check(bool good, string what)
{
    Console.WriteLine($"{(good ? "ok    " : "FAILED")} {what}");
    if (!good) failures++;
}

// --- The list ---
var t0 = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
TabReport Tab(int id, int since, int? quiet = null, bool muted = false, bool stays = false) =>
    new(id, $"Tab {id}", "", "example.com", "", muted, false, t0.AddSeconds(since), quiet is { } q ? t0.AddSeconds(q) : null, stays);
Snapshot List(int now, int keep, params ProfileReport[] profiles) => Snapshot.Make(profiles, t0.AddSeconds(now), TimeSpan.FromSeconds(keep));

var one = List(100, 10, new ProfileReport(1, [Tab(5, 50), Tab(3, 20, quiet: 95), Tab(4, 30, quiet: 80), Tab(6, 60, muted: true)]));
Check(string.Join(",", one.Tabs.Select(t => t.Tab.Id)) == "3,5,6", "oldest first, and a tab quiet for too long is left out");
Check(one.Count(TabState.Playing) == 1 && one.Count(TabState.Muted) == 1 && one.Count(TabState.Quiet) == 1, "playing, muted and quiet are told apart");
Check(one.NextChangeUtc == t0.AddSeconds(105), "the next change is when the quiet tab leaves");
Check(List(95, 0, new ProfileReport(1, [Tab(3, 20, quiet: 95)])).Tabs.Count == 0, "0 seconds removes a quiet tab at once");
var two = List(100, 10, new ProfileReport(1, [Tab(7, 50)]), new ProfileReport(2, [Tab(7, 40)]));
Check(two.Tabs.Count == 2 && two.Tabs[0].Key == "2/7" && two.Profiles == 2, "equal tab numbers in two profiles stay separate");

var kept = List(9999, 10, new ProfileReport(1, [Tab(1, 1, quiet: 20, stays: true), Tab(2, 2, quiet: 20, muted: true), Tab(3, 3, quiet: 20)]));
Check(kept.Tabs is [{ Tab.Id: 1, State: TabState.Quiet }, { Tab.Id: 2, State: TabState.Muted }] && kept.NextChangeUtc == null, "paused and muted tabs stay, a silent muted tab is shown as muted, a short sound leaves");

// --- Paused comes first ---
var states = List(100, 10, new ProfileReport(1, [Tab(1, 1, quiet: 20, stays: true) with { Player = "paused" }, Tab(2, 2, quiet: 20, muted: true, stays: true) with { Player = "paused" },
    Tab(3, 3, quiet: 20, stays: true) with { Player = "muted" }, Tab(4, 4, muted: true) with { Player = "playing" }, Tab(5, 5) with { Player = "playing" }]));
Check(string.Join(",", states.Tabs.Select(t => t.StatusText)) == "Paused,Paused,Muted in player,Muted site,Playing", "paused comes before muted; muted in the player and muted site are told apart");

// --- The loudspeaker of a row ---
string Asks(TabReport tab) => string.Join(",", new PlayingTab(1, tab, TabState.Playing).MuteRequests);
Check(Asks(Tab(1, 1)) == "mute" && Asks(Tab(1, 1) with { Player = "playing" }) == "muteplayer", "a video is muted in its player, another tab as a whole");
Check(Asks(Tab(1, 1, muted: true)) == "unmute" && Asks(Tab(1, 1) with { Player = "paused", PlayerMuted = true }) == "unmuteplayer"
    && Asks(Tab(1, 1, muted: true) with { Player = "muted" }) == "unmute,unmuteplayer", "unmuting ends whichever mutes there are");

// --- Mute all ---
string Ids(IEnumerable<PlayingTab> tabs) => string.Join(",", tabs.Select(t => t.Tab.Id));
var mixed = List(100, 10, new ProfileReport(1, [Tab(1, 1), Tab(2, 2, muted: true), Tab(3, 3, quiet: 20, stays: true)]));
var silent = List(100, 10, new ProfileReport(1, [Tab(1, 1, muted: true), Tab(2, 2, muted: true), Tab(3, 3, quiet: 20, muted: true, stays: true)]));
Check(!mixed.AllMuted && Ids(mixed.ForMuteAll(new HashSet<string>())) == "1,3", "mute all takes the playing and paused tabs that aren't muted yet");
Check(silent.AllMuted && Ids(silent.ForMuteAll(new HashSet<string> { "1/1", "1/3" })) == "1,3", "unmuting leaves out the tab that the user muted");
Check(Ids(silent.ForMuteAll(new HashSet<string>())) == "1,2,3" && !Snapshot.Empty.AllMuted, "without a memory all are unmuted; an empty list isn't muted");
var videos = List(100, 10, new ProfileReport(1, [Tab(1, 1) with { Player = "playing" }, Tab(2, 2, quiet: 20, stays: true) with { Player = "paused" }, Tab(3, 3)]));
var stopped = List(100, 10, new ProfileReport(1, [Tab(1, 1, quiet: 20, stays: true) with { Player = "paused" }, Tab(2, 2, quiet: 20, stays: true) with { Player = "paused" }, Tab(3, 3)]));
Check(!videos.AllPaused && Ids(videos.ForPauseAll(new HashSet<string>())) == "1", "pause all takes only the running videos, not other sites");
Check(stopped.AllPaused && Ids(stopped.ForPauseAll(new HashSet<string> { "1/1" })) == "1" && Ids(stopped.ForPauseAll(new HashSet<string>())) == "1,2" && !mixed.AllPaused,
    "play brings back what was paused by the button, or else every paused video");
var inPlayer = List(100, 10, new ProfileReport(1, [Tab(1, 1) with { Player = "muted", PlayerMuted = true }, Tab(2, 2, muted: true)]));
Check(inPlayer.AllMuted && Ids(inPlayer.ForMuteAll(new HashSet<string>())) == "1,2", "a video muted in its player counts as muted");

// --- Places for the window and the strip ---
var area = new Area(0, 0, 1920, 1032);
Area[] monitors = [area, new(1920, 0, 3840, 1032)];
Check(Placement.Fit(new(2000, 100, 2800, 600), monitors) == new Area(2000, 100, 2800, 600), "a window that can be reached stays where it is");
Check(Placement.Fit(new(2000, 100, 2800, 600), [area]) == new Area(1120, 100, 1920, 600), "a window comes back into view if its monitor is gone");
Check(Placement.Fit(new(-5000, -5000, 5000, 5000), [area]) == area, "a window larger than the monitor gets the size of the monitor");
Check(Placement.Strip(700, 600, area, 5) == 700 && Placement.Strip(1800, 600, area, 5) == 1315 && Placement.Strip(-50, 600, area, 5) == 5, "the strip stays where it is wanted, or moves just far enough to be visible");

// --- Two strips on one monitor ---
Check(Placement.SideBySide((100, 400), (600, 500), area, 5) == (100, 600), "two strips with enough room keep their places");
Check(Placement.SideBySide((100, 400), (450, 500), area, 5) == (100, 505), "the right strip makes room");
Check(Placement.SideBySide((1000, 400), (1300, 600), area, 5) == (910, 1315), "at the right edge the left strip makes room");
Check(Placement.SideBySide((0, 1200), (100, 1000), area, 5) == (5, 915), "strips wider than the monitor stay on it");

// --- The messages ---
var song = Messages.ReadTabs(Encoding.UTF8.GetBytes("""{"type":"tabs","tabs":[{"id":1,"title":"Song","channel":"Band","site":"youtube.com","player":"muted","since":1,"quietSince":2,"stays":true},{"id":2,"title":"Talk","site":"example.com","since":2,"quietSince":3,"stays":true}]}"""))!;
var named = List(100, 10, new ProfileReport(1, song)).Tabs;
Check(named[0].FullName == "Song  ·  Band  ·  youtube.com" && named[1].FullName == "Talk  ·  example.com", "title, channel, site; an older extension without channels still works");
Check(named[0].StatusText == "Muted in player" && named[1].StatusText == "Quiet", "the reason for silence is shown if it is known");
Check(silent.Tabs[2].StatusText == "Muted site" && one.Tabs[1].StatusText == "Playing", "a muted tab is labelled as a muted site");
byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);
var read = Messages.ReadTabs(Bytes("""{"type":"tabs","tabs":[{"id":9,"title":"Song 🎵\nlive","site":"example.com","muted":true,"incognito":false,"since":1000,"quietSince":null,"extra":1}]}"""));
Check(read is [{ Id: 9, Title: "Song 🎵 live", Muted: true, QuietSinceUtc: null }], "a list of tabs is read, unknown fields are ignored");
foreach (var bad in new[] { "", "{", "null", "[]", """{"type":"other"}""", """{"type":"tabs"}""", """{"type":"tabs","tabs":[{"id":"x"}]}""", """{"type":"tabs","tabs":[{"id":1,"title":"\ud83d"}]}""", """{"type":"tabs","tabs":[null]}""" })
    try { Messages.ReadTabs(Bytes(bad)); Check(true, $"no crash with: {bad}"); }
    catch (Exception e) { Check(false, $"crash with: {bad} ({e.GetType().Name})"); }

var video = Messages.ReadTabs(Bytes("""{"type":"tabs","tabs":[{"id":1,"since":1,"volume":45,"picture":"AAAA"},{"id":2,"since":1,"volume":null},{"id":3,"since":1,"volume":900}]}"""));
Check(video is [{ Volume: 45, Picture: "AAAA" }, { Volume: null, Picture: "" }, { Volume: 100 }], "volume and picture are read, also when they are missing or impossible");
Check(Encoding.UTF8.GetString(Messages.Write("volume", 7, 30)) == """{"do":"volume","tab":7,"value":30}""", "a request for a volume contains the value");
var icons = Messages.ReadTabs(Bytes("""{"type":"tabs","tabs":[{"id":1,"since":1,"icon":"AAAA"},{"id":2,"since":1,"icon":null},{"id":3,"since":1}]}"""));
Check(icons is [{ Icon: "AAAA" }, { Icon: "" }, { Icon: "" }], "the icon of a site is read, also when an older extension sends none");
var buttons = Messages.ReadTabs(Bytes("""{"type":"tabs","tabs":[{"id":1,"since":1,"controls":{"previous":false,"next":true,"liked":null,"shuffled":true}},{"id":2,"since":1,"controls":null},{"id":3,"since":1}]}"""));
Check(buttons is [{ Controls: { Previous: false, Next: true, Liked: null, Shuffled: true } }, { Controls: null }, { Controls: null }], "the buttons of a YouTube player are read, also when there are none");

// --- The real relay, started the way Chrome does it ---
Process StartRelay() => Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "Cr24MediaRelay.exe"), "chrome-extension://test/")
    { RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false })!;
byte[] TabsMessage(int id) => Bytes($$"""{"type":"tabs","tabs":[{"id":{{id}},"title":"T","site":"s","muted":false,"incognito":false,"since":1,"quietSince":null}]}""");
// Waits until something is true, for at most a few seconds.
async Task<bool> Soon(Func<bool> condition, int seconds = 6)
{
    var watch = Stopwatch.StartNew();
    while (watch.Elapsed.TotalSeconds < seconds) { if (condition()) return true; await Task.Delay(20); }
    return condition();
}

using var relay = StartRelay();
var toRelay = relay.StandardInput.BaseStream;
var fromRelay = relay.StandardOutput.BaseStream;
// The list is sent before the app exists. The relay must remember it.
await Frames.WriteAsync(toRelay, TabsMessage(11));
await Task.Delay(500);

var bridge = new Bridge();
bridge.Start();
Check(await Soon(() => bridge.Profiles is [{ Tabs: [{ Id: 11 }] }]), "an app that starts later gets the newest list");
await Frames.WriteAsync(toRelay, TabsMessage(12));
Check(await Soon(() => bridge.Profiles is [{ Tabs: [{ Id: 12 }] }]), "a change arrives");
Check(await bridge.AskAsync(1, "mute", 12), "a request can be sent");
var request = await Frames.ReadAsync(fromRelay).WaitAsync(TimeSpan.FromSeconds(5));
Check(Encoding.UTF8.GetString(request!) == """{"do":"mute","tab":12}""", "the request arrives in Chrome");
Check(!await bridge.AskAsync(2, "mute", 12), "a request to an unknown profile is refused");

using (var second = StartRelay())
{
    await Frames.WriteAsync(second.StandardInput.BaseStream, TabsMessage(21));
    Check(await Soon(() => bridge.Profiles is [_, { Number: 2, Tabs: [{ Id: 21 }] }]), "a second profile gets its own number");
    second.StandardInput.Close();
    Check(second.WaitForExit(3000) && await Soon(() => bridge.Profiles.Count == 1), "a relay ends when Chrome closes the connection, and its tabs disappear");
}

bridge.Dispose();
await Frames.WriteAsync(toRelay, TabsMessage(13));
await Task.Delay(300);
bridge = new Bridge();
bridge.Start();
Check(await Soon(() => bridge.Profiles is [{ Tabs: [{ Id: 13 }] }]), "after a restart of the app the connection returns by itself");

// Without the app, a waiting relay should cost next to nothing.
bridge.Dispose();
await Task.Delay(2000);
relay.Refresh();
var before = relay.TotalProcessorTime;
await Task.Delay(5000);
relay.Refresh();
Console.WriteLine($"       waiting relay: {(relay.TotalProcessorTime - before).TotalMilliseconds} ms of processor time in 5 s, {relay.PrivateMemorySize64 / 1048576.0:0.0} MB private memory");
relay.StandardInput.Close();
Check(relay.WaitForExit(3000), "the relay ends while it waits for the app");

Console.WriteLine(failures == 0 ? "All good." : $"{failures} failed.");
return failures;
