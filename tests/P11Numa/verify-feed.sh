#!/usr/bin/env bash
# Verify platform inputs before MSBuild can evaluate imports. No install or publish.
set -euo pipefail
work=${1:?Absolute private directory containing feed/ required}
[[ $work = /* && $work != *';'* && -d "$work/feed" ]] || exit 2
umask 077
mode=${2:-}
case "$mode" in
  ""|--android) [[ $# -le 2 ]] || exit 2 ;;
  --android-release) [[ $# = 6 && $3 = /* && $5 = /* ]] || exit 2 ;;
  *) exit 2 ;;
esac
repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
tools_dir="$repo/platform/eco-sync/tools"
cd "$work"
for record in NumaAndroid.profile NumaSync.profile; do
  [[ ! -e "$record" && ! -L "$record" ]] || { echo "Use a fresh private input directory" >&2; exit 2; }
done
pending=$(mktemp .identity.XXXXXXXX)
profile=
sync=
trap 'rm -f "$pending" "$profile" "$sync"' EXIT
cp feed/IdentityPackage.props "$pending"
echo "9a72b316e998584e0f96a8ad938c738b2182a26ef87e6eb7bc1a38b012c5f1a7  $pending" | sha256sum -c -
echo '303a1b3ffc8875e620c210ff2ee5e85f395f4934357ac1079afd4854503b2e81  feed/Ecosystem.Identity.Client.0.1.0.nupkg' | sha256sum -c -

# These public values neither register a client nor grant permission to sign.
if [[ $mode = --android || $mode = --android-release ]]; then
  profile=$(mktemp .registration.XXXXXXXX)
  sync=$(mktemp .sync.XXXXXXXX)
  if [[ $mode = --android-release ]]; then
    python3 "$tools_dir/provision-numa-client.py" release-profile "$3" --sha256 "$4" \
      --beta-certificate "$repo/apps/urbe/tools/urbe-dev.certificate.sha256" > "$profile"
    python3 "$tools_dir/provision-numa-client.py" release-sync-profile "$5" --sha256 "$6" > "$sync"
  else
    python3 "$tools_dir/provision-numa-client.py" profile-from-env > "$profile"
    python3 "$tools_dir/provision-numa-client.py" sync-profile-from-env > "$sync"
  fi
  mv -T "$profile" NumaAndroid.profile
  if [[ -s "$sync" ]]; then
    mv -T "$sync" NumaSync.profile
  fi
fi
mv -T "$pending" IdentityPackage.props
