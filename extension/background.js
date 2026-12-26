// The whole extension: tells the ChromeMedia app which tabs are playing sound, and does what the app asks
// (go to a tab, mute it, unmute it). It talks only to the small relay program on this PC, never to the internet.

// The name under which the app registers its relay program with Chrome.
const RELAY = "chromemedia.relay";
// A tab that played for at least this long is music, a video or a call, and is reported until it is closed.
// Anything shorter, such as a message tone, is reported for one more minute; the app decides how much of that it shows.
const LONG_SOUND_MS = 5_000;
const KEEP_SHORT_MS = 60_000;
// The shortest time between two attempts to reach the relay, so that a missing app doesn't cause constant work.
const RETRY_MS = 5_000;

let port = null;        // the open connection, if there is one
let lastAttempt = 0;    // when the last connection was tried
let lastSent = "";      // the last list sent, so that the same list isn't sent twice
let reportWaiting = false;
// Every tab heard: its number -> when it was first heard, when it last started, how long it has played before that,
// when it went quiet (null while it plays), and its site.
const heard = new Map();
// What youtube.js reported about YouTube tabs: tab number -> channel, and whether the player is paused or muted.
const players = new Map();
// The pages in which youtube.js may run, as in manifest.json.
const YOUTUBE = ["https://www.youtube.com/*", "https://music.youtube.com/*"];

// Asks Chrome to start the relay and keeps the connection open. An open connection also keeps this script alive.
function connect() {
  if (port || Date.now() - lastAttempt < RETRY_MS) return;
  lastAttempt = Date.now();
  const mine = chrome.runtime.connectNative(RELAY);
  port = mine;
  lastSent = "";
  mine.onMessage.addListener(obey);
  mine.onDisconnect.addListener(() => {
    // Reading the error tells Chrome that it was noticed. The usual reason is that the app was never started on this PC.
    void chrome.runtime.lastError;
    if (port === mine) port = null;
    // A connection that had worked is tried once more. One that failed at once is not: then the next change in any tab
    // tries again (see the end of this file), so nothing runs in the background without need.
    if (Date.now() - lastAttempt > 2 * RETRY_MS) setTimeout(connect, RETRY_MS);
  });
  report();
}

// Sends the current list shortly. Chrome often reports several changes at once; they are combined into one list.
function report() {
  if (reportWaiting) return;
  reportWaiting = true;
  setTimeout(async () => {
    reportWaiting = false;
    try { send(await listTabs()); }
    catch (error) { console.warn("The list of tabs could not be sent. The next change tries again.", error); }
  }, 50);
}

// Makes the list: every tab that plays, and those that played before and are paused, muted or finished.
async function listTabs() {
  const now = Date.now();
  const all = await chrome.tabs.query({});
  const open = new Set(all.map(tab => tab.id));
  for (const map of [heard, players]) for (const id of map.keys()) if (!open.has(id)) map.delete(id);

  const list = [];
  for (const tab of all) {
    let times = heard.get(tab.id);
    const site = siteOf(tab.url), muted = tab.mutedInfo?.muted ?? false;
    if (tab.audible) {
      if (!times) heard.set(tab.id, times = { since: now, started: now, played: 0, quietSince: null });
      if (times.quietSince !== null) times.started = now;
      times.quietSince = null;
      times.site = site;
    } else {
      if (!times) continue;
      if (times.quietSince === null) {
        times.quietSince = now;
        times.played += now - times.started;
      }
      // A muted tab always stays, so that it can be unmuted. Others leave after a short sound, or once the user has
      // gone to another site in the same tab.
      const over = times.played < LONG_SOUND_MS && now - times.quietSince > KEEP_SHORT_MS;
      if (!muted && (over || times.site !== site)) { heard.delete(tab.id); continue; }
    }
    list.push({
      id: tab.id,
      // toWellFormed repairs a title that was cut in the middle of an emoji, which the app could not read.
      title: titleOf(tab.title ?? "", site).toWellFormed(),
      site,
      // Only while the tab is still on YouTube; the notes may be older than the page.
      channel: isYouTube(site) ? (players.get(tab.id)?.channel ?? "").toWellFormed() : "",
      player: isYouTube(site) ? players.get(tab.id)?.player ?? "" : "",
      muted,
      incognito: tab.incognito,
      since: times.since,
      quietSince: times.quietSince,
      stays: times.played >= LONG_SOUND_MS,
    });
  }
  return list;
}

// Whether a site is one of the two that youtube.js reports about.
const isYouTube = site => site === "youtube.com" || site === "music.youtube.com";

// YouTube puts its own name behind each title and the number of notifications before it. The app shows the site anyway.
function titleOf(title, site) {
  return isYouTube(site) ? title.replace(/^\(\d+\+?\) /, "").replace(/ [-|] YouTube( Music)?$/, "") : title;
}

// Only the name of the site leaves the browser, not the full address of the page.
function siteOf(address) {
  try { return new URL(address).hostname.replace(/^www\./, ""); }
  catch { return ""; }
}

// Passes the list to the relay, unless it is the same as last time.
function send(tabs) {
  const text = JSON.stringify(tabs);
  if (!port || text === lastSent) return;
  port.postMessage({ type: "tabs", tabs });
  lastSent = text;
}

// Does what the user clicked in the app.
async function obey(message) {
  try {
    switch (message.do) {
      case "show": {
        // First the right tab within its window, then that window in front of the others.
        const tab = await chrome.tabs.update(message.tab, { active: true });
        await chrome.windows.update(tab.windowId, { focused: true });
        break;
      }
      case "mute": await chrome.tabs.update(message.tab, { muted: true }); break;
      case "unmute": await chrome.tabs.update(message.tab, { muted: false }); break;
    }
  } catch {
    // The tab was closed a moment ago. A fresh list removes it from the app too.
    report();
  }
}

// News from youtube.js.
chrome.runtime.onMessage.addListener((message, sender) => {
  if (message.type !== "player" || !sender.tab) return;
  players.set(sender.tab.id, { channel: message.channel, player: message.player });
  if (heard.has(sender.tab.id)) report();
});

// Chrome starts youtube.js only in pages loaded from now on. So when this script starts, it asks the YouTube tabs that are
// already open, and starts youtube.js in those that don't answer.
async function askYouTubeTabs() {
  for (const tab of await chrome.tabs.query({ url: YOUTUBE })) {
    // A sleeping tab makes no sound, and waking it would cost memory.
    if (tab.discarded) continue;
    chrome.tabs.sendMessage(tab.id, { type: "tell" })
      .catch(() => chrome.scripting.executeScript({ target: { tabId: tab.id }, files: ["youtube.js"] }))
      // A page that shows an error can't be read. Then the channel is just missing.
      .catch(() => {});
  }
}

// Changes in tabs. Titles matter only for tabs in the list; other pages change theirs all the time.
chrome.tabs.onUpdated.addListener((id, change) => {
  connect();
  if ("audible" in change || "mutedInfo" in change || (heard.has(id) && ("title" in change || "url" in change))) report();
});
// A closed tab leaves the list at once.
chrome.tabs.onRemoved.addListener(id => { if (heard.has(id)) report(); });
// Chrome sometimes swaps a tab for a prepared one with another number.
chrome.tabs.onReplaced.addListener(report);

// These wake this script if it was put to sleep because the app was missing, and try to connect again.
chrome.tabs.onActivated.addListener(connect);
chrome.runtime.onStartup.addListener(connect);
chrome.runtime.onInstalled.addListener(connect);
connect();
askYouTubeTabs();
