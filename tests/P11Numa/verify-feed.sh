#!/usr/bin/env bash
# Verify platform inputs before MSBuild can evaluate imports. No install or publish.
set -euo pipefail
work=${1:?Absolute private directory containing feed/ required}
[[ $work = /* && $work != *';'* && -d "$work/feed" ]] || exit 2
umask 077
cd "$work"
pending=$(mktemp .identity.XXXXXXXX)
trap 'rm -f "$pending"' EXIT
cp feed/IdentityPackage.props "$pending"
echo "9a72b316e998584e0f96a8ad938c738b2182a26ef87e6eb7bc1a38b012c5f1a7  $pending" | sha256sum -c -
echo '303a1b3ffc8875e620c210ff2ee5e85f395f4934357ac1079afd4854503b2e81  feed/Ecosystem.Identity.Client.0.1.0.nupkg' | sha256sum -c -
mv -T "$pending" IdentityPackage.props
