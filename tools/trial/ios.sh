#!/bin/bash
# Throwaway, never on main: Mira for iPhone $1 (published) then $2 (the trial) installed over it on the simulator, with what a
# person has, then $1 back over $2. $3 the simulator, $4 and $5 their checkouts, both with TrialTests.swift.
set -u
old=$1 new=$2 udid=$3 oldroot=$4 newroot=$5; out=$PWD/.artifacts/trial; mkdir -p "$out"; failed=0
node tools/ios/mock-jellyfin.mjs > "$out/mock.log" 2>&1 & mock=$!
for i in $(seq 1 20); do curl -fs http://127.0.0.1:18097/System/Info/Public > /dev/null && break; sleep 0.5; done
build() { # version, checkout
  xcodebuild build-for-testing -project "$2/src/Mira.iOS/Mira.xcodeproj" -scheme Mira -destination "id=$udid" -derivedDataPath "$out/derived-$1" \
    MARKETING_VERSION="$1" CURRENT_PROJECT_VERSION="$1" > "$out/build-$1.log" 2>&1 || { grep -E "error:" "$out/build-$1.log" | head -20; tail -20 "$out/build-$1.log"; exit 1; }
  echo "built $1 from $(git -C "$2" rev-parse HEAD)"
}
installed() {
  local app data; app=$(xcrun simctl get_app_container "$udid" app.miracinema.Mira app) && data=$(xcrun simctl get_app_container "$udid" app.miracinema.Mira data) || { echo "Mira is not installed"; return 0; }
  echo "in place: Mira $(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' "$app/Info.plist"); its folder: $(basename "$data")"
  (cd "$data" && find Library/Application\ Support Library/Preferences Documents -type f 2>/dev/null | grep -v -i "tailscale/.*log" | sed -E 's/[0-9a-f]{32}/<id>/g' | sort | uniq -c | head -40)
}
run() { # name, version, checkout, test
  local status=0
  xcodebuild test-without-building -project "$3/src/Mira.iOS/Mira.xcodeproj" -scheme Mira -destination "id=$udid" -derivedDataPath "$out/derived-$2" -parallel-testing-enabled NO \
    -resultBundlePath "$out/$1.xcresult" -only-testing:"MiraUITests/TrialTests/$4" MARKETING_VERSION="$2" CURRENT_PROJECT_VERSION="$2" > "$out/$1.log" 2>&1 || status=$?
  echo "== $1: $2, $4, exit $status"; grep -aE "error:|Test Case .* (passed|failed)" "$out/$1.log" | cut -c1-400
  grep -aoE "MIRA-TRIAL .*" "$out/$1.log" | grep -v "alerts" | sort -u > "$out/$1.txt"; cat "$out/$1.txt"; grep -aoE "MIRA-TRIAL alerts.*" "$out/$1.log"
  installed; [ $status = 0 ] || failed=1
}
same() { if diff <(grep -v "plays without" "$out/$1.txt") <(grep -v "plays without" "$out/$2.txt"); then echo "PASS $3"; else echo "FAIL $3"; failed=1; fi; }
build "$old" "$oldroot"; build "$new" "$newroot"
curl -fsS -X POST http://127.0.0.1:18097/Mock/Up > /dev/null
run 1-made "$old" "$oldroot" testMake
run 2-before "$old" "$oldroot" testLook
run 3-trial "$new" "$newroot" testLook
run 4-back "$old" "$oldroot" testLook
[ -s "$out/1-made.txt" ] || failed=1
same 1-made 2-before "$old closed and opened again"
same 2-before 3-trial "$new over $old: account, settings, kept titles"
same 2-before 4-back "$old put back over $new"
echo "== crash reports"; ls ~/Library/Logs/DiagnosticReports 2>/dev/null | grep -i '^mira' || echo none
for name in 2-before 3-trial 4-back; do
  mkdir -p "$out/att-$name"; xcrun xcresulttool export attachments --path "$out/$name.xcresult" --output-path "$out/att-$name" > /dev/null 2>&1 || continue
  python3 - "$out/att-$name" "$name" <<'PY'
import base64, json, subprocess, sys
root, run = sys.argv[1:]
for test in json.load(open(f"{root}/manifest.json")):
    for a in test.get("attachments", []):
        name = a.get("suggestedHumanReadableName", "").split("_")[0]
        if not name.startswith("trial-") or not a["exportedFileName"].endswith(".png"): continue
        subprocess.run(["sips", "-s", "format", "jpeg", "-s", "formatOptions", "40", "-Z", "800", f"{root}/{a['exportedFileName']}", "--out", f"{root}/{name}.jpg"], stdout=subprocess.DEVNULL)
        data = base64.b64encode(open(f"{root}/{name}.jpg", "rb").read()).decode(); parts = [data[i:i + 4000] for i in range(0, len(data), 4000)]
        for i, part in enumerate(parts): print(f"MIRA-PREVIEW {run}-{name} {i + 1}/{len(parts)} {part}")
PY
done
kill $mock 2>/dev/null
exit $failed
