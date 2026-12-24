"""Images of the showcase site (site/img), « One take », from a folder of originals: WebP at the sizes the page asks for.

  python3 -I tools/site/images.py <originals>

<originals> holds, flat: windows-movies-1.jpg to -3 (the Movies page of Mira for Windows, scrolled a window at a time,
3600 × 2025), windows-film.jpg (the page of the film shown full screen), windows-player.png and windows-tracks.png (the
player's controls and its audio and subtitles panel, on a transparent ground), iphone-home, -movies, -film and -series
(1206 × 2622), still-<film>.jpg (the film's picture, 3840 × 2160), poster-<title>.jpg, profile-<name>.webp. Those of
2026-12-24 are in /mnt/project-files/site-maquettes-2026-12-24/sources/originals/.
Where each image goes on the page: site/js/film.js. The share cards come after, from the page (tools/site/share.mjs).
"""
import shutil
import sys
from pathlib import Path
import numpy
from PIL import Image, ImageOps

SOURCE = Path(sys.argv[1])
OUT = Path("site/img")
# The Movies page is 1440 points wide in the capture's own units; the film never shows what is above its second row.
MOVIES_TOP = 870
# The posters of the first screen are up to ~640 pixels wide on a 4K screen; the others stay small.
WIDE_POSTERS = {"akira", "in-the-mood-for-love", "paprika", "porco-rosso"}


def find(name):
    for ext in ("png", "jpg", "webp"):
        path = SOURCE / f"{name}.{ext}"
        if path.exists():
            return path
    raise SystemExit(f"{name}: not in {SOURCE}")


def save(image, name, width, quality):
    if image.width != width:
        image = image.resize((width, round(image.height * width / image.width)), Image.LANCZOS)
    image.save(OUT / f"{name}.webp", "WEBP", quality=quality, method=6)


def movies():
    """The three windows of the Movies page, one under the other, without the part the film never shows."""
    tiles = [Image.open(find(f"windows-movies-{n}")).convert("RGB") for n in (1, 2, 3)]
    page = Image.new("RGB", (tiles[0].width, sum(t.height for t in tiles)))
    y = 0
    for tile in tiles:
        page.paste(tile, (0, y))
        y += tile.height
    return page.crop((0, round(MOVIES_TOP * page.width / 1440), page.width, page.height))


def controls():
    """The player's controls without the title, the times, the progress and the group's pills: the page draws its own.
    The veil behind them is a vertical gradient there: each row takes the value of an empty column."""
    pixels = numpy.array(Image.open(find("windows-player")).convert("RGBA"))
    for left, top, right, bottom, empty in ((2860, 92, 3560, 200, 2700), (40, 1690, 900, 1800, 1500),
                                            (3200, 1690, 3560, 1800, 1500), (40, 1800, 3570, 1850, 20)):
        pixels[top:bottom, left:right] = pixels[top:bottom, empty:empty + 1]
    return Image.fromarray(pixels)


for old in OUT.rglob("*.webp"):
    old.unlink()
(OUT / "p").mkdir(parents=True, exist_ok=True)
page = movies()
save(page, "movies-2880", 2880, 80)
save(page, "movies-1920", 1920, 80)
film = Image.open(find("windows-film")).convert("RGB")
save(film, "film-3600", 3600, 82)
save(film, "film-1920", 1920, 82)
save(controls(), "player", 2880, 90)
save(Image.open(find("windows-tracks")).convert("RGBA"), "tracks", 1365, 92)
for still, widths in (("akira", (3840, 2560)), ("howl", (2560,))):
    picture = Image.open(find(f"still-{still}")).convert("RGB")
    for width in widths:
        save(picture, f"still-{still}-{width}", width, 82)
for screen in ("home", "movies", "film", "series"):
    capture = Image.open(find(f"iphone-{screen}")).convert("RGB")
    save(capture, f"iphone-{screen}-900", 900, 80)
    if screen in ("movies", "film"):  # on a phone, these two fill the screen
        save(capture, f"iphone-{screen}-1206", 1206, 82)
for poster in sorted(SOURCE.glob("poster-*.jpg")):
    title = poster.stem.removeprefix("poster-")
    picture = Image.open(poster).convert("RGB")
    width = 640 if title in WIDE_POSTERS else 480
    save(ImageOps.fit(picture, (width, width * 3 // 2), Image.LANCZOS), f"p/{title}", width, 80)
for profile in sorted(SOURCE.glob("profile-*.webp")):
    shutil.copyfile(profile, OUT / profile.name)
total = sum(f.stat().st_size for f in OUT.rglob("*.webp"))
print(f"{len(list(OUT.rglob('*.webp')))} images, {total / 1e6:.1f} MB")
