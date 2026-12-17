#!/usr/bin/env bash
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
cd "$(git rev-parse --show-toplevel)"
root=$1
core=apps/urbe/csharp/src/Urbe.Core
sync=platform/eco-sync
git archive eb062806ef6db1f5749789fd5069d5e787410e9f apps/urbe/csharp/Directory.Build.props "$core" "$sync/src/Ecosystem.Sync.Server" "$sync/tests/P11Lab" | tar xf - -C "$root"
git archive ca19f5c5ab669d434be84f40d22bb846e23627bd "$sync/src/Ecosystem.Identity.Client" | tar xf - -C "$root"
mkdir "$root/$core/Sync"
while read -r blob path; do
  out="$root/$path"
  if git cat-file -e "$blob" 2>/dev/null; then
    git cat-file blob "$blob" > "$out"
  elif [[ -n ${P12_SOURCE_DIR:-} ]]; then
    cp "$P12_SOURCE_DIR/${path##*/}" "$out"
  else
    gh api "repos/AbnerCruz/Ecosystem/contents/$path?ref=c892fe99213f6a25e9cab7dd583b4301e64e0bcc" --jq .content | base64 -d > "$out"
  fi
  [[ $(git hash-object "$out") == "$blob" ]] || exit 1
done < "$here/../P12Typed/sources.txt"
cp -r "$here" "$root/$sync/tests/P25Numa"
