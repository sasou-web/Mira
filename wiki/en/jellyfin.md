---
title: Set up Jellyfin
short: Set up Jellyfin
description: Let Mira install Jellyfin on a Windows PC, name your videos so Jellyfin recognises them, and get the server ready for your other devices.
platforms: Windows (server PC)
---

Jellyfin is the server: it keeps your films and series, their artwork and everyone's progress. Mira is the player. Jellyfin runs on one computer that stays on; Mira runs on every device you watch on.

Already have Jellyfin 10.9 or later? Skip to [Get the server ready](#get-the-server-ready).

## Let Mira install Jellyfin

On the Windows PC that will keep your videos, in Mira's sign-in screen, choose **Install Jellyfin**, then:

1. **Videos folder**: `Videos\Jellyfin` by default, or another one with **Browse** (a storage drive, for example). Mira creates **Movies**, **Shows** and **Anime** in it.
2. **Username** and **password**: they become Jellyfin's administrator account.
3. **Install**. Mira downloads Jellyfin's official installer from `repo.jellyfin.org`, checks its SHA-256 against the one Jellyfin publishes, and runs it. Windows asks for permission once: Jellyfin installs for the whole PC, as a service that starts with Windows.

Choose a folder outside OneDrive: your films would go online and fill it up. Mira never proposes one inside, and refuses it. {since 1.0.0}

Mira then fills in Jellyfin's first-run wizard: your administrator account, three libraries (Movies, Shows, Anime), access from the Internet turned off. Then it signs you in.

Jellyfin is already installed on this PC, but you never went through its first pages? **Install Jellyfin** finishes that too, without installing it again.

> [!TIP]
> If Jellyfin's installer shows "Could not start the Jellyfin Server service", choose **Ignore**. The service usually starts right after, and Mira carries on as soon as Jellyfin answers.

Jellyfin's service runs as Windows' **Network Service** account, which cannot read your personal folders. Mira gives it read access to Movies, Shows and Anime, and nothing else in the folder you chose. It may also create its own files there (each title's NFO and pictures, so that a reinstalled Jellyfin finds everything again) and change only those, never a video.

## Name your videos

Jellyfin finds the title, poster and summary of each video from its folder and file name. Put one folder per film, one folder per series with a folder per season:

```text
Movies\Spirited Away (2001)\Spirited Away (2001).mkv
Shows\Arcane\Season 01\Arcane - S01E03.mkv
Anime\Frieren\Season 01\Frieren - S01E01.mkv
```

> [!IMPORTANT]
> A series always needs its own folder. An episode put straight into **Shows** or **Anime** belongs to no series for Jellyfin, so it shows nowhere in Mira.

The year in brackets avoids mix-ups between films of the same name. Subtitle files next to a video, with the same name and a language (`Spirited Away (2001).en.srt`), are found too.

New files appear after Jellyfin's next scan. **Refresh** in Mira's library asks Jellyfin to scan right away (administrator account).

> [!NOTE]
> Copy or move videos into these folders with File Explorer: they take the folder's access rights. A file moved by another program can keep the rights of its old folder and stay invisible to Jellyfin; copy it with File Explorer instead.

## Get the server ready

On the PC that runs Jellyfin, signed in with Jellyfin's administrator account, open the guide (**?** on the left, or <kbd>F1</kbd>). The **Mira on your iPhone** card ticks what is ready and numbers what is left:

- **Mira's extension on Jellyfin**: it serves your party link, guests without an account, automatic subtitles and a few other features.
- **Windows Firewall**: lets your devices reach Jellyfin, on its port only, from your home network and Tailscale, never on a public network. If Windows counts your home Wi-Fi as public, **Make it private** changes it (only at home: a café's network must stay public).
- **Away from home (optional)**: Tailscale on this PC.
- **From power-on**: Jellyfin starts with Windows, before anyone signs in, and restarts after an error.

**Set everything up** does all that Mira can, with a single Windows permission, then gives the address to type on your other devices. **Close Jellyfin to the network**, under the steps, removes Mira's firewall rule; **Set everything up** puts it back.

### Without Mira for Windows

With a Mac (Mira 0.9.6 or later), signed in with Jellyfin's administrator account: **Settings → Server → Jellyfin → Install**. Mira checks the extension's signature first, then Jellyfin restarts for a few seconds, only once nobody is watching.

It then follows each new version of Mira when you open Mira with that account.

Otherwise, to add Mira's extension from Jellyfin's web page:

1. **Dashboard → Plugins → Repositories → +**, name `Mira`, URL:
   ```text
   https://github.com/sasou-web/Mira/releases/latest/download/jellyfin-manifest.json
   ```
2. **Catalog** → **Mira** → **Install**, then restart Jellyfin (**Dashboard → Restart**).

Jellyfin then updates the extension with each version of Mira. With a Windows PC, prefer **Set everything up**, and with a Mac its **Install** button: Mira checks the extension's signature before installing it.

## Keep Jellyfin safe

In Mira for Windows, on the Jellyfin PC: **Settings → Server → Jellyfin → Jellyfin on this PC** shows its version and last backup (Jellyfin 10.11 or later).

- **Back up now** makes Jellyfin's built-in backup: accounts, everyone's progress, libraries, artwork and settings, not your videos. Mira can copy each backup to another drive (**Copy also to**) and keeps the three most recent there. It reminds you after 30 days without one.
- When a newer Jellyfin comes out, Mira says so once. **Update Jellyfin** backs up first, downloads the official installer, checks it, then Windows asks for permission. It is refused while someone is watching.

> [!WARNING]
> A backup holds the sign-in tokens of your devices. Keep it in a folder of your own, never a shared one.

To restore one: install Jellyfin (same version or later), copy `jellyfin-backup-<date>.zip` into `C:\ProgramData\Jellyfin\Server\data\backups`, open `http://127.0.0.1:8096` → **Dashboard → Backups**, and restore it.

## Look after your files and disks

On the Jellyfin PC, with the administrator account, Mira for Windows can watch over what holds your library.

- **Settings → Server → Jellyfin → Disk health**: **Turn on**, and Mira asks each disk how it is doing, then warns you on Home before one gives up, while there is still time to copy it. It installs smartmontools, a free tool, from GitHub. Some USB enclosures say nothing about their disk.
- **Settings → Server → Library care → Check files for damage** reads each video through, at night between 1:00 and 7:00, and again every three months. A damaged one waits in **Downloads → To replace**. Nothing is ever deleted without you.
- **When a disk no longer answers**, Mira still has the list of what it held and asks: **It's only unplugged**, or **It's gone for good**. In the second case, **Bring them back** lists its titles so you can download them again.

## Skip buttons on every episode

**Settings → Server → Library care → Find intros and credits** (administrator) adds the Intro Skipper plugin to Jellyfin. It listens to the episodes of each season to find what repeats, and the player then offers [Skip intro and Skip credits](player.md#intros-credits-and-the-next-episode).

## Move to another server

New PC, or a NAS? **Settings → Server → Jellyfin → Move to another server** (Windows and Mac, administrator) carries over what everyone did: accounts, watched titles, progress, favorites and the collections you made.

1. Install Jellyfin on the new machine and give it the same videos. Let its scan finish.
2. In Mira, still signed in to the old server, click **Move…**, choose the new one and sign in as its administrator.
3. Check what will be carried, then start.

Libraries, Jellyfin's settings and passwords are not carried over. Nothing changes on the old server, so you can go back to it.
