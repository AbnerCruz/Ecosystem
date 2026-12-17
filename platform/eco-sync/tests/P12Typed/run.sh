#!/usr/bin/env bash
# Build the existing consumer from verified source, without installing it into the app.
set -euo pipefail
cd "$(dirname "$0")"
ref=c892fe99213f6a25e9cab7dd583b4301e64e0bcc
client=$(mktemp -d)
trap 'rm -rf "$client"' EXIT
# Use the complete Numa Dinâmico core from the P12 baseline, with only the
# four existing Sync sources missing from that baseline added in the temporary tree.
base=5cf4f51621c690c48d700935400fd2dca162d210
core=apps/urbe/csharp/src/Urbe.Core
git -C "$(git rev-parse --show-toplevel)" archive "$base" apps/urbe/csharp/Directory.Build.props "$core" | tar -x -C "$client"
mkdir "$client/$core/Sync"
while read -r blob path; do
    out="$client/$path"
    if git cat-file -e "$blob" 2>/dev/null; then
        git cat-file blob "$blob" > "$out"
    elif [[ -n ${P12_SOURCE_DIR:-} ]]; then
        cp "$P12_SOURCE_DIR/${path##*/}" "$out"
    else
        gh api "repos/AbnerCruz/Ecosystem/contents/$path?ref=$ref" --jq .content | base64 -d > "$out"
    fi
    [[ $(git hash-object "$out") == "$blob" ]] || { echo "Unexpected source: $path" >&2; exit 1; }
done < sources.txt
dotnet test --project ../Ecosystem.Sync.Tests/Ecosystem.Sync.Tests.csproj -p:P12ClientSources="$client/$core" "$@" -- --filter-method Ecosystem.Sync.Tests.SqliteAuthorizationTests.P12_TypedEditsRoundTripWithRevokedGrant
