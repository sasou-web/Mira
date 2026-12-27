#!/bin/bash
# Throwaway, never on main: the trial packages of folder $1 handed to the project under the name $2, on this branch only and
# encrypted, since this repository is public and the trial is not a release: a random password, itself readable only with the
# private key kept by the project (tools/trial/trial.pub is its public half). GITHUB_TOKEN writes to this branch.
set -euo pipefail
folder=$1 name=$2 root=$(cd "$(dirname "$0")/../.." && pwd); work=$(mktemp -d); export PASS
branch=claude/project-thread-jw3yb6; url="https://x-access-token:${GITHUB_TOKEN}@github.com/${GITHUB_REPOSITORY}.git"
PASS=$(openssl rand -hex 32); [ -n "${GITHUB_ACTIONS:-}" ] && echo "::add-mask::$PASS"
printf %s "$PASS" | openssl pkeyutl -encrypt -pubin -inkey "$root/tools/trial/trial.pub" -pkeyopt rsa_padding_mode:oaep -out "$work/$name.key"
tar -C "$folder" -cf - . | openssl enc -aes-256-cbc -pbkdf2 -iter 200000 -salt -pass env:PASS -out "$work/all"
(cd "$work" && split -b 45000000 all "$name.part-" && rm all && ls -l)
for attempt in 1 2 3 4 5; do
  rm -rf "$work/git"; git clone -q --depth 1 --filter=blob:none --no-checkout --branch "$branch" "$url" "$work/git"; cd "$work/git"
  git read-tree HEAD
  for file in "$work/$name".*; do git update-index --add --cacheinfo "100644,$(git hash-object -w "$file"),trial-packages/$(basename "$file")"; done
  commit=$(git -c user.name=mira-trial -c user.email=trial@invalid commit-tree "$(git write-tree --missing-ok)" -p HEAD -m "Trial packages ($name), encrypted; throwaway")
  if git push -q origin "$commit:refs/heads/$branch"; then echo "handed over in $commit"; cd /; rm -rf "$work"; exit 0; fi
  sleep $((attempt * 7))
done
exit 1
