#!/bin/sh
# A film as Mira's extension hands one that is still downloading to the iPhone (Mira.Jellyfin LivePlay, LiveCommand.Convert,
# the same muxer flags), for the stand-in Jellyfin of the iPhone's tests (mock-jellyfin.mjs), which cuts it into segments:
# one fMP4, a fragment at each keyframe. By ffmpeg (FFMPEG, else the one on the PATH).
#   tools/ios/live.sh <video> <file.mp4>
set -eu
"${FFMPEG:-ffmpeg}" -nostdin -loglevel error -y -i "$1" -map 0:v:0 -map 0:a:0 -c:v copy -c:a aac -ac 2 -b:a 192k \
  -copyts -start_at_zero -avoid_negative_ts disabled -movflags +frag_keyframe+delay_moov+default_base_moof+frag_discont -f mp4 "$2"
echo "$2: $(wc -c < "$2" | tr -d ' ') bytes"
