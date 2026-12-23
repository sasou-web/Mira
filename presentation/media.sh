#!/bin/bash
# The presentation video's library: the README's (tools/banner/media.sh), and the open film the player shows, Charge
# (Blender Studio, 2022, CC BY 4.0), with a few audio and subtitle tracks to choose from, in a library of its own.
#   presentation/media.sh <folder>
set -euo pipefail
ROOT="$(mkdir -p "${1:?folder}" && cd "$1" && pwd)"
HERE="$(cd "$(dirname "$0")" && pwd)"
work="$(mktemp -d)"
"$HERE/../tools/banner/media.sh" "$ROOT"
# Spirited Away stays in the library, so that Discover does not suggest it; its page is never shown.
cd "$work"
curl -fsSL --retry 3 -o charge.mp4 https://github.com/lakson-llc/kyte-demo-media/releases/download/v1/charge.mp4
for l in en fr ja es; do printf '1\n00:00:01,000 --> 00:00:02,000\n…\n' > "$l.srt"; done
ffmpeg -loglevel error -y -i charge.mp4 -i en.srt -i fr.srt -i ja.srt -i es.srt \
  -map 0:v:0 -map 0:a:0 -map 0:a:0 -map 0:a:0 -map 1 -map 2 -map 3 -map 4 -c copy -c:s srt \
  -metadata:s:a:0 language=eng -metadata:s:a:1 language=fre -metadata:s:a:2 language=jpn -disposition:a 0 -disposition:a:0 default \
  -metadata:s:s:0 language=eng -metadata:s:s:1 language=fre -metadata:s:s:2 language=jpn -metadata:s:s:3 language=spa -disposition:s 0 out.mkv
mkdir -p "$ROOT/Shorts/Charge (2022)"
mv out.mkv "$ROOT/Shorts/Charge (2022)/Charge (2022).mkv"
ffprobe -v error -show_entries format=duration:stream=codec_type,codec_name,width,height,r_frame_rate -of compact "$ROOT/Shorts/Charge (2022)/Charge (2022).mkv"

# Two episodes with an opening, an ending and subtitles, for the player on an episode.
for name in "Cyberpunk Edgerunners S01E03" "Cyberpunk Edgerunners S01E04"; do
  from="$(find "$ROOT/Séries" -name "$name.mkv" | head -1)"; [ -n "$from" ] || continue
  printf ';FFMETADATA1\n[CHAPTER]\nTIMEBASE=1/1\nSTART=0\nEND=75\ntitle=Cold open\n[CHAPTER]\nTIMEBASE=1/1\nSTART=75\nEND=165\ntitle=Opening\n[CHAPTER]\nTIMEBASE=1/1\nSTART=165\nEND=720\ntitle=Part A\n[CHAPTER]\nTIMEBASE=1/1\nSTART=720\nEND=1290\ntitle=Part B\n[CHAPTER]\nTIMEBASE=1/1\nSTART=1290\nEND=1380\ntitle=Ending\n' > ch.txt
  cp "$from" in.mkv
  ffmpeg -loglevel error -y -i in.mkv -i ch.txt -i en.srt -i fr.srt -map 0:v:0 -map 0:a:0 -map 0:a:0 -map 2 -map 3 -map_metadata 1 -map_chapters 1 -c copy -c:s srt \
    -metadata:s:a:0 language=jpn -metadata:s:a:1 language=eng -metadata:s:s:0 language=eng -metadata:s:s:1 language=fre ep.mkv && mv ep.mkv "$from"
done
