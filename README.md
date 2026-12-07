# Livestream Monitor .NET 4.8 Edition
A Windows GUI to monitor livestreams from multiple platforms written in .NET.\
Supports **Twitch**, **YouTube** and **Kick**.

Tiny app with very manageable memory cost compared to other visual livestream browsers.\
Leverages [streamlink](https://streamlink.github.io/) or [yt-dlp](https://github.com/yt-dlp/yt-dlp) to launch livestreams through your own video player (VLC, MPC-HC, etc).

<img
  src="https://github.com/user-attachments/assets/9eb1b086-883e-410e-9e14-3f3c4f7ddf48"
  alt="lm-2 31 12"
  width="1615"
/>
<img
  src="https://github.com/user-attachments/assets/60838205-cee2-41ee-9c07-b1eae166dc1d"
  alt="composite3"
  width="835"
/>

The UI layout was influenced by [Skadi](https://github.com/s1mpl3x/skadi) which is a Java GUI for livestreamer/streamlink.

## .NET Framework 4.8 build
This branch backports the app to .NET Framework 4.8. It is based on the last upstream commit with the WPF interface, plus later upstream fixes to the shared code. It does not include the Direct2D interface or the self-updater, and it does not check for new versions.

## 2.31 Features & Fixes
- VOD browser and Top Streams show visual previews. Top Streams refresh on an interval.
- Previews are kept in memory as their downloaded JPEG files, and decoded situationally. Economic caching.
- The app frees unused memory on minimize, and when a stream or VOD has been handed to the player.
- Streams & VODs show a fixed grid of tiles, sized to fit the window. Choose 6x5, 5x4 or 4x3; the choice is saved. Tooltip previews are gone.
- Double-click on an offline stream opens its VODs. Stream preview tooltip has an accent color frame.
- Notification fix. Favorites list refreshes regardless of which menu is active. 
- Top Streams refresh seamlessly unless manually triggered.
- Mouse engagement delays the next refresh, it doesn't skip it.
- Top Streams language filter next to the game filter (Twitch): type a language name, the choice is saved.
- Game and language filters apply on Enter or when a suggestion is picked, and go back to page 1. Escape shows the filter in use.
- Correct flags for Greek, Filipino, Chinese and Chinese (Hong Kong) streams.
- New, larger country flags (20x14 with a gray frame), rendered from flag-icons (MIT license).
- Input fields only reload the streams when applied with Enter key or selected. Auto-reload is gone.
- Notifications brought in-line more visually with the app.
- Kick platform fixed: Game filter, Language filter and Pages.
- Youtube platform fixed: Now works without API key too. To avoid IP blocks, it polls channels every 10 minutes, and videos via RSS.
- Backported game lookup fixes from LM 3.4.0.

## 2.30 Features
- Windows snapping and tiling work: maximize button, title bar double-click, edge drag, `Win` + arrows.
- Window reopens with saved size, position and maximized state.
- Left-click on Top Streams tile opens stream. Follow/Unfollow moved to right-click menu.
- Dark themes use solid black background.
- New 15x15 live and offline status icons.
- App now keeps all settings and logs in AppData.
- Player commands entered by name only (for example `streamlink`) are looked up in the program folder, App Paths and PATH, no longer in the data folder. Commands entered with a path work as before.

## 2.30 Bug Fixes
- Popular stream alerts no longer stop their watcher.
- Muted YouTube channels stay muted.
- Top Streams notification toggle also updates followed stream.
- Twitch VODs under one minute show correct length.
- Twitch game search handles special characters.
- Automatic refresh continues behind error dialog. One error reports at a time. Ported from upstream Direct2D fix.
- No empty preview tooltip on offline streams. Right-click menu tooltips opaque again.
- Maximized window stays maximized after restore from tray or second launch.
- No black rectangles when Windows restores app from tray.
- Twitch preview pictures stay current. The app checks each picture's ETag on every stream refresh and downloads it again only when Twitch has changed it. YouTube and Kick previews are not covered yet.
- Exit from the tray menu no longer crashes the app, so the tray icon is always removed. Closing a stream notification with its X button uses the same fix.
- Tray icon is also removed when the application exits by any other route.
- Notifications no longer bring the main window to the foreground. Cleaned up a notification workaround.
- Player output window no longer grows without limit. It keeps the launch lines and the last 500 lines of output.


<details>
<summary>Old version Features, Customizations, FAQ etc.</summary>
 
## General Features
* Add your favourite livestreams to be monitored from **Twitch**, **YouTube** or **Kick** by their channel names (end part of the url)
  * Import your existing Twitch follow list via the Import button to get up and running quickly.
* View **Top Streams** for Twitch and Kick. Filter Twitch top streams by category and language (Kick support coming soon).
  * Click a stream tile to watch it. Right click to follow or unfollow the channel, among other options.
* **VOD browser** to see previously recorded broadcasts/uploads for supported platforms.
  * You don't have to be monitoring channels to view their VODs.
  * Click a VOD tile to launch it in your configured player. Right click to copy its URL or open it in your browser.
* Filter your channel list to find and manage streams quickly
* Windows snapping and tiling: drag the window to a screen edge or use `Win` + arrow keys
* The window reopens with the size, position and maximized state it was closed with
* Notifications for streams coming online
* Notifications for popular streams (so you never miss a special event)
* Notifications for game or category changes on followed streams
* Right click context menu for various options on livestream list and top streams tiles

**TIP**: You can configure what is considered a "popular stream" in the settings menu (cog icon on right of titlebar)

### Customizations

Tweak the app to your liking with some of the following settings

* Custom FilePath/Args independently for stream/vod/chat for every platform via `settings.json` (launch app 1 time to create file)
* Disable notifications for individual streams, popular streams or everything
* Define preferred stream qualities and a fallback per platform under Settings → Stream quality. (Replaces `best` with `{qualities}` in Streamlink command args to use these preferences)
* Change your colour theme using the theme buttons in settings
* Copy to clipboard or Open stream URLs directly to your browser from the right click context menu.

#### settings.json details
If you need to see the full FilePath + Args after replacement being launched, set `DebugMode` to true.

The only other settings you may need to manually edit are the various [Platform configurations](#platform-configurations).

##### Platform configurations
All support platforms will have their own configuration sections for configuring their stream/vod/chat commands and any platform specific settings.

The `FilePath` entry allows both full paths and shortened paths, e.g. `C:\Program Files\Streamlink\bin\streamlink.exe` and `streamlink`, and should work with anything you can launch via Win+R (Run).

Args support replacement tokens, all of them have `{url}`. Twitch specifically supports `{auth_token}`.

## Suggested streamlink configuration
1. Edit your streamlink [configuration file](https://streamlink.github.io/cli.html#configuration-file) and set your preferred video player
2. Change the number of threads when streaming HLS/HDS to 4
```
# Number of threads to use when streaming HLS streams
stream-segment-threads=4

twitch-low-latency
hls-live-edge=1
```

### FAQ

#### How do I add YouTube channels for livestream monitoring?

Use the handle.
- Channel urls look like this: `https://www.youtube.com/@handle`

#### Do I need a YouTube API key?

No. Without a key the app reads each channel's public `/live` page and, for the VOD list, its RSS feed. Compared with using a key:

- Channels are checked every 10 minutes instead of every minute, so going live or offline can take that long to show. The Refresh button does not check sooner; restarting the app does.
- A channel running several streams at once shows only one of them.
- The VOD list holds only the latest 15 or so videos, without their lengths. The feed is sometimes unavailable.
- A change to YouTube's pages can stop this from working until the app is updated.

YouTube's terms of service restrict automated access to its pages.

#### Using your own YouTube API key

A key is free, but needs a Google account:

1. Open the [Google Cloud Console](https://console.cloud.google.com/) and create a project (or pick one).
2. Under APIs & Services > Library, enable **YouTube Data API v3**.
3. Under APIs & Services > Credentials, choose Create credentials > API key. Restricting the key to the YouTube Data API v3 is a good idea.
4. In Livestream Monitor go to Settings > YouTube, paste the key into API key and save.

Clear the box to go back to using YouTube without a key. Google allows 10,000 quota units a day per project.

#### How can I watch YouTube vods?

As of `2025-04-25` you can use MPC-HC (such as from [K-Lite Codec Pack](https://codecguide.com/download_kl.htm)) and [yt-dlp](https://github.com/yt-dlp/yt-dlp/releases).\
`yt-dlp` just needs to be available from your `PATH` or dropped in the MPC-HC executable directory. You may also need `ffmpeg.exe` available for highest quality [according to the MPC-HC readme](https://github.com/clsid2/mpc-hc?tab=readme-ov-file#overview-of-features).

In Livestream Monitor go to Settings > YouTube > VOD Command. Set the filepath to `mpc-hc64` (fullpath usually not required) and you should be good to go!

After setting this up, your `settings.json` YouTube -> VodCommand section should look similar to this:
```json
"VodCommand": {
  "FilePath": "mpc-hc64",
  "Args": "{url}",
  "CaptureStandardOutput": true,
  "CaptureErrorOutput": true
},
```

Now you should be able to use the VOD browser screen in the app to launch any YouTube channel vods.

*VLC is unable to play YouTube vods out of the box as of `2025-04-25`. There maybe addons to fix this but I don't follow them*

#### My <platform> auth token is invalid, how can I fix this?

Open `settings.json` (located in `%LocalAppData%\Livestream Monitor`), delete your token, and relaunch the app to reauthorize.
</details>
