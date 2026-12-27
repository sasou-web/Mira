---
title: Where to find what
short: Settings
description: A map of Mira's settings on Windows, Mac and iPhone, and what each part is for.
platforms: Windows, Mac, iPhone
---

Each change applies and is saved at once: there is no Save button. A line with an arrow at its end opens in place, to show more.

## Windows and Mac

```figure settings
Mira's settings: the list of pages on the left, the page Playback & subtitles on the right.
1. **Settings** or **Help** | Two sides of the same window
2. Search | Any setting, by its name or a common word
3. The pages | An arrow means more pages under it
4. The setting | Applied at once: there is no Save button
5. Close | Or <kbd>Esc</kbd>
```

Settings open from the gear in the left rail (<kbd>⌘</kbd> + <kbd>,</kbd> on Mac). The left side is where you move, the right side is where you change things: seven entries, with your account above them. An entry with an arrow holds several pages and opens them right under it, in the list; what it holds depends on your account, and an entry with a single page opens that page.

The search (<kbd>Ctrl</kbd> + <kbd>F</kbd>, <kbd>⌘</kbd> + <kbd>F</kbd>) finds any setting, by its name or a common word ("update", "blurry", "amplifier"): only the lines that match show, with the page each one is on. Click that page's name to go there.

| Entry | What is in it |
| --- | --- |
| **Your account** (your picture, at the top) | Your Jellyfin account and photo, **Your recap** (what you watched this month and this year, from Jellyfin), a new phone, sign out or switch account, and **Retry** while Jellyfin doesn't answer |
| **General** | Mira's version and its updates (with **Restart and update** when a new version is ready), Mira's language, new episode notifications, **Open Mira when you sign in** (on the Jellyfin PC), couch mode, reduce animations (Windows) |
| **Playback & subtitles** | Audio and subtitle languages, quality, resuming a little earlier, play episodes back to back, "still watching?", skip intros and recaps, trailer before the film; **Subtitle look** (six looks, size, height, or your own font, color, outline and background); **Picture and sound** (the picture, hardware decoding, the audio output and the amplifier, and on Windows the video engine) |
| **Home & library** | Home rows, **Rotate the featured titles**, poster size (Windows), hide spoilers, show missing episodes, the titles kept to watch offline |
| **Family & friends** | **Family**: the home password and link, the profiles of **Who's watching?** and their PINs, the devices in the home. **Friends**: invite a friend (an account of their own), your party link and its guests, allow a device with a code. **Away from home**: its state first, then the three ways in from elsewhere: you, on this PC or this Mac (Built-in Tailscale), your family and friends by a link (the home's Tailscale), a party's guests from the Internet (Tailscale Funnel) |
| **Discord & anime** | **Discord**: what your Discord profile shows of what you watch. **Anime lists**: your AniList and MyAnimeList, ticking episodes when you finish them, what was sent lately ([guide](anime-lists.md)) |
| **Server** | For Jellyfin's administrator. **Jellyfin**: who is watching right now, and on the Jellyfin PC, backup and update of Jellyfin, disk health, conversions with the graphics card (Windows); **Move to another server**; Mira's extension to install when Jellyfin doesn't have it (Mac). **Library care**: titles to fix, automatic subtitles, missing episodes, movie collections, seek bar previews, find intros and credits, check files for damage and playback failures reported (Windows). **Downloads** (Windows). **Security**: accounts without a password, devices signed in, who can reach your server |
| **Privacy** | Everything Mira sends, to whom and when, with the switch of each connection that has one |

**Family** and **Friends** are for Jellyfin's administrator too. While your server doesn't answer, the pages kept on it say so, and come back as soon as it does. A dot on the gear says a new version is ready: it is at the top of **General**.

Your picture at the bottom of the rail opens a menu: who is signed in (and its camera for the photo), the home's profiles, **Family**, **Invite a friend…**, **Away from home** with its state, **Account**. In a home, <kbd>Ctrl</kbd> + <kbd>P</kbd> (<kbd>⌘</kbd> + <kbd>P</kbd>) opens it too.

