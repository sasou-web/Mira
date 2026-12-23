#!/bin/bash
# A Mira for Mac whose window does not answer: what its main thread is in, while it is still held. The native end of its
# stack (macOS' sample), then the managed one (dotnet-stack), which names Mira's own methods.
# tools/mac/held.sh <pid>
# Never fails: a freeze is said in errors.log, this only names it.
pid=$1
work=$(mktemp -d)
echo "— the window does not answer ($(date -u +%H:%M:%S)), the end of its main thread's native stack:"
# Pinned, as in still-running.sh; fetched while sample reads.
dotnet tool install dotnet-stack --version 10.0.750501 --tool-path "$work/tools" > "$work/install.log" 2>&1 & fetching=$!
sample "$pid" 1 -file "$work/native.txt" > /dev/null 2>&1 || true
# The main thread's tree alone, from its line to the next thread's, without its indentation: its end is what holds.
awk '/^ +[0-9]+ Thread_/ { if (shown) exit; if (/main-thread/) shown = 1 } shown' "$work/native.txt" | sed 's/^[ +!:|]*//' | grep -v '???' | tail -25
wait $fetching || tail -5 "$work/install.log"
"$work/tools/dotnet-stack" report -p "$pid" > "$work/managed.txt" 2>&1 & reader=$!
for _ in $(seq 1 20); do kill -0 $reader 2>/dev/null || break; sleep 1; done
kill $reader 2>/dev/null && echo "(dotnet-stack had no answer in 20 s)"
echo "— its managed stack ($(date -u +%H:%M:%S)):"
awk '/^Thread \(/ { if (block ~ /RunLoop/) { printf "%s", block; done = 1; exit } block = "" } { block = block $0 "\n" } END { if (!done && block ~ /RunLoop/) printf "%s", block }' "$work/managed.txt" | head -80 | cut -c1-260
exit 0
