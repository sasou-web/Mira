---
title: Privacy
short: Privacy
description: What Mira sends, to whom and when. No account, no analytics, no telemetry.
platforms: Windows, Mac, iPhone
---

```figure privacy
Settings, Privacy: every connection Mira makes, with where it goes and a switch when it has one.
1. Where it goes | Your server, your own network, or a site by its name
2. The arrow | What is sent, and when
3. A switch | On every connection you can turn off
```

Mira has no account, no ads, no analytics and no telemetry. It talks to your Jellyfin server, and to a few services only when a feature needs them, each listed below. The code is open: [see for yourself](https://github.com/sasou-web/Mira).

> [!TIP]
> The same list is in the apps: **Settings → Privacy** on Windows, Mac and iPhone, each connection with what it sends and its switch, where it has one (the update check, Built-in Tailscale, and on Windows the check for a newer Jellyfin).

## Always

| Who | To | What |
| --- | --- | --- |
| Mira, every device | **your Jellyfin server** | your library, playback and progress, with your session's token in a header, never in an address (except the iPhone's player stream, which Apple's player cannot send otherwise) |
| Mira for Windows and Mac | **GitHub** (`api.github.com`) | the update check, at startup then every 6 hours: the request itself (your IP address, Mira's version), nothing else. Turn it off in **Settings → General → Update automatically** |

Before you sign in, Mira looks for Jellyfin on this computer, on your home network (Jellyfin's discovery question, never beyond your network) and on your Tailscale devices. Nothing identifying is sent; your password goes only to the address you sign in to.

## Only when you use a feature

| Feature | Contacts | What |
| --- | --- | --- |
| **Built-in Tailscale**, once you sign in to it | Tailscale's coordination servers and relays; your router (UPnP, NAT-PMP, PCP), asked to open a port for a direct connection rather than through a relay | like the Tailscale app: the account you chose, the device's name, its system and IP addresses, its public key. Videos stay end-to-end encrypted. No logs sent |
| **The mpv engine** (Windows) | SourceForge | the download of the engine, SHA-256 checked |
| **Installing or updating Jellyfin** (Windows) | `repo.jellyfin.org`, GitHub (winget's catalogue, once a day on the Jellyfin PC, off in **Settings → Privacy**) | the download, and whether a newer version exists |
| **Posters and summaries** of your library | TMDb and Jellyfin's other sources, from your server | the names and years of your titles. Set in Jellyfin's dashboard |
| **Discover** | TMDB, from your server | your server's IP address, your language and country, the genres you watch most, the numbers of the directors, actors and sagas of your films, of two films and a show you watched or liked lately, and the name and year of a title being downloaded |
| **Missing episodes and air dates**, once turned on | TheTVDB, from your server | each series' number at TheTVDB |
| **Find intros and credits**, once turned on | GitHub and jsDelivr, from your server | the download of the Intro Skipper plugin and its updates. Your episodes are analyzed on the server |
| **Disk health** (Windows), when you turn it on | GitHub | the download of smartmontools, checked. What your disks say stays on the PC |
| **Automatic subtitles** | OpenSubtitles, SubDL, from your server | the file's fingerprint and size, IMDb/TMDb ids, season, episode, title, year, language. Never the file's name |
| **Search for subtitles…** with another Jellyfin plugin | that plugin's service, from your server | what the plugin sends; Mira tells you before |
| **Your party link** through Tailscale Funnel | Tailscale's relays, then your guests | your guests' traffic to Mira's page, encrypted to your PC. Your PC's Tailscale name becomes public |
| **The home away from home**, once you connect it to Tailscale | Tailscale's API, from your server | the key you created there, to make your links and take a device back |
| **A home or a friend's server you joined by a link** | Tailscale's coordination servers and relays | the device's name, its system, its IP addresses and its public key. The person who invited you sees the device's name, its system, its public IP address and when it last connected |
| **Downloads** (Windows), once you turn a downloader on | the search sites, then the peers and trackers of what you download; your router, to open a port | what you search for, and what any BitTorrent client shows: your IP address and what you download |
| **Mira's extension** | GitHub, from your server | the check for its updates |
| **A trailer from the web**, at your click | the trailer's site (often YouTube), in your browser | what your browser sends (your IP address, the site's cookies). Mira loads nothing from it before your click and has no web view; a trailer kept on your server goes through it alone |
| **Your AniList or MyAnimeList**, once you connect it in Settings, on the **Anime lists** page | AniList or MyAnimeList, from your server (your list, its covers); the sign-in page in your browser; GitHub, once a week, for the table that says which anime a season is | the anime and episode you finish and the day, what you change (status, episodes, score), your server's IP address, your search when you choose an anime yourself. Never your files' names nor the rest of your library. **Disconnect** stops it at once |
| **Discord status** (Windows, Mac), on by default, off in **Settings → Discord & anime → Discord** | the Discord app on your computer, through its local channel; Discord then shows the card on your profile and fetches the poster from TMDB | what you choose in **Settings → Discord & anime → Discord**: title, episode, time, poster, buttons. Never your server's address, your Tailscale address or your account |
| **AltStore** (iPhone) | Apple, `miracinema.app`, GitHub | your Apple ID to Apple only, for the free certificate; Mira's source and app |

## On your devices

- Your Jellyfin password is never stored: only the session. Windows protects it for your account; Mac and iPhone keep it in the keychain (on iPhone, this device only, never in backups).
- Built-in Tailscale's keys and state are encrypted on the device. Its log stays there and holds no sign-in page.
- Nothing about you or your library is ever collected.

Full details, for each request: [SECURITY.md](https://github.com/sasou-web/Mira/blob/main/SECURITY.md).

## Report a problem

Found a security issue? Use **Security → Report a vulnerability** on [Mira's GitHub repository](https://github.com/sasou-web/Mira/security), never a public issue. Never post a token, a session file or a password anywhere public.
