#!/bin/bash
# Throwaway: SoakTests on the simulator, the memory of Mira measured beside them every 3 s. Not for main.
set -u
out=.artifacts/soak; log=$out/test.log; mkdir -p "$out"; : > "$log"
node tools/ios/mock-jellyfin.mjs > "$out/mock.log" 2>&1 &
for i in $(seq 1 20); do curl -fs http://127.0.0.1:18097/System/Info/Public > /dev/null && break; sleep 0.5; done
(
  last=
  while :; do
    pid=$(pgrep -f '/Mira\.app/Mira( |$)' | head -1)
    if [ -n "$pid" ]; then
      fp=$(footprint "$pid" 2>/dev/null | sed -n 's/.*Footprint: *\([0-9.]*\) *\([KMG]B\).*/\1 \2/p' | head -1)
      set -- $(ps -o rss=,%cpu= -p "$pid")
      threads=$(ps -M -p "$pid" 2>/dev/null | tail -n +2 | wc -l | tr -d ' ')
      echo "$(date +%s) $pid ${1:-0} ${2:-0} $threads ${fp:-0 MB}" >> "$out/samples.txt"
      name=$(grep -a 'MIRA-SOAK [0-9]* heap ' "$log" | tail -1 | awk '{print $NF}')
      if [ -n "$name" ] && [ "$name" != "$last" ]; then last=$name; heap "$pid" > "$out/heap-$name.txt" 2>&1; leaks "$pid" > "$out/leaks-$name.txt" 2>&1; fi
    fi
    sleep 3
  done
) &
sampler=$!
status=0
xcodebuild test -project src/Mira.iOS/Mira.xcodeproj -scheme Mira -destination "id=$1" -resultBundlePath "$out/soak.xcresult" \
  -only-testing:MiraUITests/SoakTests > "$log" 2>&1 || status=$?
kill $sampler 2>/dev/null
grep -aE "error:|Test Case .* (passed|failed|skipped)|\*\* TEST|MIRA-SOAK .*(outage|heap|kept)" "$log" | cut -c1-400 | tail -150
echo "== memory, round by round (phys footprint and resident, MB)"
python3 - "$out" <<'PY'
import re, sys, statistics as s
out = sys.argv[1]; marks = []
for line in open(f"{out}/test.log", errors="replace"):
    m = re.search(r"MIRA-SOAK (\d+) (pages|plays|background|outage pages|outage film) (\d+)$", line.strip())
    if m: marks.append((int(m[1]), m[2], int(m[3])))
samples = []
for line in open(f"{out}/samples.txt"):
    p = line.split()
    if len(p) < 7: continue
    size = float(p[5]) * {"KB": 1 / 1024, "MB": 1, "GB": 1024}.get(p[6], 1)
    samples.append((int(p[0]), int(p[2]) / 1024, float(p[3]), int(p[4]), size))
for i, (at, kind, round) in enumerate(marks):
    end = marks[i + 1][0] if i + 1 < len(marks) else at + 60
    own = [x for x in samples if at <= x[0] < end]
    if own: print(f"{kind:13} {round:3}  footprint {s.median(x[4] for x in own):7.1f} (max {max(x[4] for x in own):7.1f})  resident {s.median(x[1] for x in own):7.1f}  threads {max(x[3] for x in own):3}  cpu {s.median(x[2] for x in own):5.1f}")
PY
for f in "$out"/heap-*.txt; do echo "== $f"; grep -aE "Process [0-9]+:|zone|All zones" "$f" | head -4; awk '/COUNT +BYTES/ {p=1} p' "$f" | head -32 | cut -c1-150; done
for f in "$out"/leaks-*.txt; do echo "== $f"; grep -aE "leaks for|Physical footprint" "$f"; grep -aE "ROOT (LEAK|CYCLE)" "$f" | sed 's/0x[0-9a-f]*//g; s/ [0-9]* bytes*//' | sort | uniq -c | sort -rn | head -15 | cut -c1-180; done
echo "== crash reports"; ls ~/Library/Logs/DiagnosticReports 2>/dev/null | grep -i mira || echo none
mkdir -p "$out/att"; xcrun xcresulttool export attachments --path "$out/soak.xcresult" --output-path "$out/att" > /dev/null 2>&1 || exit $status
python3 - "$out" <<'PY'
import base64, json, os, subprocess, sys
root = sys.argv[1] + "/att"
for test in json.load(open(f"{root}/manifest.json")):
    for a in test.get("attachments", []):
        name = a.get("suggestedHumanReadableName", "").split("_")[0]
        if not name.startswith("soak-") or not a["exportedFileName"].endswith(".png"): continue
        subprocess.run(["sips", "-s", "format", "jpeg", "-s", "formatOptions", "40", "-Z", "800", f"{root}/{a['exportedFileName']}", "--out", f"{root}/{name}.jpg"], stdout=subprocess.DEVNULL)
        data = base64.b64encode(open(f"{root}/{name}.jpg", "rb").read()).decode(); parts = [data[i:i + 4000] for i in range(0, len(data), 4000)]
        for i, part in enumerate(parts): print(f"MIRA-PREVIEW {name} {i + 1}/{len(parts)} {part}")
PY
exit $status
