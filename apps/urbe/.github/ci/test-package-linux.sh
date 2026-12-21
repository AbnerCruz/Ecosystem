#!/usr/bin/env bash
set -euo pipefail

script_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
fixture="$(mktemp -d)"
first="$(mktemp -d)"
second="$(mktemp -d)"
unpacked="$(mktemp -d)"
trap 'rm -rf -- "$fixture" "$first" "$second" "$unpacked"' EXIT

printf '#!/usr/bin/env sh\nexit 0\n' > "$fixture/Urbe"
chmod 0755 "$fixture/Urbe"
mkdir -p "$fixture/data"
printf 'portable fixture\n' > "$fixture/data/readme.txt"

bash "$script_dir/package-linux.sh" 2.0.0-beta.80 "$first" "$fixture" >/dev/null
bash "$script_dir/package-linux.sh" 2.0.0-beta.80 "$second" "$fixture" >/dev/null

first_archive="$first/Urbe-CSharp-2.0.0-beta.80-Linux-x64.tar.gz"
second_archive="$second/Urbe-CSharp-2.0.0-beta.80-Linux-x64.tar.gz"
cmp "$first_archive" "$second_archive"
cmp "$first/SHA256SUMS-Linux.txt" "$second/SHA256SUMS-Linux.txt"

tar -xzf "$first_archive" -C "$unpacked"
[[ -x "$unpacked/Urbe" ]]
(cd "$unpacked" && sha256sum -c MANIFEST.SHA256)
(cd "$first" && sha256sum -c SHA256SUMS-Linux.txt)

if bash "$script_dir/package-linux.sh" '../unsafe' "$first" "$fixture" >/dev/null 2>&1; then
  echo "unsafe version was accepted" >&2
  exit 1
fi

echo "linux package: reproducible archive, manifest and executable mode verified"
