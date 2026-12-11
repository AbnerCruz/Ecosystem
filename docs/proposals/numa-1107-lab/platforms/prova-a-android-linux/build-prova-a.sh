#!/usr/bin/env bash
# Build only in a clean, disposable checkout; do not run CI, deploy or publish.
set -euo pipefail
if [[ $# != 2 || ! $2 =~ ^[0-9a-f]{40}$ ]]; then
  echo "Uso: bash build-prova-a.sh CHECKOUT_ISOLADO SHA_COMPLETO" >&2
  exit 2
fi
expected_root=$(cd -- "$1" && pwd -P)
cd -- "$expected_root"
if [[ $(git rev-parse --show-toplevel) != "$expected_root" ]]; then
  echo "Informe a raiz de um checkout isolado." >&2
  exit 2
fi
expected_sha=$2
verify_checkout() {
  [[ $(git rev-parse HEAD) == "$expected_sha" && -z $(git status --porcelain) ]]
}
if ! verify_checkout; then
  echo "SHA diferente ou checkout sujo; nada foi compilado." >&2
  exit 2
fi
out=$(mktemp -d)
export DOTNET_CLI_TELEMETRY_OPTOUT=1
echo "Build de laboratório: $expected_sha em $out (não assinado para distribuição)"
dotnet --version
dotnet publish apps/urbe/csharp/src/Urbe.Android/Urbe.Android.csproj -c Debug \
  -p:UrbeEmulatorBuild=true -p:EmbedAssembliesIntoApk=true -o "$out/android"
dotnet publish apps/urbe/csharp/src/Urbe.Desktop/Urbe.Desktop.csproj -c Release \
  -r linux-x64 --self-contained true -o "$out/linux"
dotnet publish platform/eco-sync/src/Ecosystem.Sync.Server -c Release -o "$out/server"
if ! verify_checkout; then
  echo "Checkout mudou durante o build; nenhum manifesto emitido." >&2
  exit 1
fi
python3 - "$out" "$expected_sha" <<'PY'
import hashlib
import json
from pathlib import Path
import sys
import zipfile

root, sha = Path(sys.argv[1]), sys.argv[2]
apks = sorted((root / "android").glob("*-Signed.apk"))
if len(apks) != 1:
    raise SystemExit("Esperava exatamente um APK Debug assinado para emulação.")
with zipfile.ZipFile(apks[0]) as apk:
    if not any(p.startswith("lib/x86_64/") and p.endswith(".so") for p in apk.namelist()):
        raise SystemExit("APK sem bibliotecas x86_64; manifesto não emitido.")
artifacts = {"apk": apks[0], "desktop": root / "linux/Urbe",
             "server": root / "server/Ecosystem.Sync.Server.dll"}

def digest(file):
    with file.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()

doc = {"format": "numa.notes-lab-build/1", "source_sha": sha,
       "artifacts_sha256": {name: digest(file) for name, file in artifacts.items()}}
manifest = root / "build-manifest.json"
manifest.write_text(json.dumps(doc, indent=2) + "\n", encoding="utf-8")
print(f"Manifesto local não assinado: {manifest}")
for name, file in artifacts.items():
    print(f"{name}: {file}")
PY
