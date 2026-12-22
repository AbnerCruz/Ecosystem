#!/usr/bin/env bash
set -euo pipefail

# Produces the review artifact for P60. It never publishes a release.
# A prebuilt directory may be supplied as argument 3 so the packager itself can
# be tested without the .NET SDK.
version="${1:-}"
out_dir="${2:-}"
prebuilt_dir="${3:-}"

if [[ ! "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+(-[A-Za-z][A-Za-z0-9.-]*)?$ ]]; then
  echo "invalid Urbe version: $version" >&2
  exit 2
fi
if [[ -z "$out_dir" ]]; then
  echo "usage: $0 <version> <output-directory> [prebuilt-directory]" >&2
  exit 2
fi

script_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
root_dir="$(cd -- "$script_dir/../../csharp" && pwd)"
work_dir="$(mktemp -d)"
trap 'rm -rf -- "$work_dir"' EXIT
publish_dir="$work_dir/publish"

if [[ -n "$prebuilt_dir" ]]; then
  [[ -d "$prebuilt_dir" ]] || { echo "prebuilt directory not found: $prebuilt_dir" >&2; exit 2; }
  cp -a -- "$prebuilt_dir/." "$publish_dir/"
else
  command -v dotnet >/dev/null || { echo "dotnet is required to publish Urbe" >&2; exit 2; }
  dotnet publish "$root_dir/src/Urbe.Desktop/Urbe.Desktop.csproj" \
    -c Release -r linux-x64 --self-contained true \
    -p:PublishSingleFile=true -p:Version="$version" -o "$publish_dir"
fi

[[ -x "$publish_dir/Urbe" ]] || { echo "published Linux executable is missing or not executable" >&2; exit 1; }
if find "$publish_dir" -type l -print -quit | grep -q .; then
  echo "symbolic links are not accepted in the portable artifact" >&2
  exit 1
fi

(
  cd "$publish_dir"
  find . -type f ! -name MANIFEST.SHA256 -print0 \
    | sort -z \
    | xargs -0 sha256sum > MANIFEST.SHA256
)

mkdir -p -- "$out_dir"
artifact="Urbe-CSharp-$version-Linux-x64.tar.gz"
rm -f -- "$out_dir/$artifact" "$out_dir/SHA256SUMS-Linux.txt"

# Fixed metadata and gzip -n make identical publish directories byte-identical.
tar --sort=name --mtime='@0' --owner=0 --group=0 --numeric-owner --format=gnu \
  -C "$publish_dir" -cf - . | gzip -n > "$out_dir/$artifact"
(
  cd "$out_dir"
  sha256sum "$artifact" > SHA256SUMS-Linux.txt
)

echo "$out_dir/$artifact"
