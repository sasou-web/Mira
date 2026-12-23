#!/bin/bash
# A Mira for Mac whose window does not answer: what its main thread is in, from macOS' sample, while it is still held.
# tools/mac/held.sh <pid>
# Never fails: a freeze is said in errors.log, this only names it.
pid=$1
file=$(mktemp)
echo "— the window does not answer, its main thread ($(date -u +%H:%M:%S)):"
sample "$pid" 2 -file "$file" > /dev/null 2>&1 || true
# The main thread's tree alone: from its line to the next thread's.
awk '/^ +[0-9]+ Thread_/ { if (shown) exit; if (/main-thread/) shown = 1 } shown' "$file" | cut -c1-200 | head -150
exit 0
