#!/usr/bin/env bash
# Local-only, unsigned portable Numa package for Prova E (#1107 / P60).
# Credit: Mai, commit b18e202b57bf13c90144003162fb249980c8cdc0
# (branch mai/p60-numa-linux-package-20261212).
# Relocated from apps/urbe/csharp/tools/ to tests/desktop-packaging/ so the
# product lifecycle does not open a release. Paths resolve the C# tree from
# the git root. This script does not sign, install, create a release, or
# change release channels.
set -euo pipefail
export LC_ALL=C

die() { printf 'package-linux: %s\n' "$*" >&2; exit 1; }

[[ $# == 1 && -n "$1" ]] || die "uso: $0 <diretório novo de saída>"
[[ $(uname -s):$(uname -m) == Linux:x86_64 ]] || die "use um host Linux x86_64"

# Resolve before cd so relative output paths are relative to the caller.
out_parent=$(cd -- "$(dirname -- "$1")" && pwd -P)
out="$out_parent/$(basename -- "$1")"
[[ ! -e "$out" && ! -L "$out" ]] || die "a saída já existe: $out"

# tests/desktop-packaging/ is not the publish tree.
script_dir=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)
root=$(git -C "$script_dir" rev-parse --show-toplevel)
csharp="$root/apps/urbe/csharp"
[[ -d "$csharp" ]] || die "árvore C# do Numa não encontrada: $csharp"
cd -- "$csharp"

assert_clean() {
    [[ -z $(git -C "$root" status --porcelain --untracked-files=all) ]] ||
        die "use um checkout sem mudanças ou arquivos não rastreados"
}

assert_clean
commit=$(git rev-parse HEAD)
epoch=$(git show -s --format=%ct "$commit")
sdk=$(dotnet --version)
work=$(mktemp -d)
trap 'rm -rf -- "$work"' EXIT
rid=linux-x64
asset="Numa-Linux-x64.tar.gz"

# Isolate intermediates and normalize both source and generated-file paths.
umask 022
dotnet publish src/Urbe.Desktop/Urbe.Desktop.csproj -c Release -r "$rid" \
    --self-contained true --artifacts-path "$work/build" \
    -m:1 -p:UseSharedCompilation=false -p:ContinuousIntegrationBuild=true \
    "-p:PathMap=$root=/_/%2C$work/build=/_build/" \
    --output "$work/Numa"

[[ -x "$work/Numa/Urbe" && -f "$work/Numa/libcoreclr.so" ]] ||
    die "o publish não gerou o executável e o runtime Linux esperados"
assert_clean
[[ $(git rev-parse HEAD) == "$commit" ]] || die "o checkout mudou durante o build"

printf 'source=%s\nsdk=%s\nrid=%s\nchannel=local-unsigned\n' "$commit" "$sdk" "$rid" \
    > "$work/Numa/BUILD-INFO.txt"

# Normalize archive metadata; the build toolchain and dependency closure must
# also match before comparing the archive's bytes between machines.
mkdir -- "$work/package"
tar --format=gnu --sort=name --mtime="@$epoch" --owner=0 --group=0 \
    --numeric-owner --mode='u=rwX,go=rX' -cf - -C "$work" Numa \
    | gzip -n > "$work/package/$asset"
(cd -- "$work/package" && sha256sum "$asset" > SHA256SUMS.txt)

# Reserve a new directory; never replace a previous result.
mkdir -- "$out"
mv -- "$work/package/$asset" "$work/package/SHA256SUMS.txt" "$out/"
printf 'Pacote local sem assinatura: %s/%s\n' "$out" "$asset"
