#!/usr/bin/env python3
"""24 h soak (docs/autonomia/SOAK.md): real server, stub model ("[stub]", not AI), a 10-minute trigger, a service restart every 3 h,
CPU/RSS/disk/executions sampled every 5 min into soak.csv. Usage: soak.py --bin <institution> --data <dir> --out <dir> [--hours 24]"""
import argparse, json, os, signal, subprocess, sys, time, urllib.request, csv
ap = argparse.ArgumentParser(); ap.add_argument("--bin"); ap.add_argument("--data"); ap.add_argument("--out"); ap.add_argument("--hours", type=float, default=24)
a = ap.parse_args(); os.makedirs(a.out, exist_ok=True); os.makedirs(a.data, exist_ok=True)
BASE = "http://127.0.0.1:8761"; TOKEN = None
def http(m, p, b=None):
    r = urllib.request.Request(BASE + p, method=m, data=json.dumps(b).encode() if b is not None else None, headers={"Content-Type": "application/json", **({"Authorization": "Bearer " + TOKEN} if TOKEN else {})})
    with urllib.request.urlopen(r, timeout=30) as x: return json.loads(x.read() or b"null")
def cmd(n, b=None): return http("POST", "/api/v1/commands/" + n, b or {})["data"]
srv = None
def start():
    global srv
    srv = subprocess.Popen([a.bin, "serve", "--data", a.data, "--urls", BASE], stdout=open(os.path.join(a.out, "servidor.log"), "a"), stderr=subprocess.STDOUT, env=dict(os.environ, DOTNET_ROOT=os.path.expanduser("~/.dotnet")))
    for _ in range(120):
        try:
            if http("GET", "/ready")["status"] == "ready": return
        except Exception: time.sleep(0.5)
    raise SystemExit("no start")
def stat(pid):
    try:
        f = open(f"/proc/{pid}/stat").read().split(); rss = int(open(f"/proc/{pid}/statm").read().split()[1]) * 4096
        return (int(f[13]) + int(f[14])) / os.sysconf("SC_CLK_TCK"), rss
    except Exception: return None, None
def du(p): return sum(os.path.getsize(os.path.join(d, f)) for d, _, fs in os.walk(p) for f in fs)
stub = subprocess.Popen([sys.executable, "-I", os.path.join(os.path.dirname(__file__), "planner_stub.py"), "8798"])
try:
    start()
    TOKEN = http("POST", "/api/v1/bootstrap", {"install_code": open(os.path.join(a.data, "install-code.txt")).read().strip(), "owner_name": "Dono (soak)"})["data"]["token"]
    prov = cmd("providers.create", {"name": "stub (não é IA)", "base_url": "http://127.0.0.1:8798/v1", "default_model": "stub/planner", "cost_policy": "declared_free"})["id"]
    ag = cmd("agents.create", {"name": "Vigia", "provider_id": prov, "model": "stub/planner", "tools": ["missions.*"]})["id"]
    cmd("triggers.create", {"agent_id": ag, "kind": "interval", "spec": "600", "prompt": "verifique pendências"})
    w = csv.writer(open(os.path.join(a.out, "soak.csv"), "w", buffering=1)); w.writerow(["t_h", "pid", "cpu_s", "rss_mb", "disk_mb", "executions", "failed", "restarts"])
    t0 = time.time(); restarts = 0; last_restart = t0
    while time.time() - t0 < a.hours * 3600:
        if time.time() - last_restart > 3 * 3600:
            srv.send_signal(signal.SIGKILL); srv.wait(); time.sleep(5); start(); restarts += 1; last_restart = time.time()
        try:
            ex = cmd("executions.list", {"agent_id": ag}); failed = sum(1 for e in ex if e["state"] == "failed")
        except Exception as e: ex, failed = [], f"erro:{e}"
        cpu, rss = stat(srv.pid)
        w.writerow([round((time.time() - t0) / 3600, 3), srv.pid, cpu, rss and round(rss / 1e6, 1), round(du(a.data) / 1e6, 2), len(ex), failed, restarts]); sys.stdout.flush()
        time.sleep(300)
    print("SOAK FIM")
finally:
    stub.terminate()
    if srv and srv.poll() is None: srv.terminate()
