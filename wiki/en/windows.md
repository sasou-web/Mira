---
title: Install on Windows
short: Windows
description: Download Mira for Windows, get past SmartScreen, add the video engine and keep Mira up to date.
platforms: Windows 10, Windows 11
---

## Download

The [latest release](https://github.com/sasou-web/Mira/releases/latest) has three files for Windows. One is enough.

| File | For |
| --- | --- |
| [Installer](https://github.com/sasou-web/Mira/releases/download/v__VERSION__/Mira-__VERSION__-win-x64-setup.exe) | Most people. Installs Mira for your Windows account only, without administrator rights, with a Start menu shortcut. |
| [Portable](https://github.com/sasou-web/Mira/releases/download/v__VERSION__/Mira-__VERSION__-win-x64-portable.exe) | One file that runs as it is. Keep it in a folder of its own, like `Documents\Mira`: it creates its `data` folder next to itself. |
| [Zip](https://github.com/sasou-web/Mira/releases/download/v__VERSION__/Mira-__VERSION__-win-x64.zip) | The whole application folder. Extract the entire `Mira` folder somewhere you can write, never just `Mira.exe`. |

The .NET runtime is included: there is nothing else to install.

The installer has one page: tick a desktop shortcut if you want one, or **Change…** the folder, then **Install** and **Open Mira**. {since 1.0.0}

## With winget

If you like the command line, one line in **Terminal** or PowerShell replaces the download:

```powershell
winget install sasou-web.Mira
```

[winget](https://learn.microsoft.com/windows/package-manager/winget/) is Microsoft's package manager, already on Windows 11 and most Windows 10 PCs. It takes the same installer from the release and checks its SHA-256 before running it. A new version can take a few days to reach winget: Mira doesn't wait for it and [updates itself](#updates). `winget uninstall sasou-web.Mira` removes it and keeps your settings.

## If Edge holds the download

Microsoft Edge may hold the file: "Mira-…-setup.exe isn't commonly downloaded". That comes from the missing signature too, not from what the file contains. Chrome and Firefox don't ask anything.

1. In Edge's **Downloads** list, point at the file, then choose **…** → **Keep**.
2. In the window that opens, open the arrow beside **Delete** (**Show more** in some versions) and choose **Keep anyway**.
3. Back in the list: **Open file**.

## Get past SmartScreen

Mira's Windows files are not code-signed yet, so Windows SmartScreen may say "Windows protected your PC". Click **More info**, then **Run anyway**. You can check first that your file is the published one: each file has a `.sha256` next to it in the release.

```powershell
Get-FileHash .\Mira-__VERSION__-win-x64-setup.exe -Algorithm SHA256
```

The value must match the one in the `.sha256` file. More ways to check, and why Windows warns: [Verify your download](verify.md).

## If Smart App Control blocks Mira

Some Windows 11 PCs have a second protection, **Smart App Control**. It blocks apps that are not signed and that Microsoft doesn't know yet, and it has no **Run anyway** button: [Microsoft offers no way to let a single app through](https://support.microsoft.com/topic/what-is-smart-app-control-285ea03d-fa88-4d56-882e-6698afdb7003). It can block Mira the first time, or a later update of it.

To see whether yours is on: **Windows Security → App & browser control → Smart App Control settings**. In **Evaluation**, it watches and blocks nothing.

You then have two choices:

- **Leave it on** and use Mira on another device: a Mac, an iPhone, or a PC without it.
- **Turn it off.** This lowers the protection of the whole PC, for every app, not just for Mira, and older versions of Windows can't turn it back on without being reset. Only do it if you accept that.

## First start

1. Open Mira. The first time, a welcome screen explains what Jellyfin and Mira each do.
2. Mira looks for Jellyfin on this PC, on your home network and on your Tailscale devices, and fills in the address it finds. Enter your Jellyfin username and password, then **Sign in**. More in [Sign in to Jellyfin](sign-in.md).
3. No Jellyfin yet? Choose **Install Jellyfin**. See [Set up Jellyfin](jellyfin.md).

## The video engine

Mira plays with mpv. Its engine (31 MB) is not inside Mira's files: Mira downloads a precise build from mpv's Windows builds on SourceForge and checks its SHA-256 before using it.

- With the installer, leave **Download the mpv video engine** ticked.
- Otherwise, Mira offers it at the first playback, or in **Settings → Playback & subtitles → Picture and sound → Video engine**.
- Mira uses its own engine, even if mpv.net or Jellyfin MPV Shim is on the PC: theirs only serves until Mira's is there. You can also pick another 64-bit `libmpv-2.dll` in the same place.

## Updates

Mira updates itself. A few seconds after it opens, then every 6 hours, it asks GitHub for a new version, downloads it in the background, checks that it is signed by Mira with the announced size and SHA-256, and installs it when you close Mira. **Restart** in the notice installs it right away.

To stop the automatic check, turn off **Settings → General → Update automatically**. The **Check for updates** button stays.

Your settings and session live in the `data` folder and are never touched by an update.

## Mira by the clock

On the PC that runs Jellyfin, Mira also works for your other devices: it follows your series, downloads and keeps your library in order. When it has such work, closing its window puts it by the clock, near the time in the taskbar, instead of stopping it.

- Click its icon to bring the window back. Right-click it for the playback controls and **Quit Mira**, which really closes it.
- An update that is ready installs by itself after a few minutes by the clock, when nothing plays.
- **Settings → General → Open Mira when you sign in** brings Mira back there after a restart, without a window.

## Uninstall

**Settings → Apps → Mira**. The uninstaller asks before deleting your data (no by default), then lists what remains on the PC: Jellyfin if Mira installed it, the "Mira - Jellyfin" firewall rule, and Jellyfin's read access to your video folders. {until 1.0.0}

**Settings → Apps → Mira**. The uninstaller closes Mira if it's open, and the page this PC opened to the Internet for your guest links: those links stop working. It asks before deleting your data (no by default), then lists what remains on the PC and how to remove it: Jellyfin if Mira installed it, the "Mira - Jellyfin" firewall rule, Jellyfin's read access to your video folders, the disk health check and qBittorrent. {since 1.0.0}
