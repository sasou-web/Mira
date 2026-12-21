#!/bin/bash
# A Mira for Mac that should have ended and has not: what it is doing, before the CI ends it. Its managed stacks (dotnet-stack),
# its native ones (macOS' sample), the processes it started, and the profile's errors.log, all in the log.
# tools/mac/still-running.sh <pid> <profile folder>
# Never fails: the check that calls it already has.
pid=$1; profile=$2
kill -0 "$pid" 2>/dev/null || exit 0
work=$(mktemp -d)
echo "— processes (Mira is $pid):"; ps -A -o pid,ppid,stat,etime,command | grep -E "^ *($pid|[0-9]+ +$pid) " || true
# Pinned; it only reads the runtime's diagnostics port, so it says nothing when the runtime itself is held or gone.
if dotnet tool install dotnet-stack --version 10.0.750501 --tool-path "$work/tools" > "$work/install.log" 2>&1; then
  "$work/tools/dotnet-stack" report -p "$pid" > "$work/managed.txt" 2>&1 & reader=$!
  for _ in $(seq 1 20); do kill -0 $reader 2>/dev/null || break; sleep 1; done
  kill $reader 2>/dev/null && echo "(dotnet-stack had no answer in 20 s)"
  echo "— managed stacks:"; head -c 40000 "$work/managed.txt"
else tail -5 "$work/install.log"; fi
echo; echo "— native stacks:"; sample "$pid" 3 -file "$work/native.txt" > /dev/null 2>&1 || true
head -c 60000 "$work/native.txt" 2>/dev/null
echo; echo "— errors.log:"; cat "$profile/errors.log" 2>/dev/null || echo "(none)"
exit 0
