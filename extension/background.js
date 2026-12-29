// The main part of the extension: tells the Cr24 Media app which tabs are playing sound, and does what the app asks. It goes
// to a tab, mutes and unmutes it, and in YouTube tabs it mutes or unmutes the player itself, changes the volume, plays, pauses,
// skips, shuffles or likes, with the help of youtube.js. It talks to the small relay program on this PC.
// Its button in Chrome's toolbar shows whether the page in front has played sound.
// Its only requests to the internet fetch the cover pictures of YouTube tabs from Google's picture servers. The icons of the
// sites come from Chrome's own store on this PC.

// The name under which the app registers its relay program with Chrome.
const RELAY = "cr24media.relay";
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
// What is known about YouTube tabs: tab number -> channel, address of the cover picture, whether the player is paused or
// muted, which buttons the page has, and the position of its volume slider (0 to 100, or null if unknown).
const players = new Map();
// The cover pictures of the tabs in the list: address -> the small picture as text, or "" while it is missing.
const pictures = new Map();
// The height of the pictures sent to the app. More than twice the size on a normal screen, so they are sharp on fine ones too.
const PICTURE_HEIGHT = 144;
// The icons of the sites in the list, as in Chrome's tabs: site -> the icon as text, or "" while it is being read.
const icons = new Map();
// The width and height of the icons sent to the app. Twice the normal size, so they are sharp on fine screens too.
const ICON_SIZE = 32;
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

  const list = [], used = new Set(), sites = new Map();
  for (const tab of all) {
    let times = heard.get(tab.id);
    const site = siteOf(tab.url), muted = tab.mutedInfo?.muted ?? false;
    if (tab.audible) {
      if (!times) heard.set(tab.id, times = { since: now, started: now, played: 0, quietSince: null });
      if (times.quietSince !== null) times.started = now;
      times.quietSince = null;
      times.site = site;
    } else {
      // Chrome never reports a video that was muted in its player from the start, but youtube.js knows about it. It is
      // listed as if it had played before, so it also stays while it is paused.
      if (!times && playsMuted(tab, site)) heard.set(tab.id, times = { since: now, started: now, played: LONG_SOUND_MS, quietSince: now, site });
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
    // Notes about the player count only while the tab is still on YouTube; they may be older than the page.
    const notes = isYouTube(site) ? players.get(tab.id) : undefined;
    // No picture for incognito tabs: it would be fetched by the normal profile and could stay in its store of web files.
    const cover = tab.incognito ? "" : notes?.picture ?? "";
    if (cover) used.add(cover);
    // Chrome names an icon once it has loaded it. While a page is loading there is none, but the site's icon is still known.
    if (!sites.get(site)) sites.set(site, tab.favIconUrl ? tab.url : "");
    list.push({
      id: tab.id,
      // toWellFormed repairs a title that was cut in the middle of an emoji, which the app could not read.
      title: titleOf(tab.title ?? "", site).toWellFormed(),
      site,
      channel: (notes?.channel ?? "").toWellFormed(),
      player: notes?.player ?? "",
      playerMuted: notes?.playerMuted ?? false,
      volume: notes?.volume ?? null,
      controls: notes?.controls ?? null,
      picture: pictures.get(cover) ?? "",
      icon: icons.get(site) ?? "",
      muted,
      incognito: tab.incognito,
      since: times.since,
      quietSince: times.quietSince,
      stays: times.played >= LONG_SOUND_MS,
    });
  }
  // Forget the pictures of tabs that have left, and fetch the ones still missing. The list doesn't wait for them.
  for (const address of pictures.keys()) if (!used.has(address)) pictures.delete(address);
  for (const address of used) if (!pictures.has(address)) fetchPicture(address);
  // The same for the icons of the sites.
  for (const site of icons.keys()) if (!sites.has(site)) icons.delete(site);
  for (const [site, page] of sites) if (page && !icons.has(site)) readIcon(site, page);
  return list;
}

// Reads the icon of a site, the one Chrome shows in the tab, and reports the list again. One icon is kept for each site, so
// a page that keeps changing its icon, for example to count messages, causes no work.
async function readIcon(site, page) {
  // Noted at once, so that the same icon isn't read twice at the same time.
  icons.set(site, "");
  try {
    // For a page without an icon Chrome answers with a plain globe. The answer for a page that can't exist shows what that
    // globe looks like now, and then the app shows a sign of its own instead.
    const [icon, globe] = await Promise.all([storedIcon(page), storedIcon("https://no-such-site.invalid/")]);
    if (icon !== globe && icons.has(site)) {
      icons.set(site, icon);
      report();
      return;
    }
  } catch (error) { console.warn("The icon of a site could not be read. The app shows a sign of its own instead.", error); }
  // Forgotten again, so that the next change in the list makes another attempt.
  icons.delete(site);
}

