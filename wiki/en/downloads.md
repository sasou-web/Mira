---
title: Downloads
short: Downloads
description: Get films and episodes on the Jellyfin PC with TorLink or qBittorrent, sorted into the library by themselves.
platforms: Windows
---

Mira for Windows, on the PC where Jellyfin runs, can download films and episodes and put them in your library by itself. From your other devices, you start these downloads on that PC.

> [!IMPORTANT]
> Mira neither chooses nor checks content: only download what you have the right to get. TorLink and qBittorrent are independent projects.

## Turn on a downloader

The **Downloads** button on the left bar lists the downloaders:

- **TorLink**, turned on in one click: Mira installs Node.js and TorLink, checked, in its own folder. Its interface runs inside Mira.
- **qBittorrent**, for private trackers, which only accept known clients. **Install qBittorrent** uses the official installer, checked; Mira runs it with a profile of its own and hands it the magnet links and `.torrent` files you paste.

## Follow it from another device

On Windows and Mac, **Downloads** on another PC than Jellyfin's shows what happens over there: what is downloading, the shows you follow with their next episode, the last titles sorted. Type a title, **Search**, then **Download** on the version you want. **+** takes a magnet link. {since 0.9.34}

Once all of it has come, a big download is still checked piece by piece, which can take an hour on a slow disk: its line says **Checking…**, how much is checked and the time left. Let it finish: a pause or a restart may start part of it over. {since 0.9.35}

## Sorted by themselves

Finished downloads go into the library without you touching anything:

- films as `Title (Year)\Title (Year).mkv`;
- episodes into their show and season;
- anime into `Anime`.

Jellyfin is told, and a notice says when the title is in the library. Seeding stops as soon as a public torrent is done, and after 72 hours for a private one.

## Watch now

With qBittorrent on Jellyfin's PC, **Watch now** beside **Download** plays a film (or one episode) while it downloads. Mira fetches it in order, tries the next source by itself if one stays silent, and starts once the beginning is here. On the bar, the lighter part is what has arrived: you can't jump past it yet.

Close the player halfway and the download goes on into your library. **Stop and delete** in the notice is the only way it is deleted. On a series with a single missing episode, **Watch E4** does the same.

On the iPhone, a title still downloading comes first in **Movies** or **Shows**, with how far it is. Touch it, then **Play**: it starts once its beginning is here. For a season, Mira asks which episode. {since 0.9.34}

On Windows and Mac, a season still downloading is in its show, with how far it is. Choose it to see its episodes: press one that is ready to watch it, or pause and cancel the download from **⋮**. {since 0.9.35}

> [!PRIVACY]
> Jellyfin's PC joins the torrent's peers as soon as you click, before the film starts.

## From a title's page

- **Get E6–9** or **Get season 2** fetches missing episodes.
- **Follow…** fetches a series' new episodes as they air. {until 0.9.34}
- **Follow…** fetches a series' new episodes as they air (on Windows and Mac, in the **⋮** beside **Play**). {since 0.9.34}
- **Find a better version** replaces a file with a better one, after checking it: same length, readable.

From another device (Mac, iPhone, another PC), an administrator or a profile that **Can download** (see [Family & friends](family.md#can-download)) starts these on Jellyfin's PC through Mira's extension.

## Behind a VPN

If you use a VPN on the Jellyfin PC, qBittorrent goes only through it once Mira has seen it. When the VPN is off, downloads wait instead of going out without it. **Download without the VPN** lifts this, **Use the VPN** puts it back.

## What needs you

The Downloads page also gathers what Mira can't settle alone:

- **To replace**: files that [the check for damage](jellyfin.md#look-after-your-files-and-disks) found damaged. Choose **Find another version**, or **It's fine, keep it**.
- **To bring back**: the titles that were on a disk that died, to download again.

## Subtitles for a whole season

On a series' page, the subtitles button beside "x of y watched" takes a `.zip` or several files and puts each one on its episode. See [Subtitles](subtitles.md). {until 0.9.34}
On a series' page, **⋮** at the end of the line of its seasons, then **Add subtitles to Season 2…**, takes a `.zip` or several files and puts each one on its episode. See [Subtitles](subtitles.md). {since 0.9.34}
