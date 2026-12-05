# Screenshots

Two sets of screenshots live in the repository. Neither shows a personal account or a personal library.

## The README's captures (current)

`docs/screenshots/readme/` holds the captures at the top of the [README](../README.md): Mira for Windows (the real window) and Mira for iPhone (the simulator), each signed in to a real Jellyfin 12.1 whose library is a demonstration one (black placeholder videos with their TMDb artwork, `tools/banner/media.sh`). The Mac captures come from the Mac app's own gallery check (`src/Mira.Mac/Checks/Gallery.cs`, Avalonia under a virtual display on Linux), against the same kind of server.

| Mira for Windows | |
| --- | --- |
| ![Home](screenshots/readme/windows-home.jpg) | ![All films, with filters](screenshots/readme/windows-films.jpg) |
| ![A film's page](screenshots/readme/windows-film.jpg) | ![A series and its episodes](screenshots/readme/windows-series.jpg) |
| ![The player](screenshots/readme/windows-player.jpg) | ![Subtitles](screenshots/readme/windows-subtitles.jpg) |

| Mira for Mac | |
| --- | --- |
| ![A film's page](screenshots/readme/mac-film.jpg) | ![Films filtered by picture, rating and language](screenshots/readme/mac-filters.jpg) |

| Mira for iPhone | | | | |
| --- | --- | --- | --- | --- |
| ![Home](screenshots/readme/iphone-home.jpg) | ![A film](screenshots/readme/iphone-film.jpg) | ![A series](screenshots/readme/iphone-series.jpg) | ![Films](screenshots/readme/iphone-movies.jpg) | ![Watch together](screenshots/readme/iphone-together.jpg) |

They are made by the [`gallery.yml`](../.github/workflows/gallery.yml) workflow (**Run workflow**, `en` or `fr`), from a branch other than `main`: its `windows`, `iphone` and `mac` jobs capture, and the captures are committed to that branch and reach `main` through its pull request. `windows-player.jpg` is the one exception: it comes from a release banner's shot of the player (`MIRA_GALLERY_BANNER`), redone by hand. `header.jpg` and `header-fr.jpg` are the README's banner (`tools/readme/header.mjs`). Last refreshed on 2026-12-04, after the design system and the player and library work of 0.9.19; the iPhone's on 2026-12-05 (`iphone_only`, the series page's missing episodes fixed). A capture named `*-failed` (taken when a step of `testGallery` goes wrong, shown in the log as `MIRA-PREVIEW`) is never committed. The `commit` job takes whatever the apps captured, so one failing app keeps its earlier captures.

Not captured yet: Settings (Family & profiles, Friends & guests, Security, Discord, Privacy), couch mode, Downloads, a season's subtitles, the chapter list, Random and recent searches. Add them through `gallery.yml`; never draw or edit a capture by hand.

## The offline demo gallery (0.7.5)

`docs/screenshots/01-home.png` to `14-login.png` are older: Mira for Windows 0.7.5 rendered from its built-in made-up catalog (`--demo`), with no server. They show the interface of that version, not today's; they stay as the record of the demo and are no longer linked from the README.

To make them again on Windows with the .NET 10 SDK:

```powershell
./tools/capture-gallery.ps1
```

The script creates a new profile under `.artifacts`, starts Mira with `--demo --public-gallery` and contacts no server. It copies the numbered captures to `docs/screenshots`, couch mode's (`25-couch*`) included ([TESTS.md](TESTS.md)).
