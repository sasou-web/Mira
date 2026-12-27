#!/bin/bash
# The steps of the UI tests that failed, each with its time, for the log of ios.yml: failed-steps.sh <xcodebuild's log>.
# Said when the second try passed too: a step that fails one time in two is a fault of Mira or of the test, and the
# log's end is only the last test's.
set -u
awk '/^Test Case .* started/ { n = 0 } { step[n++] = $0 }
  /^Test Case .* failed/ { print "::group::Steps before: " $0; for (i = (n > 250 ? n - 250 : 0); i < n; i++) print step[i]; print "::endgroup::"; n = 0 }' "$1" | cut -c1-400
