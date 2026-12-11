#!/usr/bin/env bash
# ECO-1107 Prova E (Linux x64): evidência privada de laboratório, não canal de release.
set -euo pipefail
umask 077
fail() { printf 'Prova E: %s\n' "$*" >&2; exit 1; }
[[ $# == 3 ]] || fail "uso: bash $0 CHECKOUT SHA40 DIRETORIO_NOVO"
source_root=$(git -C "$1" rev-parse --show-toplevel)
sha=$2
[[ $sha =~ ^[0-9a-f]{40}$ ]] || fail "informe o SHA completo"
[[ $(git -C "$source_root" rev-parse --verify "$sha^{commit}") == "$sha" ]] || fail "commit não encontrado"
[[ $(uname -s):$(uname -m) == Linux:x86_64 ]] || fail "é preciso um Linux x64"
for tool in dotnet tar gzip sha256sum timeout xvfb-run Xvfb xauth python3 import convert tesseract readelf; do
    command -v "$tool" >/dev/null || fail "dependência ausente: $tool"
done
python3 -c 'from Xlib import display; from Xlib.ext import xtest' || fail "instale python-xlib no ambiente de prova"

mkdir -- "$3" || fail "a saída deve ser um diretório novo, com pai existente"
evidence=$(cd "$3" && pwd -P)
work=$(mktemp -d)
trap 'rm -rf -- "$work"' EXIT
printf '%s\n' "$sha" > "$evidence/source-sha.txt"
{
    grep -E '^(PRETTY_NAME|VERSION_ID)=' /etc/os-release || true
    uname -smr
    getconf GNU_LIBC_VERSION
    printf 'RID=linux-x64\n'
} > "$evidence/host.txt"
printf '%s\n' 'INCOMPLETE — consulte logs; não usar como release' > "$evidence/result.txt"
mkdir -p -- "$work/source" "$work/publish" "$work/extracted" "$work/cli"
git -C "$source_root" archive "$sha" apps/urbe/csharp apps/urbe/tutorial | tar -xf - -C "$work/source"
# O driver vem do mesmo SHA que o código; não depende do estado do checkout.
driver="$work/xdrive2.py"
git -C "$source_root" show "$sha:docs/proposals/numa-1107-lab/platforms/scripts/xdrive2.py" > "$driver"
(
    cd "$work/source/apps/urbe/csharp"
    export DOTNET_CLI_HOME="$work/cli" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
    export DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE=true
    dotnet --version > "$evidence/dotnet-version.txt"
    export DOTNET_GENERATE_ASPNET_CERTIFICATE=false
    export HOME="$work/cli" XDG_DATA_HOME="$work/cli/data" NUGET_HTTP_CACHE_PATH="$work/cli/nuget-http"
    export MSBUILDDISABLENODEREUSE=1
    export NUGET_PACKAGES="${NUGET_PACKAGES:-$work/cli/packages}"
    publish_args=()
    if [[ -n ${NUMA_NUGET_FEED:-} ]]; then
        [[ -d $NUMA_NUGET_FEED ]] || fail "feed offline inexistente"
        publish_args+=(--source "$NUMA_NUGET_FEED")
    fi
    timeout 300s dotnet publish src/Urbe.Desktop/Urbe.Desktop.csproj -c Release -r linux-x64 \
        -m:1 -p:UseSharedCompilation=false --self-contained true -p:SourceRevisionId="$sha" -o "$work/publish" "${publish_args[@]}" || { rc=$?; printf 'dotnet publish exit=%s\n' "$rc"; exit "$rc"; }
) > "$evidence/build.log" 2>&1 || fail "build falhou; veja $evidence/build.log"

package="Numa-Linux-x64-$sha.tar.gz"
tar -czf "$evidence/$package" -C "$work/publish" .
(cd "$evidence" && sha256sum "$package" > SHA256SUMS.txt && sha256sum -c SHA256SUMS.txt)
tar -xzf "$evidence/$package" -C "$work/extracted"
test -x "$work/extracted/Urbe" && test -s "$work/extracted/libcoreclr.so" || fail "artefato incompleto após extrair"
LC_ALL=C readelf -h "$work/extracted/Urbe" > "$evidence/elf.txt"
grep -Eq 'Machine:.*X86-64' "$evidence/elf.txt" || fail "executável não é ELF x86-64"
(cd "$work/extracted"; LC_ALL=C readelf -d Urbe libcoreclr.so) > "$evidence/native-dynamic.txt"

# A UI é exercitada somente a partir do pacote extraído, com perfil e vault sintéticos.
# Padrão: Xvfb novo, autenticado e sem TCP. A opção de display existente é só para X11 virtual descartável, nunca uma sessão real.
# O timeout externo marca falha e encerra o conjunto.
display_runner=(xvfb-run -a -s '-screen 0 1400x900x24 -nolisten tcp' -e "$evidence/xvfb.log")
if [[ ${NUMA_USE_DEDICATED_X11:-0} == 1 ]]; then
    [[ -n ${DISPLAY:-} && -n ${XAUTHORITY:-} && -r $XAUTHORITY ]] || fail "display descartável precisa de DISPLAY e XAUTHORITY"
    display_runner=()
fi
timeout -k 10s 120s "${display_runner[@]}" bash -s -- "$work" "$evidence" "$driver" > "$evidence/runtime.log" 2>&1 <<'JOURNEY' || fail "jornada falhou; veja $evidence/runtime.log e $evidence/xvfb.log"
set -euo pipefail
work=$1 evidence=$2 driver=$3
export HOME="$work/home" XDG_CONFIG_HOME="$work/home/config" XDG_DATA_HOME="$work/home/data"
export XDG_CACHE_HOME="$work/home/cache" XDG_STATE_HOME="$work/home/state" XDG_RUNTIME_DIR="$work/home/run"
export DOTNET_ROOT="$work/extracted"
unset WAYLAND_DISPLAY DOTNET_ROOT_X64
ulimit -c 0
mkdir -p "$XDG_CONFIG_HOME/Urbe" "$XDG_DATA_HOME" "$XDG_CACHE_HOME" "$XDG_STATE_HOME" "$XDG_RUNTIME_DIR" "$work/vault"
# O padrão não ajusta fontes. A fixture opcional isola contraprova de ambiente, e seu hash fica na evidência.
unset FONTCONFIG_FILE FONTCONFIG_PATH
if [[ -n ${NUMA_LAB_INTER_FONT:-} ]]; then
    mkdir -p "$work/fonts"
    cp -- "$NUMA_LAB_INTER_FONT" "$work/fonts/Inter.ttf"
    sha256sum "$work/fonts/Inter.ttf" | cut -d' ' -f1 > "$evidence/inter-fixture.sha256"
    export FONTCONFIG_FILE="$work/fonts.conf"
    python3 - "$FONTCONFIG_FILE" "$work/fonts" "$XDG_CACHE_HOME" <<'FONT'
import os, sys
from xml.sax.saxutils import escape
cfg, fonts, cache = sys.argv[1:]
with open(cfg, 'w', encoding='utf-8') as f:
    f.write(f"""<?xml version="1.0"?>
<!DOCTYPE fontconfig SYSTEM "urn:fontconfig:fonts.dtd">
<fontconfig>
 <dir>{escape(fonts)}</dir>
 <dir>/usr/share/fonts/truetype/dejavu</dir>
 <dir>/usr/share/fonts/truetype/liberation2</dir>
 <cachedir>{escape(os.path.join(cache, 'fontconfig'))}</cachedir>
 <alias><family>sans-serif</family><prefer><family>Inter</family><family>DejaVu Sans</family></prefer></alias>
</fontconfig>
""")
FONT
fi
python3 - "$XDG_CONFIG_HOME/Urbe/native-vault.json" "$work/vault" <<'PY'
import json, sys
with open(sys.argv[1], 'w', encoding='utf-8') as f:
    json.dump({"Folder": sys.argv[2]}, f)
PY
note="$work/vault/Package.md"
fixture="PACKAGE START"
marker="PERSISTENCE VERIFIED"
printf '# %s\n' "$fixture" > "$note"
app=
cleanup() {
    if [[ -n $app ]]; then
        kill "$app" 2>/dev/null || true
        wait "$app" 2>/dev/null || true
    fi
}
trap cleanup EXIT
start() {
    local label=$1
    (cd "$work/extracted"; exec ./Urbe) > "$evidence/app-$label.log" 2>&1 &
    app=$!
}
screen_text() {
    local snapshot=$1 expected=$2
    # The editor is a known region of this fixed-geometry lab display. Full-screen OCR can crop
    # the first letters of a high-contrast title; keep the original PNG, crop only OCR input.
    if [[ $expected == "$fixture" || $expected == "$marker" ]]; then
        convert "$snapshot" -crop 680x400+345+185 +repage png:- | tesseract stdin stdout -l eng --psm 6 2>/dev/null
    else
        tesseract "$snapshot" stdout -l eng --psm 11 2>/dev/null
    fi
}
poll_screen() {
    local pattern=$1 snapshot=$2
    for _ in {1..20}; do
        kill -0 "$app" 2>/dev/null || { printf 'App encerrou antes de mostrar %s\n' "$pattern" >&2; return 1; }
        if python3 "$driver" shot "$snapshot" &&
            screen_text "$snapshot" "$pattern" | grep -Fi "$pattern" >/dev/null; then
            return 0
        fi
        sleep 0.5
    done
    printf 'Texto não apareceu na captura: %s\n' "$pattern" >&2
    return 1
}
start primeira-abertura
poll_screen 'Buscar em todos os projetos' "$evidence/01-abertura.png"
grep -F "$work/extracted/libcoreclr.so" "/proc/$app/maps" | awk '{print $NF}' | sort -u > "$evidence/runtime-coreclr-path.txt"
test -s "$evidence/runtime-coreclr-path.txt"
# Geometria deliberadamente fixa para o layout desktop deste laboratório; OCR e bytes validam resultados, não as coordenadas.
python3 "$driver" click 502 280
poll_screen "$fixture" "$evidence/02-nota.png"
python3 "$driver" click 1204 39 # Fonte
python3 "$driver" click 450 258 # conteúdo, não propriedades
python3 "$driver" key End Control_L
python3 "$driver" key Return
python3 "$driver" key Return
python3 "$driver" type "$marker"
for _ in {1..30}; do
    grep -Fxq "$marker" "$note" && break
    kill -0 "$app" 2>/dev/null
    sleep 0.5
done
grep -Fxq "$marker" "$note" || { echo 'Edição UI não persistiu' >&2; exit 1; }
poll_screen "$marker" "$evidence/03-edicao.png"
sha256sum "$note" | cut -d' ' -f1 > "$evidence/note-before-restart.sha256"
cleanup
app=
start reabertura
# Há builds que voltam ao editor, e builds que voltam à área de trabalho.
python3 "$driver" shot "$evidence/04-reabertura.png"
for _ in {1..20}; do
    kill -0 "$app" 2>/dev/null
    python3 "$driver" shot "$evidence/04-reabertura.png"
    words=$(tesseract "$evidence/04-reabertura.png" stdout -l eng --psm 11 2>/dev/null)
    screen_text "$evidence/04-reabertura.png" "$marker" | grep -Fi "$marker" >/dev/null && break
    if grep -Fi 'Buscar em todos os projetos' <<< "$words" >/dev/null; then
        python3 "$driver" click 502 280
        break
    fi
    sleep 0.5
done
poll_screen "$marker" "$evidence/04-reabertura.png"
sha256sum "$note" | cut -d' ' -f1 > "$evidence/note-after-restart.sha256"
cmp "$evidence/note-before-restart.sha256" "$evidence/note-after-restart.sha256"
echo 'App extraído abriu, editou, persistiu e reabriu a nota por UI.'
JOURNEY

mode='fontes padrão do ambiente'
if [[ -s $evidence/inter-fixture.sha256 ]]; then mode='condicionado à fixture Inter do laboratório'; fi
printf 'PASS — Linux x64: build, pacote extraído, UI Xvfb, edição e reabertura; %s. Sem assinatura, aparelho, instalação de sistema ou publicação.\n' "$mode" > "$evidence/result.txt"
cat "$evidence/result.txt"
