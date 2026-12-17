#!/usr/bin/env bash
# Read-only inventory. Never deploys, modifies Tailscale, or emits IPs, hostnames or secrets.
set -euo pipefail
export LC_ALL=C
command -v python3 >/dev/null || { echo 'python3 unavailable'; exit 2; }
exec python3 - "$@" <<'PY'
import argparse, json, os, pathlib, platform, shutil, subprocess

p = argparse.ArgumentParser(description="Read-only pilot target readiness inventory")
p.add_argument("--directory", required=True, help="proposed not-yet-created private pilot directory")
p.add_argument("--port", type=int, action="append", default=[], help="proposed loopback or ingress port; repeat as needed")
a = p.parse_args()
if any(not 1024 <= v <= 65535 and v != 443 for v in a.port):
    p.error("ports must be 443 or 1024–65535")
if not pathlib.Path(a.directory).is_absolute() or ".." in pathlib.Path(a.directory).parts:
    p.error("directory must be absolute with no parent traversal")
path = pathlib.Path(a.directory)
ancestor = path
while not ancestor.exists():
    ancestor = ancestor.parent
if any(parent.is_symlink() for parent in (path, *path.parents)):
    p.error("pilot path and ancestors may not be symbolic links")
def mem():
    lines = pathlib.Path("/proc/meminfo").read_text().splitlines()
    return {k.rstrip(":"): int(v) * 1024 for k, v, *_ in map(str.split, lines) if k in ("MemTotal:", "MemAvailable:", "SwapFree:")}
def available(name):
    return shutil.which(name) is not None
def ts(args):
    if not available("tailscale"):
        return None
    try:
        r = subprocess.run(["tailscale", *args], timeout=5, text=True, capture_output=True, check=True)
        obj = json.loads(r.stdout or "null")
        return obj if isinstance(obj,dict) else None
    except (OSError, subprocess.SubprocessError, ValueError):
        return None
occupied = set()
ports_known = True
for proto in ("tcp", "tcp6"):
    try:
        lines = pathlib.Path(f"/proc/net/{proto}").read_text().splitlines()[1:]
        for row in lines:
            fields = row.split()
            if fields[3] == "0A":
                occupied.add(int(fields[1].rsplit(":",1)[1],16))
    except (OSError, IndexError, ValueError):
        ports_known = False
status = ts(["status","--json"])
serve = ts(["serve","status","--json"])
funnel = ts(["funnel","status","--json"])
result = {
    "mode": "read-only-no-deploy",
    "host": {"architecture": platform.machine(), "cpu_count_visible": hasattr(os,"sched_getaffinity") and len(os.sched_getaffinity(0)) or os.cpu_count(), "memory_bytes": mem()},
    "pilot_volume": {"existing_target": path.exists(), "parent_writable_estimate": os.access(ancestor, os.W_OK | os.X_OK), "filesystem_free_bytes": shutil.disk_usage(ancestor).free},
    "proposed_ports": {str(v): ("listening" if v in occupied else ("not-observed" if ports_known else "unknown")) for v in a.port},
    "runtime_on_path": {v: available(v) for v in ("java","postgres","initdb","pg_dump","pg_restore","systemctl","docker","podman","age","restic","tailscale")},
    "tailscale": {"backend_running": status.get("BackendState") == "Running" if status else None, "has_https_dns_identity": bool((status.get("Self") or {}).get("DNSName")) if status else None,
        "serve_config_observable": serve is not None, "existing_serve_config": bool(serve) if serve is not None else None, "funnel_config_observable": funnel is not None},
    "limits": ["writability is estimated, no file or service is created", "non-listening is not an allocation", "Tailscale ACL/mobile access and capacity are not established", "existing tailnet routes intentionally not exposed"],
}
print(json.dumps(result, ensure_ascii=False, indent=2))
PY
