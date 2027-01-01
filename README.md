# Cr24 Media

**Which tab is making that noise?** Cr24 Media shows every Chrome tab that is playing sound, in all windows, and takes you there with one click. It is made for YouTube and YouTube Music above all: you can play, pause, skip, like and change the volume without going to the tab.

It is free and open source, and has two parts that work together: a small Windows app that shows the list, and a Chrome extension that tells the app which tabs are playing. You need both, and both are in the same download. See [Install](#install).

The name comes from chromium, the chemical element with the symbol Cr and the number 24.

![The Cr24 Media window with five tabs: two playing, one paused, one muted and one muted in the player. The icon of the site stands before each title. The first row shows the buttons for shuffle, previous, pause, next and like, and the volume slider](images/window.png)

*The full window, with the mouse on the first row. The pictures on this page show made-up tabs.*

![The Cr24 Media strip with one playing, one muted, one quiet and one paused tab, and the title of the song](images/strip.png)

*Collapsed to a strip at the top of the screen.*

## What it does

- Lists every tab that is playing, with its title, its site and the site's icon, as on the tab in Chrome. For YouTube and YouTube Music it also shows the channel or artist and the cover picture.
- Goes to a tab with one click, even if its window is minimised.
- Mutes and unmutes a single video or tab, or all tabs at once. A YouTube video is muted in its own player, so you see it on the page.
- Pauses all YouTube and YouTube Music videos at once, and plays them again. Other sites keep playing.
- Plays, pauses, skips and likes in YouTube and YouTube Music tabs, shuffles in YouTube Music, and changes the volume of each separately.
- Collapses to a thin strip at the top of the screen that shows how many tabs are playing, muted, quiet or paused. A music note at its left end marks it. It keeps the width you give it; long names are shortened to fit.
- Opens from any program with `Ctrl+Alt+Page Up`, or from its triangle icon next to the clock.
- Combines several Chrome profiles in one list.

Paused and quiet tabs stay in the list until you close them or go to another site in them. A tab that is muted as a whole stays even then, so that you can unmute it. Only tabs that made a short sound (under 5 seconds), such as a message tone, leave by themselves after 10 seconds. You can change that time in the [settings](#settings).

## Install

You need Windows 11 and Google Chrome (version 111 or newer). Nothing else has to be installed, and you don't need administrator rights.

### 1. The app

1. Download `Cr24Media-<version>.zip` from the [latest release](../../releases/latest). It contains both the app and the Chrome extension.
2. Right-click the ZIP file and choose **Properties**. If there is an **Unblock** box at the bottom, tick it and click **OK**. Windows marks every download this way, and the mark could get in the way later. Do this only for files from a page you trust.
3. Right-click the ZIP file, choose **Extract All** and pick a folder where the app can stay, for example `Documents\Apps`. Keep the files together: the app needs all of them.
4. Open the new `Cr24Media` folder and start `Cr24Media.exe`. This also tells Chrome where to find the app.

If Windows shows "Windows protected your PC", that is because the app is not signed with a paid certificate. If you downloaded it from this page, click **More info**, then **Run anyway**.

### 2. The Chrome extension

The extension is not in the Chrome Web Store, so you load it from the folder you just extracted:

1. In Chrome, type `chrome://extensions` in the address bar and press Enter.
2. Switch on **Developer mode** (top right).
3. Click **Load unpacked** (top left) and choose the `extension` folder inside the `Cr24Media` folder. The **Show the extension folder** button in the app shows you where it is. Cr24 Media then appears on the page, with a green triangle in a grey square as its icon.

Now play something in Chrome. The tab appears in the app within a few seconds.

Repeat these three steps in each Chrome profile you want to include. For incognito windows, open the extension's **Details** and switch on **Allow in Incognito**.

In the extension's **Details**, Chrome lists the permission to read your browsing history. That is Chrome's wording for seeing the titles and addresses of open tabs; [Privacy](#privacy) says what is done with them.

### Update

1. Right-click the triangle next to the clock and choose **Exit**. Close Chrome too, because it uses one of the files.
2. Extract the new ZIP file over the old folder and replace the files. Your settings are kept.
3. Start `Cr24Media.exe` and Chrome. On `chrome://extensions`, click the round arrow on the Cr24 Media card to reload the extension.

**From version 1.16 or older**, whose files had another name, install this version like a new app:

1. In the old app, switch off **Start with Windows** in the settings. Then right-click the triangle next to the clock and choose **Exit**.
2. Extract the new ZIP file next to the old folder, start `Cr24Media.exe` and choose your settings again.
3. On `chrome://extensions`, click **Load unpacked** and choose the `extension` folder inside the new `Cr24Media` folder. It replaces the old extension. Do this in every Chrome profile that has it.
4. Close Chrome once and delete the old folder.

If you move the folder, start the app once from its new place, and load the extension again from there.

### Remove

Switch off **Start with Windows** in the app's settings, choose **Exit** next to the clock, remove the extension on `chrome://extensions`, and close Chrome. Then delete the `Cr24Media` folder, and the folder `%APPDATA%\Cr24Media` with the settings.

### If the app says that it isn't connected

- Check that the extension is there and switched on in the Chrome profile you are using.
- Start `Cr24Media.exe` once before you use the extension, then switch to another tab in Chrome to make it connect.
- Check that `Cr24MediaRelay.exe` is still next to `Cr24Media.exe`.

## Use it

| To do this | Click | Or press |
|---|---|---|
| Go to a tab | its row | `1` to `9`, `0` for the tenth, or `Enter` for the selected row |
| Mute or unmute a video or tab | the loudspeaker | `M` for the selected row |
| Play, pause, previous, next or like in a YouTube or YouTube Music tab, or shuffle in YouTube Music | the buttons that appear when you point at its row | |
| Change the volume of a YouTube or YouTube Music tab | the slider that appears when you point at its row | |
| Pause all YouTube videos, or play them again | the pause button in the title bar or on the strip | |
| Mute all tabs, or unmute them again | the loudspeaker in the title bar or on the strip | |
| Collapse to the strip | the title bar | `Esc` |
| Open the full window | the strip | `Ctrl+Alt+Page Up` |
| Move the window or strip | drag it | |
| Change the width of the strip | drag its left or right end | |
| Hide the strip and free its space, or bring it back | **Hide strip** in the right-click menu of the triangle next to the clock | |
| Open the settings | the gear | |
| Go from the settings back to the list | the gear again | `Esc` or `Backspace` |
| Change the text size | the gear | `Ctrl` with `+`, `-` or `0` |
| Exit the app | **Exit** in the right-click menu of the triangle next to the clock | |

On YouTube and YouTube Music the loudspeaker of a row mutes the video in its own player, as the loudspeaker on the page does. On other sites, which the extension can't read, it mutes the whole tab, like **Mute site** in the menu of a Chrome tab. It is crossed out if either kind of mute is on, and unmuting ends both. **Mute all** works in the same way for each tab.

**Pause all** acts on the YouTube videos in the list, and is greyed out if there are none. A second click plays those it paused; if there are none, it plays all paused videos.

Muting all covers the tabs in the list at that moment, also the paused ones. Unmuting them again leaves muted what you had muted separately before. YouTube remembers that its player is muted, so a video that you open afterwards can start muted.

The icon before each title is the one Chrome shows on the tab, so you can tell YouTube, YouTube Music and other sites apart at a glance. A site without an icon gets a globe.

YouTube and YouTube Music tabs also show the cover picture of the video or song. Without a picture, a TV marks YouTube and a music note marks YouTube Music. A globe marks any other site. Incognito tabs never show a cover picture. In a narrow window all cover pictures are left out, so that the titles and buttons have room.

The buttons press the page's own buttons, without bringing Chrome to the front. A button is left out if the page doesn't have it, such as **previous** for a video outside a playlist. A highlighted thumb means that you like the video already; click it to remove your like. A highlighted shuffle sign means that shuffle is on. Liking is real: it changes your YouTube account, and you need to be signed in.

The volume slider moves the page's own volume slider. Turning it up also ends the player's own mute, but a muted tab stays muted. A video muted on YouTube Music shows its volume as 0 until it is unmuted. Other sites have no slider, because Chrome lets extensions only mute them.

Green means playing. Orange means that the whole tab is muted, in Chrome or with this app ("Muted site"). A grey triangle means that nothing can be heard for another reason, for example because the video is muted in YouTube's own player ("Muted in player"). Two grey bars mean that a YouTube video is paused, whether it is also muted or not. On other sites the app can't tell these cases apart and says "Quiet". The strip shows the same icons, each with the number of tabs, and leaves out those it doesn't need.

## Settings

The gear in the title bar opens the settings, which fill the window. Every change is applied and saved at once.

| Setting | What it does | At first |
|---|---|---|
| Colours | Dark, light, or the same as Windows | Same as Windows |
| Text size | From 12 to 20 | 16 |
| Glass | How much of what is behind the window and the strip shines through | 45% |
| Shortcut | The keys that open or collapse the window from any program: `Ctrl+Alt+Page Up`, `Ctrl+Shift+F10` or none | `Ctrl+Alt+Page Up` |
| Keep short sounds | How long a tab stays in the list after a sound under 5 seconds, from 0 to 60 seconds | 10 seconds |
| Start with Windows | Opens the app as the strip when you sign in | Off |
| Always on top | Keeps the full window in front of other windows, as the strip always is | Off |
| Keep space for the strip | Keeps other windows below the strip, see the next section | Off |
| Collapse after going to a tab | Goes back to the strip once you have chosen a tab | Off |

The version number in the top right corner opens this page.

## Keep other windows below the strip

Switch on **Keep space for the strip** in the settings. A band at the top of the strip's monitor is then reserved, so maximized and new windows start below the strip instead of behind it. The band stays while the full window is open, and goes when you hide the strip or exit the app.

If you also use [Vital Signs Strip](https://github.com/avatorl/VitalSignsStrip) with this setting on the same monitor, both strips share one band. With or without it, the two strips never cover each other: one moves aside while there isn't enough room. Windows that reopen at a remembered place, or that you drag there, can still end up behind the strip.

## The button in Chrome

To see it, click the puzzle icon in Chrome's toolbar and pin **Cr24 Media**. Its triangle is about the page in front of you: grey at first, and green as soon as the page plays sound. It stays green when the sound is paused or muted, until you go to another page in that tab or reload it. The button only shows this; clicking it does nothing.

## The icon next to the clock

The triangle is green with the number of playing tabs, orange if all sounding tabs are muted, and grey if nothing plays. If you don't see it, look behind the `^` arrow; you can drag it from there to the taskbar.

Click it to open the window. Right-click it for the menu:

- **Hide strip** takes the strip off the screen and gives its band back to other windows. A tick shows that it is on, also after a restart. Choose it again to bring the strip back. Meanwhile the window can still be opened, and collapsing it leaves only the triangle.
- **Exit** ends the app. It is the only way to do so: the window has no close button, and `Alt+F4` only collapses it.

## Privacy

The list of your tabs stays on your PC. The extension passes on only the title, site name and site icon of tabs that play sound, not full addresses, and only to the app. It reads the icons from the ones Chrome has already stored on your PC, so nothing is requested from the internet for them. On YouTube and YouTube Music pages it also reads the channel or artist, the cover picture, the volume, whether the player is paused or muted, which buttons the player has, whether you like the video, and whether shuffle is on. It changes something there only when you use the slider or a button in the app: the volume and mute, what plays and in which order, or your like. It can't read pages of any other site. The app and the extension write nothing about your tabs to a file or log.

The extension uses the internet for one thing: it fetches the cover pictures of YouTube and YouTube Music tabs from Google's picture servers. Google can see these requests, as it does when you open the video itself. They contain no cookies and no information about your other tabs. For incognito tabs, no picture is fetched. The app opens this page in your browser if you click the version number in its settings.

## Good to know

- It works with Google Chrome on Windows 11.
- Chrome doesn't tell extensions the names of profiles, so they are numbered in the order in which they connect.
- If YouTube changes its pages, the channel name, picture, volume slider or a button can go missing until the extension is updated. Everything else keeps working.
- YouTube may return to its own remembered volume when you load a page again or open a new tab. Going to the next video keeps the volume.
- Chrome notices the start and end of a sound with a delay of a second or two.

## Technical details

```
Chrome tabs -> extension -> relay (started by Chrome) -> named pipe -> app
```

- **Extension** (`extension/`): Manifest V3, with the permissions `tabs`, `nativeMessaging`, `scripting` and `favicon` (for the site icons), and access to `www.youtube.com`, `music.youtube.com`, and Google's picture servers `i.ytimg.com` and `*.googleusercontent.com`. `youtube.js` runs only in the YouTube pages. The volume and the buttons go through YouTube's player controls and page, which are not officially documented for extensions. It reacts to Chrome's events and doesn't poll.
- **Relay** (`Relay/`): a tiny program without a window. Chrome starts one per profile and ends it when it closes. While the app isn't running, the relay waits.
- **App**: WPF on .NET 10, without NuGet packages. Only programs of the same Windows user can connect to it.

The app writes to these places only:

- `%APPDATA%\Cr24Media`: its settings, and the small file that tells Chrome about the relay
- `%TEMP%\.net`: a few helper files that .NET unpacks when the downloaded app starts for the first time
- `HKCU\Software\Google\Chrome\NativeMessagingHosts\cr24media.relay`: where Chrome finds that file
- your Windows startup list, only if you change **Start with Windows**

### Building it yourself

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). In the project folder, run:

```
dotnet build -c Release
dotnet run -c Release --project Tests
```

Exit the app before building. Chrome keeps the relay file in use while it is connected, so if you change the relay, also switch off the extension while you build.

These builds use the .NET that is installed on your PC. To make the ZIP file of a release, which has .NET built in, run `make-release.ps1` with PowerShell 7. It puts the file in the `publish` folder.

## Licence

[MIT](LICENSE). This is an independent project, not made or endorsed by Google. It is shared as it is, without support.