// Asks Chrome for the icon that it has stored for a page. This is a file inside Chrome, so nothing goes over the internet.
// Returns the picture (PNG) as text, one to three thousand characters.
async function storedIcon(page) {
  const reply = await fetch(chrome.runtime.getURL(`/_favicon/?pageUrl=${encodeURIComponent(page)}&size=${ICON_SIZE}`));
  if (!reply.ok) throw new Error(`Chrome answered with ${reply.status}.`);
  return btoa(String.fromCharCode(...new Uint8Array(await reply.arrayBuffer())));
}

// Fetches a cover picture, makes it small and reports the list again. If that fails, the app keeps showing an icon.
async function fetchPicture(address) {
  // Noted at once, so that the same picture isn't requested again in the meantime, or over and over if it is missing.
  pictures.set(address, "");
  try {
    // The address comes from a web page, so only Google's picture servers are accepted (the same ones as in manifest.json).
    const { protocol, hostname } = new URL(address);
    if (protocol !== "https:" || !(hostname === "i.ytimg.com" || hostname.endsWith(".googleusercontent.com"))) return;
    // WARNING: this goes over the internet, so Google sees that the picture was requested. It carries no cookies and no
    // address of a page, and the browser's own copy is used if there is one.
    const reply = await fetch(address, { credentials: "omit", referrerPolicy: "no-referrer", cache: "force-cache" });
    if (!reply.ok) return;
    const full = await createImageBitmap(await reply.blob());
    // YouTube puts black bars above and below some video pictures to make them 4:3. Cut those off.
    const bars = hostname === "i.ytimg.com" && Math.abs(full.width / full.height - 4 / 3) < 0.02;
    const height = bars ? full.width * 9 / 16 : full.height;
    const canvas = new OffscreenCanvas(Math.max(1, Math.round(PICTURE_HEIGHT * full.width / height)), PICTURE_HEIGHT);
    const pen = canvas.getContext("2d");
    pen.imageSmoothingQuality = "high";
    pen.drawImage(full, 0, (full.height - height) / 2, full.width, height, 0, 0, canvas.width, canvas.height);
    full.close();
    // Messages to the app are text, so the picture is written as text too (Base64), a few thousand characters.
    const bytes = new Uint8Array(await (await canvas.convertToBlob({ type: "image/jpeg", quality: 0.85 })).arrayBuffer());
    // The tab may have moved on to the next video in the meantime.
    if (!pictures.has(address)) return;
    pictures.set(address, btoa(String.fromCharCode(...bytes)));
    report();
  } catch (error) { console.warn("A cover picture could not be fetched. The app shows an icon instead.", error); }
}

// Runs inside a YouTube page, as part of the page, because only there YouTube's own player controls can be reached. They
// are not officially documented for this use. With a number it first moves the player's volume slider there (0 to 100). With
// "mute" it mutes the player so that its own loudspeaker shows it. With "unmute" it ends that mute, and turns the volume up
// to a quarter if it was at zero.
// Returns the slider's position, or null if the page has no such player; the app then shows no slider.
async function playerVolume(wanted) {
  const all = [...document.querySelectorAll(".html5-video-player")].filter(p => typeof p.getVolume === "function");
  const player = all.find(p => p.querySelector("video")?.paused === false) ?? all.find(p => p.id === "movie_player") ?? all[0];
  if (!player) return null;
  // YouTube Music has a slider of its own, which doesn't follow the player and turns low positions into even lower volumes.
  // So there the slider itself is moved and read, and the app shows the same position as the page.
  const slider = document.querySelector("ytmusic-player-bar #volume-slider");
  // YouTube Music's loudspeaker doesn't follow the player, so there the page's own button is pressed. It shows as muted
  // exactly when the slider is at zero.
  const button = document.querySelector("ytmusic-player-bar .volume");
  const atZero = () => Number(slider?.value ?? player.getVolume()) === 0;
  if (wanted === "mute") {
    if (!button) player.mute();
    else if (!atZero()) button.click();
    wanted = null;
  }
  if (wanted === "unmute") {
    wanted = null;
    if (button && atZero()) {
      button.click();
      // The page moves its slider back a moment later.
      await new Promise(done => setTimeout(done, 200));
    }
    if (player.isMuted()) player.unMute();
    if (atZero()) wanted = 25;
  }
  if (wanted !== null) {
    if (slider) {
      slider.value = wanted;
      slider.dispatchEvent(new CustomEvent("change", { bubbles: true }));
    } else player.setVolume(wanted);
    // Like YouTube's own slider: turning up the volume also ends the player's own mute.
    if (wanted > 0 && player.isMuted()) player.unMute();
  }
  return Math.round(slider?.value ?? player.getVolume());
}