Help (**?** in the rail, <kbd>F1</kbd> on Windows) is separate: where your videos go, the **Mira on your iPhone** card that gets the server ready, and **Report a problem** (a report to export).

## iPhone and iPad

The **Settings** tab has:

- At the top: your server, your account, your photo, **Your recap** and the titles kept **On this iPhone**.
- **Away from home**: Built-in Tailscale and the path Mira takes to Jellyfin.
- **Server** (Jellyfin administrator): **Family** (profiles, PINs, devices, the home link), **Watching now** and **Downloads** (search for a title: the server's PC downloads it and files it in your library). The rest is in Mira for Windows and Mac.
- **General**: the language, the text size and **Privacy** (everything Mira sends, to whom and when, and Built-in Tailscale's switch).
- **Playback & subtitles**: quality, languages, resume, next episode, intros and recaps, and **Mobile data**, the quality cap on cellular, a personal hotspot or Low Data Mode (2 Mb/s by default). Quality, languages and skipped intros are kept on your Jellyfin and follow you to your other devices; the rest stays on this iPhone.
- **Home & library**: Home rows, hide spoilers, show missing episodes, and your AniList and MyAnimeList in **Anime lists** ([guide](anime-lists.md)).
- **Account**: **Switch profile**, **Allow a device with a code**, **Sign out**.
- **About**: the version, the source code and **Share a report for a problem**.

Three things are set in iOS, not in Mira:

- **Language**: iPhone Settings → **Apps → Mira → Language**, to use Mira in another language than your iPhone.
- **Text size**: iPhone Settings → **Display & Brightness → Text Size**, or Control Center.
- **Subtitle look**: in the player’s audio and subtitles menu; to make a style of your own, iPhone Settings → **Accessibility → Subtitles & Captioning → Style**.

## Language

Mira speaks English and French. By default it follows the language you chose when installing it, otherwise your system's. Change it in **Settings → General → Language**: it applies the next time Mira opens. The default audio and subtitle languages follow it.

## Couch mode

For a PC or a Mac plugged into the TV, watched from the couch (Windows and Mac). Turn it on in **Settings → General → Couch mode**: it applies at once, and stays on the next times Mira opens.

- Mira fills the whole screen, and every page is drawn larger, as on a 1280 × 720 window: readable from across the room. The player keeps its size.
- A white ring shows what is selected. The arrow keys go from one thing to the next anywhere on the screen, the rail included; <kbd>Enter</kbd> opens, <kbd>Esc</kbd> or <kbd>Backspace</kbd> goes back.
- In the player, <kbd>Esc</kbd> or <kbd>Backspace</kbd> stops the film and goes back to its page, as on a TV.
- A game controller (Xbox, or one that works as one; PlayStation and other controllers paired with a Mac): **A** opens, **B** goes back, **Y** searches, **LB** and **RB** change page. In the player, **A** pauses, **X** turns subtitles on or off, **Y** skips the intro, **LB** and **RB** jump a minute. Plug a controller in with couch mode off and Mira offers to turn it on. {until 1.0.0}
- A game controller (Xbox, or one that works as one; PlayStation and other controllers paired with a Mac): **A** opens, **B** goes back, **Y** searches, **LB** and **RB** change page. In the player, **A** pauses, **X** turns subtitles on or off, **Y** skips the intro, **LB** and **RB** jump a minute. On Windows, **Menu** (☰) opens the audio and subtitles menu; **LB** and **RB** then go to the episodes and to **⋮** (quality, sleep timer), **A** chooses and **B** closes. Plug a controller in with couch mode off and Mira offers to turn it on. {since 1.0.0}
- A TV remote, through the TV's HDMI-CEC with an adapter that types keys: its arrows, OK and back work like the keyboard's, and its play and pause keys reach Mira like a keyboard's media keys.

> [!NOTE]
> Couch mode reads the controller only while Mira is in front, and sends nothing anywhere.

To leave it, **Settings → General → Couch mode** again.
