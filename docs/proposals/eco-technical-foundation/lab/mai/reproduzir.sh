#!/usr/bin/env bash
# Only an isolated laboratory. The input checkout is read through git archive.
set -euo pipefail
repo=${1:?Usage: bash reproduzir.sh /path/to/Ecosystem}
sha=6e90b2c7e260f1df00495561da2aa617fcd7a668
dotnet_bin=$(command -v "${DOTNET_BIN:-dotnet}")
sdk="$("$dotnet_bin" --version)"
if [[ "$sdk" != 10.0.404 ]]; then
  echo 'For the recorded baseline use SDK 10.0.404 (.NET 10.0.15).' >&2
  exit 2
fi
tool_root=${DOTNET_ROOT:-$(dirname "$(readlink -f "$dotnet_bin")")}
script_dir=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
lab=$(mktemp -d)
p=''
trap 'if [[ -n "$p" ]]; then kill "$p" 2>/dev/null || :; fi; rm -rf -- "$lab"' EXIT
mkdir -p "$lab"/{nuget,home,run,cli,rebuild,exec}
export HOME="$lab/home" DOTNET_CLI_HOME="$lab/cli" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
export XDG_RUNTIME_DIR="$lab/run" XDG_DATA_HOME="$lab/home/share" XDG_CACHE_HOME="$lab/home/cache"
export NUGET_PACKAGES="$lab/nuget/packages" NUGET_HTTP_CACHE_PATH="$lab/nuget/http" NUGET_SCRATCH="$lab/nuget/scratch"
git -C "$repo" archive "$sha" apps/institution/{Directory.Build.props,global.json,VERSION,tests/Institution.Tests,src/Institution.Core} |
  tar -x -C "$lab/rebuild" --exclude=bin --exclude=obj
(
  cd "$lab/rebuild/apps/institution"
  "$dotnet_bin" build tests/Institution.Tests
  "$dotnet_bin" run --no-build --project tests/Institution.Tests
)
cp -a "$lab/rebuild/apps/institution/tests/Institution.Tests/bin/Debug/net10.0/." "$lab/exec"
cp -- "$script_dir"/{CrashLab.cs,BudgetLab.cs} "$lab/exec"
cd "$lab/exec"
ref=$(find "$tool_root/packs/Microsoft.NETCore.App.Ref" -path '*/ref/net10.0' -type d | head -n1)
refs=()
for file in "$ref"/*.dll; do refs+=("-r:$file"); done
for prog in CrashLab BudgetLab; do
  cp Institution.Tests.deps.json "$prog.deps.json"
  cp Institution.Tests.runtimeconfig.json "$prog.runtimeconfig.json"
  "$dotnet_bin" "$tool_root/sdk/$sdk/Roslyn/bincore/csc.dll" -nologo -langversion:preview "${refs[@]}" \
    -r:Institution.Core.dll -r:Institution.Tests.dll -r:Microsoft.Data.Sqlite.dll -out:"$prog.dll" "$prog.cs"
done
sha256sum Institution.Core.dll Institution.Tests.dll CrashLab.cs BudgetLab.cs
for run in 1 2 3; do
  "$dotnet_bin" CrashLab.dll kickoff "$lab/data$run" "$lab/exec$run-marker" > "$lab/kickoff$run.log" 2>&1 &
  p=$!
  for _ in $(seq 200); do
    [[ ! -f "$lab/exec$run-marker.ready" ]] || break
    sleep .05
  done
  if [[ ! -f "$lab/exec$run-marker.ready" ]]; then cat "$lab/kickoff$run.log"; exit 1; fi
  kill -KILL "$p"
  set +e
  wait "$p"
  rc=$?
  set -e
  p=''
  printf 'run=%s killed=%s\n' "$run" "$rc"
  [[ "$rc" == 137 ]]
  python3 - "$lab/data$run/institution.db" <<'PY'
import sqlite3, sys, json
with sqlite3.connect(f"file:{sys.argv[1]}?mode=ro", uri=True) as db:
    state, cp = db.execute("SELECT state,checkpoint FROM executions").fetchone()
    orgs, = db.execute("SELECT COUNT(*) FROM organizations").fetchone()
    receipts, = db.execute("SELECT COUNT(*) FROM idempotency WHERE command='organizations.create'").fetchone()
    pending = json.loads(cp)["pending"][0]["state"]
    print(f"before restart: state={state} pending={pending} orgs={orgs} committed_idempotency={receipts}")
    assert (state, pending, orgs, receipts) == ("running", "started", 1, 1)
PY
  "$dotnet_bin" CrashLab.dll recover "$lab/data$run" "$lab/exec$run-marker"
done
set +e
"$dotnet_bin" BudgetLab.dll
rc=$?
set -e
printf 'budget_oracle_rc=%s (0 = correct; 42 = baseline defect reproduced; others = unexpected outcome)\n' "$rc"
exit "$rc"