// Reads or changes the volume of a YouTube tab and reports the result.
async function volumeOf(tabId, wanted = null) {
  const [answer] = await chrome.scripting.executeScript({ target: { tabId }, world: "MAIN", func: playerVolume, args: [wanted] });
  const notes = players.get(tabId);
  if (!notes || notes.volume === answer.result) return;
  notes.volume = answer.result;
  if (heard.has(tabId)) report();
}

// Whether a tab shows a YouTube video or song that is playing, but is muted in YouTube's own player. Only pages with a video
// count, not the start page or a list of videos.
function playsMuted(tab, site) {
  if (!isYouTube(site) || players.get(tab.id)?.player !== "muted") return false;
  return site === "music.youtube.com" || /^\/(watch|shorts|live)\b/.test(new URL(tab.url).pathname);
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
      case "muteplayer": await volumeOf(message.tab, "mute"); break;
      case "unmuteplayer": await volumeOf(message.tab, "unmute"); break;
      case "volume": await volumeOf(message.tab, Math.min(100, Math.max(0, Math.round(message.value)))); break;
      // These are buttons of the YouTube page, so youtube.js does them.
      case "play": case "pause": case "previous": case "next": case "like": case "unlike": case "shuffle": case "unshuffle":
        await chrome.tabs.sendMessage(message.tab, { type: "do", what: message.do });
        break;
    }
  } catch {
    // The tab was closed a moment ago. A fresh list removes it from the app too.
    report();
  }
}

// News from youtube.js.
chrome.runtime.onMessage.addListener((message, sender) => {
  if (message.type !== "player" || !sender.tab) return;
  const id = sender.tab.id;
  const { channel, player, playerMuted, picture, controls } = message;
  // The volume is read separately below. Until then the last known one stays.
  players.set(id, { channel, player, playerMuted, picture, controls, volume: players.get(id)?.volume ?? null });
  if (heard.has(id) || player === "muted") report();
  // The page may be closing or showing an error. Then the volume just stays unknown.
  volumeOf(id).catch(() => {});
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

// Turns the button in Chrome's toolbar green for one tab, because its page has played sound. It stays green when the sound is
// paused or muted. Chrome itself makes it grey again, as set in manifest.json, when the tab goes to another page.
async function turnGreen(tabId) {
  try {
    await chrome.action.setIcon({ tabId, path: { 128: "icon.png" } });
    await chrome.action.setTitle({ tabId, title: "Cr24 Media: this page has played sound" });
  } catch { /* The tab was closed a moment ago, so it needs no button any more. */ }
}

// Decides at a change in a tab whether its button turns green.
function watchSound(id, change, tab) {
  if (change.audible) turnGreen(id);
  // A page that plays right after another one brings no news of a new sound, because Chrome keeps calling a tab audible for
  // about two seconds after the sound has ended. So look again after three seconds: what is heard then is the new page.
  else if ("status" in change && tab.audible) setTimeout(async () => {
    const now = await chrome.tabs.get(id).catch(() => null);
    if (now?.audible) turnGreen(id);
  }, 3_000);
}

// Changes in tabs. Titles and icons matter only for tabs in the list; other pages change theirs all the time. An icon matters
// only while the site has none yet.
chrome.tabs.onUpdated.addListener((id, change, tab) => {
  connect();
  watchSound(id, change, tab);
  const sound = "audible" in change || "mutedInfo" in change;
  const missingIcon = "favIconUrl" in change && !icons.get(siteOf(tab.url));
  if (sound || (heard.has(id) && ("title" in change || "url" in change || missingIcon))) report();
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
// Tabs that were already playing when this script started.
chrome.tabs.query({ audible: true }).then(tabs => tabs.forEach(tab => turnGreen(tab.id)));
