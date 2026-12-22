#!/bin/bash
# Why the iPhone app did not compile, for the log of ios.yml: build-errors.sh <result.xcresult> <xcodebuild's log>.
# xcodebuild's own log may name only the files of a failed batch, without one « error: »; the result bundle has each
# error with its file and line. A compiler that crashed leaves its stack in the log instead.
set -u
xcrun xcresulttool get build-results --path "$1" 2>/dev/null | python3 -c '
import json, sys
try: found = json.load(sys.stdin).get("errors", [])
except ValueError: found = []
for x in found[:80]:
    where = (x.get("sourceURL") or "").replace("file://", "")
    name, _, at = where.partition("#")
    line = next((p.split("=")[1] for p in at.split("&") if p.startswith("StartingLineNumber=")), "")
    # Xcode counts its lines from 0.
    print("%s:%s: %s" % (name.split("/src/Mira.iOS/")[-1], int(line) + 1 if line.isdigit() else "?", x.get("message", "")))
print("%d error(s) of the build" % len(found))
'
grep -nE -A25 "Stack dump:|Please submit a bug report" "$2" | cut -c1-300 | head -60 || true
