---
title: Where to find what
short: Settings
description: A map of Mira's settings on Windows, Mac and iPhone, and what each part is for.
platforms: Windows, Mac, iPhone
---

Each change applies and is saved at once: there is no Save button. A line with an arrow at its end opens in place, to show more.

## Windows and Mac

Settings open from the gear in the left rail (<kbd>⌘</kbd> + <kbd>,</kbd> on Mac). The left side is where you move, the right side is where you change things: seven entries, with your account above them. An entry with an arrow holds several pages and opens them right under it, in the list; what it holds depends on your account, and an entry with a single page opens that page.

The search (<kbd>Ctrl</kbd> + <kbd>F</kbd>, <kbd>⌘</kbd> + <kbd>F</kbd>) finds any setting, by its name or a common word ("update", "blurry", "amplifier"): only the lines that match show, with the page each one is on. Click that page's name to go there.

| Entry | What is in it |
| --- | --- |
| **Your account** (your picture, at the top) | Your Jellyfin account and photo, **Your recap** (what you watched this month and this year, from Jellyfin), a new phone, sign out or switch account, and **Retry** while Jellyfin doesn't answer |
| **General** | Mira's version and its updates (with **Restart and update** when a new version is ready), Mira's language, new episode notifications, couch mode, reduce animations (Windows) |
| **Playback & subtitles** | Audio and subtitle languages, quality, resuming a little earlier, play episodes back to back, "still watching?", skip intros and recaps, trailer before the film; **Subtitle look** (size, color, height, with a preview); **Picture and sound** (the picture, hardware decoding, the audio output and the amplifier, and on Windows the video engine) |
| **Home & library** | Home rows, automatic carousel, poster size (Windows), hide spoilers, show missing episodes, the titles kept to watch offline |
| **Family & friends** | **Family**: the home password and link, the profiles of **Who's watching?** and their PINs, the devices in the home. **Friends**: invite a friend (an account of their own), your party link and its guests, allow a device with a code. **Away from home**: its state first, then the three ways in from elsewhere: you on this computer (Built-in Tailscale), your family and friends by a link (the home's Tailscale), a party's guests from the Internet (Tailscale Funnel) |
| **Discord & anime** | **Discord**: what your Discord profile shows of what you watch. **Anime lists**: your AniList and MyAnimeList, ticking episodes when you finish them, what was sent lately ([guide](anime-lists.md)) |
| **Server** | For Jellyfin's administrator. **Jellyfin**: who is watching right now, and on the Jellyfin PC, backup and update of Jellyfin, conversions with the graphics card (Windows); Mira's extension to install when Jellyfin doesn't have it (Mac). **Library care**: titles to fix, automatic subtitles, missing episodes, movie collections, seek bar previews, playback failures reported (Windows). **Downloads** (Windows). **Security**: accounts without a password, devices signed in, who can reach your server |
| **Privacy** | Everything Mira sends, to whom and when, with the switch of each connection that has one |

**Family** and **Friends** are for Jellyfin's administrator too. While your server doesn't answer, the pages kept on it say so, and come back as soon as it does. A dot on the gear says a new version is ready: it is at the top of **General**.

Your picture at the bottom of the rail opens a menu: who is signed in (and its camera for the photo), the home's profiles, **Family**, **Invite a friend…**, **Away from home** with its state, **Account**. In a home, <kbd>Ctrl</kbd> + <kbd>P</kbd> (<kbd>⌘</kbd> + <kbd>P</kbd>) opens it too.

Help (**?** in the rail, <kbd>F1</kbd> on Windows) is separate: where your videos go, the **Mira on your iPhone** card that gets the server ready, and **Report a problem** (a report to export).

## iPhone and iPad

The **Settings** tab has:

- **Account**: your server, your account, your photo, **Sign out**.
- **Playback**: languages, intros and recaps, next episode, resume a little earlier, hide spoilers, show missing episodes, and **Mobile data** (quality cap on cellular, 2 Mb/s by default).
- **Anime lists**: your AniList and MyAnimeList ([guide](anime-lists.md)).
- **Away from home**: Built-in Tailscale and the path Mira takes to Jellyfin.
- **Administration** (Jellyfin administrator): who is watching on Jellyfin right now.
- **This iPhone → Privacy**: everything Mira sends, to whom and when, and Built-in Tailscale's switch.
- **About**: the version and the source code.

## Language

Mira speaks English and French. By default it follows the language you chose when installing it, otherwise your system's. Change it in **Settings → General → Language**: it applies the next time Mira opens. The default audio and subtitle languages follow it.

## Couch mode

For a PC or a Mac plugged into the TV, watched from the couch (Windows and Mac). Turn it on in **Settings → General → Couch mode**: it applies at once, and stays on the next times Mira opens.

- Mira fills the whole screen, and every page is drawn larger, as on a 1280 × 720 window: readable from across the room. The player keeps its size.
- A white ring shows what is selected. The arrow keys go from one thing to the next anywhere on the screen, the rail included; <kbd>Enter</kbd> opens, <kbd>Esc</kbd> or <kbd>Backspace</kbd> goes back.
- In the player, <kbd>Esc</kbd> or <kbd>Backspace</kbd> stops the film and goes back to its page, as on a TV.
- A game controller (Xbox, or one that works as one; PlayStation and other controllers paired with a Mac): **A** opens, **B** goes back, **Y** searches, **LB** and **RB** change page. In the player, **A** pauses, **X** turns subtitles on or off, **Y** skips the intro, **LB** and **RB** jump a minute. Plug a controller in with couch mode off and Mira offers to turn it on.
- A TV remote, through the TV's HDMI-CEC with an adapter that types keys: its arrows, OK and back work like the keyboard's, and its play and pause keys reach Mira like a keyboard's media keys.

> [!NOTE]
> Couch mode reads the controller only while Mira is in front, and sends nothing anywhere.

To leave it, **Settings → General → Couch mode** again.
