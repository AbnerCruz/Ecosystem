#!/usr/bin/env bash
# Verify platform inputs before MSBuild can evaluate imports. No install or publish.
set -euo pipefail
work=${1:?Absolute private directory containing feed/ required}
[[ $work = /* && $work != *';'* && -d "$work/feed" ]] || exit 2
umask 077
mode=${2:-}
[[ $# -le 2 && ( -z "$mode" || "$mode" = --android ) ]] || exit 2
cd "$work"
[[ ! -e NumaAndroid.profile && ! -L NumaAndroid.profile ]] || { echo "Use a fresh private input directory" >&2; exit 2; }
pending=$(mktemp .identity.XXXXXXXX)
trap 'rm -f "$pending"' EXIT
cp feed/IdentityPackage.props "$pending"
echo "9a72b316e998584e0f96a8ad938c738b2182a26ef87e6eb7bc1a38b012c5f1a7  $pending" | sha256sum -c -
echo '303a1b3ffc8875e620c210ff2ee5e85f395f4934357ac1079afd4854503b2e81  feed/Ecosystem.Identity.Client.0.1.0.nupkg' | sha256sum -c -
mv -T "$pending" IdentityPackage.props

# Check distinct registrations at the cross-product boundary, never in either application's source.
# Takes public values only. This comparison neither registers a client nor grants permission to sign.
if [[ $mode = --android ]]; then
  profile=$(mktemp .registration.XXXXXXXX)
  trap 'rm -f "$pending" "$profile"' EXIT
  python3 - > "$profile" <<'PYPROFILE'
import os, re
from urllib.parse import urlsplit

names = ("Package", "SigningSha256", "Issuer", "Client", "Audience", "AppLinkHost", "CallbackPath")
fields = [os.environ.get("Numa" + name, "") for name in names]
if any(not x or any(c.isspace() or c in "|;'<>$" for c in x) for x in fields):
    raise SystemExit("Missing or malformed public Numa profile")
package, fingerprint, issuer, client, audience, host, path = fields
origin = urlsplit(issuer)
if (origin.scheme != "https" or not origin.hostname or origin.username is not None or origin.password is not None
        or origin.query or origin.fragment or not re.fullmatch(r"[0-9A-F]{64}", fingerprint)
        or not re.fullmatch(r"[a-z0-9.-]+", host) or not re.fullmatch(r"(/[a-zA-Z0-9_-]+)+", path)
        or not re.fullmatch(r"[A-Za-z][A-Za-z0-9_]*(?:[.][A-Za-z][A-Za-z0-9_]*)+", package)):
    raise SystemExit("Invalid private Numa registration")
if (package in {"app.urbe.nativepreview", "app.urbe.csharp"} or package.startswith("io.ecosystem.hub")
        or "eco-hub" in (client, audience) or path == "/hub/account/callback"):
    raise SystemExit("Expected distinct Numa client, audience, application and HTTPS return")
print("|".join(fields))
PYPROFILE
  mv -T "$profile" NumaAndroid.profile
fi
