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
