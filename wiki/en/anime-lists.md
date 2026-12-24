---
title: AniList and MyAnimeList
short: Anime lists
description: Connect your AniList or MyAnimeList: the episodes you finish tick themselves, and your list shows in Discover.
platforms: Windows, Mac, iPhone
---

Mira keeps your AniList or your MyAnimeList up to date while you watch, and shows your list where you choose what to watch. One is enough; if you keep both, Mira ticks both.

> [!NOTE]
> It needs Mira's extension on your Jellyfin, which Mira installs and updates by itself. See [Jellyfin](jellyfin.md).

## Connect a list

1. Open Settings, then **Anime lists** (under **Discord & anime** on Windows and Mac).
2. Press **Connect** beside AniList or MyAnimeList.
3. Approve on the site itself, which brings you back to Mira. Mira never sees your password.

The connection is kept by your Jellyfin server, for your account only: it then works in Mira on all your devices, and each person of your home connects their own. AniList's connection lasts one year, then Mira asks you to sign in again. MyAnimeList's renews itself, unless your server stays off for more than a month.

## Episodes tick themselves

When you finish an episode, in Mira or any other Jellyfin app, your server ticks it on your list a moment later.

- A tick only goes up: an episode you watch again takes nothing back, and a finished anime stays finished.
- What you had watched before connecting is not sent.
- **Sent lately** lists what Mira wrote during the last 30 days. **Undo** puts your list back as it was.
- If a site is down, the episodes wait on your server and are ticked when it is back.

```figure lists
Settings, Anime lists: AniList and MyAnimeList connected, then what Mira does while you watch.
1. Your lists | **Open** yours, or **Disconnect** it
2. **Tick episodes when I finish them** | The switch for all of it
3. **Keep what Mira adds private on AniList** | Only you see those anime
4. **Show my list in Discover** | The **My list** tab
5. **My list follows** | Which one Discover shows
6. **Sent lately** | What Mira wrote, with **Undo**
```

Turn **Tick episodes when I finish them** off to keep your list yours alone.

## My list in Discover

```figure mylist
Discover on the My list tab: the next episode of the anime you watched last.
1. **My list** | The fifth tab
2. **Play episode 5** | What comes next, ready to play
3. **4 of 28** | Your list, to change it here
```

**Discover** gets a fifth choice, **My list**, arranged by what you can do with each anime:

- what comes next in the one you watched last, with **Play**;
- **Ready to watch**: started or planned, and in your library;
- **To get**: planned, and not in your library yet;
- **What comes next**: the sequel of an anime you finished;
- **Finished lately**, to give it your score.

With two lists, **My list follows** (Settings, **Anime lists**) says which one is shown. Mira never copies one list into the other.

## On an anime's page

A line says where you are ("Watching · 17 of 28 · ★ 9"). Click it to change the status, the episodes watched or your score. **Add** puts an anime that is not on your list yet in Planning. {until 0.9.34}
On a series, your list is beside the counter of the season shown ("Completed · ★ 9"); how far you are is added when your list and Mira do not count the same. On a film, it is a line of its own. Click it to change the status, the episodes watched or your score. **Add to my list** (**Add** on a film) puts an anime that is not on your list yet in Planning. {since 0.9.34}

## When Mira links the wrong anime

A season in your library is often an anime of its own on these sites. Mira finds which one for almost all of them. When it isn't sure, it ticks nothing and asks you once: **Choose…**, look the anime up, **Link**. Your choice holds for everyone on your server.

If a season is linked to the wrong anime, click its line, then **Not this one?**. Mira can move the episodes it ticked to the right one.

> [!PRIVACY]
> The apps never talk to AniList or MyAnimeList: your Jellyfin server does, and only for the site you connect. The site learns which anime you finish or add, your scores, and your server's IP address. It never learns the names of your files or the rest of your library. **Disconnect** forgets the connection at once. See [Privacy](privacy.md).

Mira is not an official app of AniList or MyAnimeList.
