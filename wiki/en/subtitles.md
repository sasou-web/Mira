---
title: Audio and subtitles
short: Audio and subtitles
description: Your languages remembered series by series, subtitle style, files of your own, and subtitles found and synced by the server.
platforms: Windows, Mac, iPhone
---

## Your languages, series by series

In **Settings → Playback & subtitles**, choose your audio language and your subtitle language among 30. Mira picks from the tracks of each file: your language first, then English. **Japanese first** puts a Japanese track ahead of the others, as most anime are best in their original language. Until you choose, Mira starts with your device’s language (Windows, Mac or iPhone). On Windows, **Custom order** takes language codes in your own order (`ger,deu,de,eng,en`).

Subtitles follow one rule on every device. A film in your own language (the first of your subtitle languages) starts without subtitles, except forced ones (signs, lines in another language). Any other film starts with full subtitles in the first of your languages that has them, never in the language spoken; without them, its forced ones.

Change the audio or subtitles of an episode, and Mira remembers it for the whole series: the next episodes get the same choice, matched by language and track name ("Full" rather than "Signs", subtitles off…). An episode without a similar track falls back on your preferred languages. These choices follow your account to your other devices.

The same page sets the size and style of subtitles (dark background, white or yellow, bold, height on screen), with a preview. Every subtitle follows them, styled anime subtitles included: only the signs and karaoke placed on the picture keep their own look. Picture subtitles (Blu-ray, DVD) follow the size and the height, not the color, bold or background. {until 0.9.34}

The same page sets the size and style of subtitles (six looks, or your own font, color, outline and background; bold, height on screen), with a preview. Every subtitle follows them, styled anime subtitles included: only the signs and karaoke placed on the picture keep their own look. Picture subtitles (Blu-ray, DVD) follow the size and the height, nothing else. {since 0.9.34}

## In the player

```figure tracks
The player's audio and subtitles menu: two lists, and a few tools under them.
1. **Audio** | The languages of the file
2. **Subtitles** | The one shown is ticked
3. **Size and color** | With a preview {until 0.9.34}
3. **Look** | Six looks, or your own {since 0.9.34}
4. **Load a file…** | A subtitle file of your own
5. **Night sound** | Softer explosions, clearer voices
6. **Delay** | Too early or too late, by half a second
7. **Sync automatically** | Puts them back on the voices for you
```

The **audio and subtitles** menu shows both lists side by side, the current track ticked: its language first, then its name, codec and channels. Below a line: **Night sound** under the audio, the subtitles' **Delay** and **Sync automatically** under the subtitles. **Size and color**, beside the Subtitles title, sets their size and color with a preview, kept for the next videos. {until 0.9.34}

The **audio and subtitles** menu shows both lists side by side, the current track ticked: its language first, then its name, codec and channels. Below a line: **Night sound** under the audio, the subtitles' **Delay** and **Sync automatically** under the subtitles. **Look**, beside the Subtitles title, sets how they look: six looks in a click (a thick black outline, a black box…), their size, and **Customize** for the font, the color, the outline and the background. The film changes as you choose, and the next videos keep it. {since 0.9.34}

- **Load a file…** plays a subtitle file of your own (`.srt`, `.ass`, `.vtt`). With **Keep loaded subtitles on Jellyfin** on (Settings → Playback & subtitles, the default), Mira sends it to Jellyfin as soon as you load it, so your other devices have it too; the player says when Jellyfin has it. Turn it off to keep a file for the playback only.
- **The bin**, at the end of a track's line (Windows and Mac): deletes a subtitle file you no longer want, one you only tried for instance. Mira asks first, as the file goes from your server, for everyone. Only files have a bin, never a track inside the video, and only Jellyfin's administrator sees it. {since 0.9.34}
- **A whole season at once**: on a series' page, the subtitles button beside “x of y watched” takes a `.zip` or several files. Mira puts each file on its episode from its name (`S02E05`, `E05`, `- 05`, or a number counted from the start of the series) and shows it before sending; pick the episode of a file it couldn't place, then **Keep on Jellyfin**. {until 0.9.34}
- **A whole season at once**: on a series' page, **⋮** at the end of the line of its seasons, then **Add subtitles to Season 2…**, takes a `.zip` or several files. Mira puts each file on its episode from its name (`S02E05`, `E05`, `- 05`, or a number counted from the start of the series) and shows it before sending; pick the episode of a file it couldn't place, then **Keep on Jellyfin**. {since 0.9.34}
- **Search…**, beside it, appears when Jellyfin has a subtitle plugin, like Open Subtitles or Mira's own automatic subtitles. Mira says first what will be sent to the service.
- **Subtitle look**, on iPhone, in the same menu while subtitles show: your iPhone’s own styles, the ones you made included. The film changes at once, and every app on the iPhone uses the one you choose. {since 0.9.34}
- **Delay**, under the subtitles, shifts them by 0.5 s if they come too early or too late, for this video only. On iPhone, it is in the subtitles menu too.
- **Sync automatically** does it for you: it lines the subtitles up with another text track of the file, or with the voices, in a minute or two at most. It needs Mira's extension on Jellyfin. If it isn't sure, it changes nothing and says so.

## Sync a whole season

When every episode of a season is off, open the series' page on Windows or Mac and click the wave button beside the subtitles one: **Sync Season 1**. Mira does one episode after the other and keeps going while you do something else: a small circle in the left rail shows how far it is. {until 0.9.34}
When every episode of a season is off, open the series' page on Windows or Mac and open **⋮** at the end of the line of its seasons, then **Sync Season 1**. Mira does one episode after the other and keeps going while you do something else: a small circle in the left rail shows how far it is. {since 0.9.34}

At the end, it says what became of each episode:

| Result | What it means |
| --- | --- |
| **Synced** | They were off, they now fit |
| **Already right** | Nothing to change |
| **Couldn't match** | Mira wasn't sure enough and left them alone |
| **Jellyfin busy** | Try again later: what is done is skipped |
| **No text subtitles** | Picture subtitles, or none: nothing to sync |

The synced subtitles are kept on Jellyfin, for all your devices, and your files are not touched. You need the administrator account, or an account Jellyfin allows to manage subtitles.

## Automatic subtitles

Mira's extension on Jellyfin can find subtitles by itself for each new film or episode, in the languages you choose, check that they fit the video and sync them to it. On Windows and Mac, signed in as Jellyfin's administrator: **Settings → Server → Library care → Automatic subtitles**.

1. Choose your **Languages**, and whether subtitles for the deaf and hard of hearing (SDH) are preferred, either, or avoided.
2. Choose the sources: **OpenSubtitles** works without an account (an account only raises the daily quota); **SubDL** needs a free API key of yours.
3. **Test the sources**, then turn on **Search automatically**.

When a title arrives, Mira's extension looks for a match, then tries again now and then for a month if nothing is reliable enough. It never searches while something plays. It keeps a candidate only when it is sure: a file whose fingerprint matches yours, or a release from the same group and source. Before keeping it, it checks its length against the video, and **Sync to the video** aligns it on the file's own text track or on its speech. **Log** shows what was kept, set aside and why.

> [!PRIVACY]
> The sources receive the file's fingerprint and size (OpenSubtitles), the title's IMDb or TMDb ids, season and episode number, title, year and language. Never the file's name, never anything about you. Everything runs on your Jellyfin server: your devices send nothing.

**Also search for what is already there** goes through your whole library once per language. It uses your daily quota, so it can take several days.
