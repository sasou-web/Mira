"""Pictures of the wiki (wiki/img) from a folder of captures of Mira, as wiki/figures.json describes them.

  python3 -I tools/site/wiki-images.py <captures>

[captures] is searched in depth for each figure's "from" (home-group.jpg, mac-home.jpg…, PNG, JPEG or WebP, never a
"-hover" one), cut to its "crop" (left, top, right, bottom, from 0 to 1) and written as WebP at its "size" and at half
of it, for the page to choose from: wiki/img/<figure>-<device>.webp and wiki/img/<figure>-<device>-half.webp. A picture
no figure asks for any more is removed. A size that would distort the capture or enlarge it is refused.
"""
import json
import sys
from pathlib import Path
from PIL import Image

if len(sys.argv) != 2:
    raise SystemExit("usage: python3 -I tools/site/wiki-images.py <captures>")
source, out = Path(sys.argv[1]), Path("wiki/img")
wanted = set()
total = 0
out.mkdir(exist_ok=True)
for name, figure in json.loads(Path("wiki/figures.json").read_text("utf-8")).items():
    for device, shot in figure.items():
        if device in ("layout", "credit"):
            continue
        found = [p for p in sorted(source.rglob(f"{shot['from']}.*")) if p.suffix in (".png", ".jpg", ".jpeg", ".webp")]
        if not found:
            raise SystemExit(f"{shot['from']}: no capture in {source}")
        image = Image.open(found[0]).convert("RGBA")
        image = Image.alpha_composite(Image.new("RGBA", image.size, "black"), image).convert("RGB")
        if "crop" in shot:
            left, top, right, bottom = shot["crop"]
            image = image.crop((round(left * image.width), round(top * image.height), round(right * image.width), round(bottom * image.height)))
        width, height = shot["size"]
        if width > image.width or abs(image.height * width / image.width - height) > 2:
            raise SystemExit(f"{name}, {device}: {width} × {height} asked, {image.width} × {image.height} there, so {width} × {round(image.height * width / image.width)}")
        for suffix, size in (("", (width, height)), ("-half", (width // 2, height // 2))):
            path = out / f"{name}-{device}{suffix}.webp"
            image.resize(size, Image.LANCZOS).save(path, quality=82, method=6)
            wanted.add(path)
            total += path.stat().st_size
for path in out.glob("*.webp"):
    if path not in wanted:
        path.unlink()
print(f"{len(wanted)} pictures, {total // 1024} KB")
