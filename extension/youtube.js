// Runs only in YouTube and YouTube Music pages. Reads the name of the channel or artist, the address of the cover picture,
// and whether the player is paused or muted, and tells background.js. It changes nothing on the page and sends nothing over
// the internet itself; background.js fetches the picture.
(() => {
  let last = "";        // what was reported last, so that nothing is sent twice
  let timers = [];

  // The player that matters: one that can be heard, otherwise one that plays, otherwise the page's main one. A page can hold
  // several. The small previews that play without sound when the mouse is on a video don't count.
  function player() {
    const all = [...document.querySelectorAll("video")].filter(v => v.currentSrc && !v.closest("#inline-preview-player, ytd-video-preview"));
    return all.find(v => !v.paused && !v.muted && v.volume > 0)
      ?? all.find(v => !v.paused)
      ?? all.find(v => v.classList.contains("html5-main-video"))
      ?? all[0];
  }

  // The page tells Windows' media controls the channel or artist, which is the most dependable source. The visible name on
  // the page is the second choice. If YouTube changes both, the name is simply left out.
  function channel() {
    const artist = navigator.mediaSession?.metadata?.artist;
    const visible = document.querySelector("ytd-watch-metadata ytd-channel-name a, ytmusic-player-bar .byline a");
    return (artist || visible?.textContent || "").trim().slice(0, 200);
  }

  // The address of the cover picture that the page gives to Windows' media controls: the smallest one that is still sharp
  // enough for the app, otherwise the largest. Empty if there is none; the app then shows an icon.
  function picture() {
    const all = [...(navigator.mediaSession?.metadata?.artwork ?? [])]
      .map(p => ({ src: p.src, width: parseInt(p.sizes) || 0 }))
      .sort((a, b) => a.width - b.width);
    return (all.find(p => p.width >= 190) ?? all.at(-1))?.src ?? "";
  }

  // Sends the name, the picture's address and the state of the player to background.js, if any of them has changed.
  function tell() {
    // After the extension was reloaded, this old copy has lost its connection. The new copy takes over.
    if (!chrome.runtime?.id) return stop();
    const video = player();
    const news = {
      type: "player",
      channel: channel(),
      picture: picture(),
      // Only shows background.js that the volume changed. YouTube adjusts this number for loud videos, so the position of
      // its slider has to be read in another way (playerVolume in background.js).
      loudness: video?.volume ?? null,
      player: !video ? "" : video.paused || video.ended ? "paused" : video.muted || video.volume === 0 ? "muted" : "playing",
    };
    const text = JSON.stringify(news);
    if (text === last) return;
    last = text;
    // Nobody answers if the extension is just restarting. It asks again by itself then.
    chrome.runtime.sendMessage(news).catch(() => { last = ""; });
  }

  // Looks now and a few more times shortly after, because YouTube fills in the name and picture a moment after a video starts.
  function look() {
    timers.forEach(clearTimeout);
    timers = [100, 1500, 4000, 10000].map(ms => setTimeout(tell, ms));
  }

  // These events come from the players and from YouTube's own page changes. Nothing is checked regularly.
  const playerEvents = ["play", "playing", "pause", "ended", "volumechange", "loadedmetadata", "emptied"];
  playerEvents.forEach(name => document.addEventListener(name, look, true));
  document.addEventListener("yt-navigate-finish", look);

  // Ends this copy of the script: no more timers and no more events.
  function stop() {
    timers.forEach(clearTimeout);
    playerEvents.forEach(name => document.removeEventListener(name, look, true));
    document.removeEventListener("yt-navigate-finish", look);
  }

  // background.js asks this when it starts. The answer also shows that a working copy is already here.
  chrome.runtime.onMessage.addListener((message, sender, answer) => {
    if (message.type !== "tell") return;
    last = "";
    look();
    answer(true);
  });
  look();
})();
