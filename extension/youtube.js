// Runs only in YouTube and YouTube Music pages. Reads the name of the channel or artist, the address of the cover picture,
// whether the player is paused or muted, and which buttons the page has, and tells background.js. When the app asks, it
// plays, pauses, skips, shuffles or likes, as if the user had clicked in the page. It sends nothing over the internet itself;
// background.js fetches the picture.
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

  // The page's own buttons for skipping and liking. YouTube keeps parts of earlier pages around without showing them, so
  // for liking only a button that is really on the page counts. The player's own skip buttons stay hidden until its
  // control bar is first shown, and work even then, so they count unless switched off, as "previous" is outside a playlist.
  // A button that isn't found is simply not offered.
  function buttons() {
    const shown = selector => [...document.querySelectorAll(selector)].find(e => e.getClientRects().length > 0);
    const usable = selector => {
      const button = document.querySelector(selector);
      return button && button.getAttribute("aria-disabled") !== "true" ? button : null;
    };
    if (location.hostname === "music.youtube.com") {
      const rating = document.querySelector("ytmusic-player-bar ytmusic-like-button-renderer");
      const bar = document.querySelector("ytmusic-player-bar");
      return {
        shuffle: bar?.querySelector(".shuffle button"),
        shuffled: bar?.hasAttribute("shuffle-on"),
        previous: usable("ytmusic-player-bar .previous-button"),
        next: usable("ytmusic-player-bar .next-button"),
        like: rating?.querySelector("#button-shape-like button"),
        liked: rating?.getAttribute("like-status") === "LIKE",
      };
    }
    const short = location.pathname.startsWith("/shorts/");
    const like = shown(short ? "reel-action-bar-view-model like-button-view-model button" : "ytd-watch-metadata like-button-view-model button");
    return {
      previous: short ? shown("#navigation-button-up button") : usable("#movie_player .ytp-prev-button"),
      next: short ? shown("#navigation-button-down button") : usable("#movie_player .ytp-next-button"),
      like,
      liked: like?.getAttribute("aria-pressed") === "true",
    };
  }

  // Does what was clicked in the app. "like" and "unlike" say what is wanted, so that a second request can't undo the first.
  function obey(what) {
    const video = player(), found = buttons();
    switch (what) {
      // Chrome can refuse to start a video in a page that the user never touched. Then it just stays paused.
      case "play": video?.play().catch(() => {}); break;
      case "pause": video?.pause(); break;
      case "previous": found.previous?.click(); break;
      case "next": found.next?.click(); break;
      // WARNING: this changes the user's YouTube account. It happens only on a click in the app, and only if the page doesn't
      // already show what is wanted.
      case "like": if (!found.liked) found.like?.click(); break;
      case "unlike": if (found.liked) found.like?.click(); break;
      case "shuffle": if (!found.shuffled) found.shuffle?.click(); break;
      case "unshuffle": if (found.shuffled) found.shuffle?.click(); break;
    }
    look();
  }

  // Sends the name, the picture's address and the state of the player to background.js, if any of them has changed.
  function tell() {
    // After the extension was reloaded, this old copy has lost its connection. The new copy takes over.
    if (!chrome.runtime?.id) return stop();
    const video = player(), found = video && buttons();
    const news = {
      type: "player",
      channel: channel(),
      // Which buttons the app can offer. "liked" is null if there is nothing to like.
      controls: found ? { previous: !!found.previous, next: !!found.next, liked: found.like ? found.liked : null,
        shuffled: found.shuffle ? found.shuffled : null } : null,
      picture: picture(),
      // Only shows background.js that the volume changed. YouTube adjusts this number for loud videos, so the position of
      // its slider has to be read in another way (playerVolume in background.js).
      loudness: video?.volume ?? null,
      player: !video ? "" : video.paused || video.ended ? "paused" : video.muted || video.volume === 0 ? "muted" : "playing",
      // Told separately, because a paused player can be muted too, and the app can then unmute it.
      playerMuted: !!video && (video.muted || video.volume === 0),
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
  // A click in the page can be a like, which the player doesn't report.
  document.addEventListener("click", look, true);

  // Ends this copy of the script: no more timers and no more events.
  function stop() {
    timers.forEach(clearTimeout);
    playerEvents.forEach(name => document.removeEventListener(name, look, true));
    document.removeEventListener("yt-navigate-finish", look);
    document.removeEventListener("click", look, true);
  }

  // background.js asks "tell" when it starts; the answer also shows that a working copy is already here. "do" passes on a
  // click in the app.
  chrome.runtime.onMessage.addListener((message, sender, answer) => {
    if (message.type === "do") return obey(message.what);
    if (message.type !== "tell") return;
    last = "";
    look();
    answer(true);
  });
  look();
})();
