# Mira user guide

Mira plays the films and series of your [Jellyfin](https://jellyfin.org) server: **Mira for Windows** (the reference app), **Mira for Mac** (Apple silicon, macOS 15 or later) and **Mira for iPhone** (installed with AltStore). Mira's extension for Jellyfin adds what Jellyfin alone does not have: your party link, the home and its profiles, friends invited by a link, automatic subtitles. There is no Android app, and Mira in the browser was retired on 2026-11-05.

This page walks through Mira from the start, one task at a time. Each topic has a longer page on the wiki, [wiki.miracinema.app](https://wiki.miracinema.app/), with every option; the words in **bold** are the ones you see in the app.

## The two pieces: Jellyfin and Mira

- **Jellyfin** is the server: it keeps your videos on one computer (often a PC that stays on) and serves them to your devices.
- **Mira** is the player: it shows the library and plays the videos, on that PC and on your other devices.

You need one Jellyfin, 10.9 or later. If you have none, Mira for Windows installs it for you.

## Getting started

### On Windows

1. Download `Mira-x.y.z-win-x64-setup.exe` from the [latest release](https://github.com/sasou-web/Mira/releases/latest) and run it. Windows may warn about an unknown publisher (Mira's files are not signed yet): **More info → Run anyway**. [How to verify the file](https://wiki.miracinema.app/verify/).
2. The welcome screen explains Jellyfin and Mira, then offers two ways:
   - **No server yet: Mira installs Jellyfin on this PC**. Mira installs Jellyfin, creates `Movies`, `Shows` and `Anime` in `Videos\Jellyfin` (or a folder you pick), sets Jellyfin up with your account and signs you in. Windows asks for permission once.
   - **Connect to a server**. Mira looks for Jellyfin on this PC, on your home network and on Tailscale and offers what it finds. You can also type an address: `192.168.1.42`, `nas:8096` or the address of Jellyfin's web page all work.
3. Put your videos in the library folders. **Where do my videos go?** (Help, the **?** on the left bar, or **F1**) shows each folder with **Open**, and examples of names Jellyfin recognises: `Movies\Title (Year)\Title (Year).mkv`, `Shows\Show\Season 01\Show - S01E02.mkv`.
4. The first time you play something, Mira offers to install its video engine, mpv (31 MB, checked before use). An mpv already installed with mpv.net or Jellyfin MPV Shim is reused.

Mira then updates itself: it checks at startup and every 6 hours, and installs the new version when you close it (**Restart** installs it at once).

### On the Mac

Open `Mira-x.y.z-mac-arm64.dmg`, drag Mira to Applications, and allow it once (it is not signed by Apple). Or with Homebrew: `brew install --cask sasou-web/mira/mira`. The Mac app follows the Windows one screen by screen; what only Windows does (installing Jellyfin, managing Jellyfin's PC, downloads) is said below. [Mac guide](https://wiki.miracinema.app/mac/).

### On the iPhone

Mira for iPhone is installed with AltStore Classic and your free Apple ID; the PC that runs Jellyfin refreshes it each week. Its own player has Picture in Picture and AirPlay. Away from home, its **Built-in Tailscale** replaces the Tailscale app. Step by step: [iPhone guide](https://wiki.miracinema.app/iphone/).

From Mira for Windows on Jellyfin's PC, **Help → Mira on your phone** ticks what is ready and numbers what is left (Mira's extension, the firewall, Tailscale, Jellyfin starting with Windows). **Set everything up** does all of it with one Windows permission, then gives the address to type on the iPhone, or a QR code.

## Watching

- **Home** opens on a banner that mixes the first two titles you are watching with the latest additions, then **Continue watching** (the latest first, one card per show), **Your favorites**, your collections and your library's rows. **Movies**, **Shows**, **Your library** and **Search** are on the left bar (**Ctrl + K** to search).
- **Random**, next to **Favorites** on Movies, Shows and Your library, opens the page of a title drawn among those of the page, with its filters: for the evenings you don't know what to watch. Nothing plays until you choose.
- **Search** finds titles, people, collections and studios. On Windows and Mac, your last eight searches wait under the field: a click searches again, right-click removes one, **Clear** removes them all. An episode found by a search opens its show at the right season, its tile marked **YOUR SEARCH**.
- A title's page shows the picture quality (“4K · HDR10”), when it ends if you start now, up to twelve actors (a name shows their titles), extras (making-of, openings and endings), and for a series its seasons and episodes. A series' poster shows how many episodes you have left.
- A title in a collection shows the whole collection in your order, with **THIS TITLE** at its place, **UP NEXT** on the next one to watch and “4 of 9” after its name; the row's name opens the collection's page. A collection grouped as one card in the library shows its titles one by one again under a filter, **Favorites** or a sort by rating or length.
- **Play** resumes a few seconds before where you stopped (5 s by default); on the iPhone, a tap on a **Continue watching** card resumes too (a long press offers **View show** and **Play from the beginning**). With **Play episodes back to back**, the next episode starts after a 10-second countdown over the end credits; **Cancel** beside it stays on the episode, on the three apps.
- **Skip intros and recaps** (Settings → Playback & subtitles) skips them without a key; otherwise **S** or the **Skip intro** button. They come from Jellyfin's segments (10.10 and later) or the file's chapters.
- Right-click (or long press on the iPhone) a poster: mark as watched, add to favorites, **Add to collection…**, remove from **Continue watching** (with **Undo**).
- Your audio and subtitle languages, the tracks you chose for each show and **Skip intros and recaps** follow your account to your other devices.

### The player (Windows and Mac)

The controls hide after a few seconds without movement. **⋮** holds quality, the sleep timer (15, 30, 60, 90 or 120 minutes, or the end of the episode), **Invite** (a Watch together group of what plays, from where it is, its link copied), audio and subtitle offsets and information. The volume goes up to 200% for quiet files. **I** shrinks the video into a mini player that you drag to a corner, and the library stays usable; the next episode and **S** work there as in full size.

- The bar is thinner over the passages Mira can skip (intro, recap, end credits); pointing at one says it and where it ends (“Intro · until 2:35”).
- When the file names its chapters, a click on the chapter's name above the time lists them all with where each starts (on the iPhone: ⚙ → **Chapters**).
- **Quality → Automatic** measures the connection away from home and follows it during the film: if it weakens, Mira reopens the film where it is at a lower quality and says so over the video.

Shortcuts: **Space** or **K** play / pause · **← / →** −10 / +10 s · **Shift + ← / →** −1 / +1 min · **Page Up / Page Down** previous / next chapter (**fn ↑ / fn ↓** on a Mac keyboard) · **↑ / ↓** volume · **F** or double-click full screen · **I** mini player · **M** mute · **N** / **P** next / previous episode · **E** the season's episodes · **S** skip intro or credits · **Esc** closes a menu, leaves full screen, then shrinks the video. More on the [player page](https://wiki.miracinema.app/player/).

### Couch mode (Windows and Mac)

For a PC or Mac plugged into the TV: **Settings → General → Couch mode**. Mira goes full screen, draws everything larger and always shows where you are. The arrow keys move, **Enter** opens, **Esc** or **Backspace** goes back. With a game controller: **A** opens, **B** goes back, **Y** searches, **LB** and **RB** change page. In the player on Windows, **Menu** (☰) opens audio and subtitles, then **LB** and **RB** go to the episodes and **⋮** (quality, sleep timer). A TV remote works too through an HDMI-CEC adapter. When a controller is plugged in, Mira offers couch mode once.

## Subtitles

- In the player, the audio and subtitles menu lists the file's tracks by language, **Off**, then **Load a file…** and **Search…**. With **Keep loaded subtitles on Jellyfin** (Settings → Playback & subtitles, on by default), a file you load is sent to Jellyfin, so your other devices offer it too. **Look**, beside the Subtitles title, sets how they look: six looks in a click, the size, and **Customize** for the font, the color, the outline and the background. The film changes as you choose.
- **Search…** asks the subtitle sources set on Jellyfin and says first what goes to that service.
- **A whole season at once** (Windows, Mac): on a series' page, the subtitles button beside “x of y watched” takes a `.zip` or several files. Mira puts each file on its episode from its name (`S01E03`, `E03`, `- 03`); a file it cannot place shows in orange with a list to choose its episode. **Keep 12 on Jellyfin** sends them one by one.
- **Automatic subtitles** (Jellyfin administrator, **Settings → Server → Library care**): Mira's extension looks for subtitles in your languages for each new film or episode, by itself, once a minute and never while someone is watching. It uses OpenSubtitles.com and SubDL, takes only a subtitle that fits the file, and can realign one made for another release. **Settings → Privacy** lists what goes to these services.
- Size, colour and background of subtitles: **Settings → Playback & subtitles**, with a preview.

The [subtitles page](https://wiki.miracinema.app/subtitles/) has the details.

## Your people

Settings → **Family & friends**. Three ways to share your Jellyfin, from the closest to the furthest:

### Family: one password for the home

For the people who live with you. **Settings → Family & friends → Family**: turn the home on and choose its password. Each person you add is a profile, a Jellyfin account of its own (with its own progress), with an optional 4-digit PIN.

On a new device, Mira asks for the home's password once, then shows **Who’s watching?**: each person taps their profile. After that, Mira opens straight on the last profile used on that device; switch from your picture at the bottom of the left bar (<kbd>Ctrl</kbd> + <kbd>P</kbd>, <kbd>⌘</kbd> + <kbd>P</kbd> on the Mac, a long press on the Settings tab on the iPhone). On a device everyone shares, turn on **Ask every time Mira opens** at the bottom of **Who’s watching?** to see the profiles at every opening. A home link (**Add a device**) brings a device in from anywhere, without typing an address; it works once and ends after 48 hours.

- **Can download**: a profile allowed to download gets every download option (missing episodes, **Follow…**, **Find a better version**) and may keep subtitles on Jellyfin, without administering Jellyfin.
- **An administrator** can be a profile too, but only with a PIN, so that the home's password alone never opens your server. Five wrong PINs lock a profile for 5 minutes, an administrator's for an hour.
- The home's devices are listed in the same place, with a way to remove each one.

### Friends

**Settings → Family & friends → Friends**:

- **Invite a friend…** gives a friend an account of their own that sees only the libraries you choose.
- **Invite a friend with a link** makes a short link (`miracinema.app/join#…`). Your friend opens it on a device with Mira: no address, no password, no Tailscale account. Their device then waits until you **Let in** (or **Refuse**) it in Mira. The link works once and ends after 48 hours.
- **Your party** is a link that stays the same: whoever opens it lands in your **Watch together** group, even without an account. Guests are listed under the link; **Take back** removes one at once.

### Watch together

On a title's page, **Watch together → Create a group and invite…**, or from a film already playing, **⋮ → Invite**. Pause, seek, next episode: everyone follows, on Windows, Mac and iPhone, and each device quietly keeps in step with the group while it plays. A **Cancel** of the next-episode countdown holds the whole group on the episode. [Watch together page](https://wiki.miracinema.app/together/).

## Away from home

At home, Mira reaches Jellyfin on your network. Away, it goes through **Tailscale**, a free private network between your devices: Jellyfin then accepts your Tailscale devices, and the rest of the Internet sees nothing.

- On a computer without the Tailscale app, **Built-in Tailscale** joins your Tailscale network as one more device: **Sign in to Tailscale** at sign-in, then **Settings → Family & friends → Away from home** shows its state. **Sign out of Tailscale** erases its keys.
- For the home and friends' links, the administrator sets up **Away from home** once with a guide: one step per screen, each with the button that opens the right Tailscale page. Mira then checks that the home's devices reach Jellyfin and nothing else.
- Your party link goes through Tailscale Funnel, which opens only Mira's page to the Internet, never the rest of Jellyfin.

[Away from home page](https://wiki.miracinema.app/away/).

## Security

**Settings → Server → Security** (Jellyfin administrator, Windows and Mac) says in one banner whether something needs fixing:

- the accounts that open **without a password**, and your own password if it is short;
- **Your server**: whether Jellyfin is open to the whole Internet, with the devices that came from outside lately, and a plan (**Make these 2 changes**) that closes it to everything but your home network and Tailscale;
- for an account without a password, Mira can set a long one nobody has to remember: that person then gets in with a code from a device already signed in, or through the home.

Jellyfin's firewall rule on Windows is limited to private networks; **Make it private** fixes a network Windows thinks is public.

## Downloads (Windows, on Jellyfin's PC)

The **Downloads** button on the left bar lists the downloaders:

- **TorLink**, turned on in one click (Mira installs Node.js and TorLink, checked, in its own folder). Its interface runs inside Mira.
- **qBittorrent**, for private trackers, which only accept known clients: Mira installs it when asked (official installer, checked), runs it with a profile of its own, and hands it the magnet links and `.torrent` files you paste.

Finished downloads are sorted into the library by themselves: films as `Title (Year)\Title (Year).mkv`, episodes into their show and season, anime into `Anime`. Jellyfin is told, and a notice says when the title is in the library. Seeding stops as soon as a public torrent is done, and after 72 hours for a private one.

From a title's page, **Get E6–9** or **Get season 2** fetches missing episodes, **Follow…** fetches a series' new episodes as they air, and **Find a better version** replaces a file with a better one (checked: same length, readable). From another device (Mac, iPhone, another PC), an administrator or a profile that **Can download** starts these on Jellyfin's PC through the extension.

Mira neither chooses nor checks content: only download what you have the right to get. TorLink and qBittorrent are independent projects.

## Discord

**Settings → Discord & anime → Discord** (Windows and Mac): while you watch, your Discord profile can show what plays, with its poster, as Discord does for games. It is on by default and talks only to the Discord app on this computer, never to a Discord server. The left side shows the card your friends would see; you choose what it carries; **Hide on Discord** in a title's **…** keeps that title off it, and the player's **⋮** hides your status for now. Without the Discord app, Mira stays silent.

## Privacy

Mira has no account, no ads and collects nothing. **Settings → Privacy** lists every connection Mira makes besides your Jellyfin (the update check on GitHub, Tailscale if you sign in, subtitle sources, Discord on this computer…), each with its switch. The full list: [SECURITY.md](../SECURITY.md) and the [privacy page](https://wiki.miracinema.app/privacy/).

## When something goes wrong

- **Jellyfin isn’t answering**: a badge in the title bar says so, with **Retry**; Mira tells you once it answers again. If the router gave Jellyfin's PC another address, Mira finds it again by itself.
- **Can't play this**: the message says why when Jellyfin's log tells it.
- **Help → Export a report** (on the iPhone: **Settings → Share a report for a problem**) makes a file to send with a bug report: system version, graphics card, the last playbacks (what kind of file, never its name or path), errors and freezes. After a crash or a long freeze, Mira offers it at the next start.
- **Mira's extension updated**: Jellyfin loads the new version only once it restarts. An administrator's Mira (Windows, Mac) restarts it for a few seconds as soon as nobody is watching, and otherwise says so once, with **Restart now**.
- [Troubleshooting](https://wiki.miracinema.app/troubleshooting/), [FAQ](https://wiki.miracinema.app/faq/), and help on [Discord](https://discord.miracinema.app).

## Where Mira keeps its files

- **Windows**: the `data` folder beside `Mira.exe` holds the settings, the library cache, the progress waiting to be sent, the session (protected for this Windows account), and Built-in Tailscale's encrypted state. To move a portable Mira, copy its whole folder.
- If an account's cache is damaged (power cut), Mira sets it aside as `library-….db.bad-<date>` and builds a new one; progress not yet sent is lost.
- Images take at most 1 GB on disk.

## For developers

Building, tests and the code's layout are in the [README](../README.md#build), [TESTS.md](TESTS.md) and [ARCHITECTURE.md](ARCHITECTURE.md); the checks on real devices in [RECETTE.md](RECETTE.md).
