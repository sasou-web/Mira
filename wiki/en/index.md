---
title: Mira wiki
short: Welcome
description: Everything to install Mira, connect it to your Jellyfin, watch at home and away, and with friends.
headline: **Point at it,** read how it works.
---

```figure home
Mira's home: the rail of pages on the left, a film to go on with, what you started below.
1. [Home](library.md#home) | What you started, what comes next
2. [Search](library.md#search) | Titles, actors, episodes
3. [Movies, Shows, Library](library.md#movies-and-series) | Filters, collections, trailers
4. [Discover](discover.md) | Ideas, your anime lists, Surprise me
5. [Downloads](downloads.md) | Get a film or a season on your PC
6. [Help](jellyfin.md) | Get Jellyfin and your iPhone ready
7. [Settings](settings.md) | Where each setting is
8. [Your profile](family.md) | Your home, your family, your friends
9. [Resume](player.md) | The player and its shortcuts
10. [Join](together.md) | Watch with a friend, each at home
```

## Not installed yet?

| Device | What it needs | Guide |
| --- | --- | --- |
| Windows | Windows 10 (2004 or later) or 11, x64 | [Install on Windows](windows.md) |
| Mac | Apple silicon (M1 or later), macOS 15 or later | [Install on Mac](mac.md) |
| iPhone and iPad | iOS 26 or later, AltStore Classic, a free Apple ID | [Install on iPhone](iphone.md) |

The whole list, with the versions of Jellyfin and the known limits, is in [What Mira supports](compatibility.md). There is no Mira for Android for now. Mira web, which Jellyfin used to serve to phones in the browser, ended with 0.9.4.

## What do you want to do?

| You want to… | Read |
| --- | --- |
| Watch from a train, a hotel or a friend's place | [Away from home](away.md) |
| Give your family a profile each | [Family, profiles and friends](family.md) |
| Watch the same film as a friend, at the same time | [Watch together](together.md) |
| Find something new to watch | [Discover](discover.md) |
| Fix subtitles that come too early or too late | [Audio and subtitles](subtitles.md#in-the-player) |
| Know where a setting is | [Where to find what](settings.md) |
| Understand a message Mira shows | [Troubleshooting](troubleshooting.md) |

## What you need

- **A Jellyfin server, 10.9 or later**, on a computer that stays on, and an account on it. No server yet? Mira for Windows installs Jellyfin and sets it up for you: see [Set up Jellyfin](jellyfin.md).
- **Your films and series** in Jellyfin's folders, named the way it recognises them.
- **To watch away from home**: Tailscale, free. Mira has it built in, so most devices need nothing more. See [Away from home](away.md).

## The short version

1. On the computer that will hold your videos, install Mira for Windows and choose **No server yet: Mira installs Jellyfin on this PC**.
2. Put your videos in the **Movies**, **Shows** and **Anime** folders it creates.
3. Open the guide (<kbd>F1</kbd>) and click **Set everything up** on the **Mira on your iPhone** card.
4. Install Mira on your other devices and sign in with the same account.
5. Send your [party link](together.md) to a friend and watch together.

## What Mira is

Mira is more than a [Jellyfin](https://jellyfin.org) client. Jellyfin keeps your films and series on a computer of yours; Mira is the free app for Windows, Mac and iPhone that plays them, sets the server up for you, finds what your library is missing and brings your friends in to watch with you.

No Mira account, no ads, no statistics: nothing about you or your library is collected. See [Privacy](privacy.md).

## Where to get help

- Search this wiki with the field at the top of the page, or press <kbd>/</kbd>.
- [Troubleshooting](troubleshooting.md) lists the messages Mira shows and what to do.
- Ask on [Discord](https://discord.miracinema.app), or [report a bug on GitHub](https://github.com/sasou-web/Mira/issues/new/choose).

> [!NOTE]
> Mira is a preview: it is used every day, but [some things have not been tried yet](compatibility.md#what-nobody-has-tried-yet) (HDR, multichannel audio, several screens). {until 1.0.0}
> A few things have [not been tried on every setup yet](compatibility.md#what-nobody-has-tried-yet) (HDR, multichannel audio, several screens). {since 1.0.0}
> Mira is an independent project, not affiliated with Jellyfin, and provides no films.
