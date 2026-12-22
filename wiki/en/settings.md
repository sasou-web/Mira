---
title: Where to find what
short: Settings
description: A map of Mira's settings on Windows, Mac and iPhone, and what each part is for.
platforms: Windows, Mac, iPhone
---

Each change applies and is saved at once: there is no Save button. A line with an arrow at its end opens in place, to show more.

## Windows and Mac

Settings open from the gear in the left rail (<kbd>⌘</kbd> + <kbd>,</kbd> on Mac), on **Essentials**: Mira's version and where its update stands (with **Restart and update** when a new version is ready), your account and whether Jellyfin answers (the little camera on your picture changes your photo), **Your people** (family, friends, away from home, each with its state), and the six settings people change most (quality, audio and subtitle languages, subtitle style, next episode, skip intros, Mira's language). They are the same settings as in their own parts: changed here, changed there. A dot on the gear and on **Updates** says a new version is ready. The search (<kbd>Ctrl</kbd> + <kbd>F</kbd>, <kbd>⌘</kbd> + <kbd>F</kbd>) finds any setting, by its name or a common word ("update", "blurry", "away from home").

First, **You & your people**:

| Part | What is in it |
| --- | --- |
| **Account** | Your Jellyfin account and photo, your libraries, sign out or switch account, and **Retry** while Jellyfin doesn't answer |
| **Family & profiles** | For Jellyfin's administrator: the home password and link, the profiles of **Who's watching?** and their PINs, the devices in the home |
| **Friends & guests** | For Jellyfin's administrator: invite a friend (an account of their own), your party link and its guests, allow a device with a code |
| **Away from home** | Its state first (ready, or to set up), then the three ways in from elsewhere: you on this computer (Built-in Tailscale), your family and friends by a link (the home's Tailscale), a party's guests from the Internet (Tailscale Funnel) |

Then **Mira**:

| Part | What is in it |
| --- | --- |
| **Playback** | Quality, resuming a little earlier, play episodes back to back, "still watching?", skip intros and recaps, trailer before the film, and under **Picture and sound** the picture, hardware decoding, the audio output and the amplifier |
| **Audio & subtitles** | Audio and subtitle languages, and **Subtitle look**: size, color, height, with a preview |
| **Home & library** | Home rows, automatic carousel, poster size (Windows), hide spoilers, show missing episodes, the titles kept to watch offline |
| **Anime lists** | Your AniList and MyAnimeList: connect, tick episodes when you finish them, what was sent lately ([guide](anime-lists.md)) |
| **General** | Mira's language, couch mode, reduce animations (Windows), new episode notifications |
| **Privacy** | Everything Mira sends, to whom and when, with the switch of each connection that has one |
| **Updates** | Mira's version, its updates, and on Windows the mpv engine |

**Your recap** (what you watched this month and this year, from Jellyfin) opens from the account's card of **Essentials**.

Your picture at the bottom of the rail opens a menu: who is signed in (and its camera for the photo), the home's profiles, **Family & profiles**, **Invite a friend…**, **Away from home** with its state, **Account**. In a home, <kbd>Ctrl</kbd> + <kbd>P</kbd> (<kbd>⌘</kbd> + <kbd>P</kbd>) opens it too.

Under **Your server**, for Jellyfin's administrator:

| Part | What is in it |
| --- | --- |
| **Library care** | Titles to fix, automatic subtitles, missing episodes, movie collections, seek bar previews, playback failures reported (Windows) |
| **Jellyfin server** | Who is watching on Jellyfin right now, and on the Jellyfin PC: backup and update of Jellyfin, conversions with the graphics card (Windows); Mira's extension to install when Jellyfin doesn't have it (Mac) |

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
