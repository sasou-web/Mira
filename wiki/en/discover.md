---
title: Discover
short: Discover
description: Films, shows and anime you don't have yet, chosen from your own library, and Surprise me when you can't decide.
platforms: Windows, Mac, iPhone
---

Discover shows what your library is missing, starting from what is in it: your directors, your actors, your sagas, what you watched lately. To open it, click the compass in the left rail (Windows, Mac) or tap **Discover** at the top of **Movies** (iPhone).

It needs Mira's extension 0.9.20 or later on your Jellyfin: see [Get the server ready](jellyfin.md#get-the-server-ready).

## What you find there

```figure discover
Discover: this week's pick in large, two ideas beside it, then a row of posters.
1. [**Surprise me**](discover.md#surprise-me) | Mira chooses for you
2. The tabs | Movies, shows, anime, or everything
3. **This week's pick** | A new one each Monday
4. **A saga to complete** | The films you are missing
5. **Everyone is watching** | First this week, of what you don't have
6. **Top 10 you don't have** | And more rows below
```

The tabs at the top sort everything: **All**, **Movies**, **Shows**, **Anime**, and **My list** once your [AniList or MyAnimeList](anime-lists.md) is connected. The rows depend on your library:

- **This week's pick**: one title chosen for you, a new one each Monday.
- **Complete your sagas**: the films missing from a saga you started.
- **Top 10 you don't have**: what people watch this week, without what you own.
- **Because you watched…**, a director in focus, popular anime, and what is **Coming soon**.
- **Pick a mood**: **Edge of your seat**, **Feel-good**, **Mind-bending**, **Under 100 minutes**, **Hidden gems**.

## A title you don't have

Click a poster: its page says what it is about and who is in it.

- **Get** downloads it to your library. You need Jellyfin's administrator account or the **Can download** right (see [Family & friends](family.md#can-download)), and a downloader turned on in [Downloads](downloads.md). A title that isn't out yet can't be downloaded: **Get** comes once it is released.
- **Watch now** plays a film while it downloads (Windows and Mac). See [Watch now](downloads.md#watch-now).
- The trailer opens in your browser, never in Mira.

## Surprise me

Can't decide? **Surprise me** fills the screen with posters that go out one after the other until a single title is left, then says why that one. Press <kbd>Space</kbd> to skip the show.

```figure surprise
Surprise me has stopped on one title, over the whole screen, and says why that one.
1. What to draw from | A kind of title, and **Under 2 hr**
2. **Another one** | Draws again
3. **Not my kind** | Never offered to you again
4. **Earlier draws** | The ones you passed
```

- Choose what to draw from: **Anything**, **Movies**, **Shows** or **Anime**, and **Under 2 hr** for a short film.
- **Another one** draws again. **Earlier draws** brings back the ones you passed.
- **Not my kind** never offers that title to your account again. **Undo** takes it back.

> [!PRIVACY]
> Your devices ask nothing on the Internet: your Jellyfin server asks TMDB. TMDB sees your server's IP address, your language and country, the genres you watch most, and the numbers of the directors, actors, sagas and few recent titles it is asked about. Never your account, your name or your files. See [Privacy](privacy.md).
