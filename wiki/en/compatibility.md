---
title: What Mira supports, and its limits
short: Versions and limits
description: The versions of Windows, macOS, iOS and Jellyfin Mira works with, what it doesn't do, and what nobody has tried yet.
---

## Your devices

| Device | What it needs |
| --- | --- |
| [Windows](windows.md) | Windows 10 (2004 or later) or Windows 11, x64 |
| [Mac](mac.md) | Apple silicon (M1 or later), macOS 15 or later |
| [iPhone and iPad](iphone.md) | iOS 26 or later |

There is no Mira for Android, Linux, a TV, a browser or a Mac with an Intel processor. On those, [Jellyfin's own app](faq.md#is-there-mira-for-android-a-tv-or-a-browser) plays the same library.

## Your Jellyfin

Mira works with **Jellyfin 10.9 or later**, wherever it runs: Windows, Linux, a Mac or a NAS. Not with Plex or Emby. Its extension is tested on Jellyfin 10.9, 10.10, 10.11, 12.1 and 12.4, and every week on the newest one.

A newer Jellyfin brings a little more:

| From Jellyfin | You also get |
| --- | --- |
| 10.10 | [**Skip intro** and **Skip credits**](player.md#intros-credits-and-the-next-episode) on files without chapters |
| 10.11 | [Backups of Jellyfin](jellyfin.md#keep-jellyfin-safe) made from Mira |
| 12 | [Filters](library.md#movies-and-series) by audio and subtitle language |
| 12.2 | Dolby Vision on iPhone for the most common files (profile 8); before, they play in HDR10 |

### Jellyfin on a NAS, a Mac or Linux

Mira plays your whole library there too. Once [Mira's extension](jellyfin.md#without-mira-for-windows) is added, watching together, guests and automatic subtitles work as well.

A few things need Jellyfin on a Windows PC, with Mira on that PC: setting Jellyfin up for you, [downloads](downloads.md), Jellyfin's backups and updates, the health of the disks, and the Recycle Bin.

## What Mira doesn't do

- **HDR on a Mac.** An HDR film plays with the right colours, but in SDR: [here is why](mac.md#hdr-films).
- **Install without a warning.** Mira isn't signed by Microsoft or Apple, so Windows and macOS warn you the first time. On some Windows 11 PCs, [Smart App Control blocks it](windows.md#if-smart-app-control-blocks-mira).
- **Stay on an iPhone by itself.** Mira isn't on the App Store: AltStore renews it every 7 days, [from your computer](iphone.md#what-it-means).
- **Find your server from an iPhone.** You [type its address](sign-in.md#mira-looks-for-your-server) the first time.
- **Speak every language.** Mira is in English and in French.

## What nobody has tried yet

Mira is used for real on Windows, Mac and iPhone, and automatic tests check each change. But as far as we know, nobody has tried these yet. They are made to work; a surprise is possible.

- An HDR10 or Dolby Vision film on an HDR screen.
- An amplifier or a sound bar that decodes Dolby and DTS, and more than two speakers.
- Several screens.
- [Couch mode](settings.md#couch-mode) on a TV, with a controller in hand.
- An iPad.
- Windows 10, and a PC with an ARM processor (Snapdragon).
- A screen reader: Narrator or VoiceOver.
- A real library of thousands of films. The tests use 5,000 films and 500 series made up for them.

> [!TIP]
> One of these works for you, or doesn't? Tell us on [Discord](https://discord.miracinema.app) or [GitHub](https://github.com/sasou-web/Mira/issues/new/choose), and the list gets shorter.
