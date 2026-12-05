#!/usr/bin/env python3
"""Autonomy proof against the REAL server process (docs/autonomia/PROVA.md).

What is real: the server binary, SQLite, triggers, queue, leases, the crash and restart, the bwrap executor running real
Python code and unittest, artifacts with SHA-256, review, export. What is NOT real: inference. The model is planner_stub.py,
a fixed plan labelled "[stub]". No provider credential is used.

Usage: prova.py --bin <institution> --data <empty dir> --out <evidence dir> [--port 8751] [--stub-port 8799]
"""
import argparse, json, os, signal, subprocess, sys, time, urllib.request, zipfile, io, hashlib

ap = argparse.ArgumentParser()
ap.add_argument("--bin", required=True); ap.add_argument("--data", required=True); ap.add_argument("--out", required=True)
ap.add_argument("--port", type=int, default=8751); ap.add_argument("--stub-port", type=int, default=8799)
a = ap.parse_args()
os.makedirs(a.out, exist_ok=True)
BASE = f"http://127.0.0.1:{a.port}"
LOG = open(os.path.join(a.out, "linha-do-tempo.log"), "w")
def log(*x):
    line = time.strftime("%H:%M:%S ") + " ".join(str(i) for i in x); print(line); LOG.write(line + "\n"); LOG.flush()

def http(method, path, body=None, token=None):
    req = urllib.request.Request(BASE + path, method=method, data=json.dumps(body).encode() if body is not None else None,
                                 headers={"Content-Type": "application/json", **({"Authorization": "Bearer " + token} if token else {})})
    with urllib.request.urlopen(req, timeout=30) as r: return json.loads(r.read() or b"null")
def cmd(name, args=None): return http("POST", "/api/v1/commands/" + name, args or {}, TOKEN)["data"]

server = None
def start_server():
    global server
    env = dict(os.environ, DOTNET_ROOT=os.environ.get("DOTNET_ROOT", os.path.expanduser("~/.dotnet")))
    server = subprocess.Popen([a.bin, "serve", "--data", a.data, "--urls", BASE], stdout=open(os.path.join(a.out, "servidor.log"), "a"), stderr=subprocess.STDOUT, env=env)
    for _ in range(120):
        try:
            if http("GET", "/ready")["status"] == "ready": log("servidor pronto, pid", server.pid); return
        except Exception: time.sleep(0.5)
    raise SystemExit("server did not start")

stub = subprocess.Popen([sys.executable, "-I", os.path.join(os.path.dirname(__file__), "planner_stub.py"), str(a.stub_port)])
try:
    start_server()
    code = open(os.path.join(a.data, "install-code.txt")).read().strip()
    TOKEN = http("POST", "/api/v1/bootstrap", {"install_code": code, "owner_name": "Dono (teste)"})["data"]["token"]
    log("instalação limpa; dono entrou")
    empty = cmd("instance.status"); log("estado inicial:", json.dumps(empty.get("counts", empty))[:300])

    # What the app does in "Configurar meu assistente" (UX slice 1 + the permissions the owner toggles there).
    prov = cmd("providers.create", {"name": "Planner stub (não é IA)", "base_url": f"http://127.0.0.1:{a.stub_port}/v1", "default_model": "stub/planner", "cost_policy": "declared_free"})["id"]
    mai = cmd("agents.create", {"name": "Mai", "description": "Assistente pessoal", "provider_id": prov, "model": "stub/planner", "max_steps": 40,
                                "instructions": "Você é o assistente pessoal do dono.",
                                "tools": ["messages.*", "missions.*", "files.*", "exec.run", "artifacts.*", "triggers.*", "agents.create", "grants.create"]})["id"]
    for act, deleg in [("missions.*", True), ("exec.run", False), ("artifacts.*", True), ("triggers.create", False), ("triggers.fire", False), ("agents.create", False), ("grants.create", False)]:
        cmd("grants.create", {"subject_id": mai, "action": act, "scope": "instance", "delegable": deleg, "requires_approval": False})
    log("assistente configurado pelo dono:", mai)

    conv = cmd("conversations.create", {"title": "Mai", "participants": [mai], "kind": "direct"})["id"]
    order = "Crie um módulo Python com soma e divisão e testes; trabalhe nisso no próximo minuto, rode os testes e me entregue revisado."
    cmd("messages.send", {"conversation_id": conv, "body": order})
    log("UMA ordem enviada; o app é fechado a partir daqui (nenhuma outra ação do dono)")

    def mission():
        ms = [m for m in cmd("missions.list", {}) if m["title"] == "Calculadora com testes"]
        return ms[0] if ms else None
    # Wait for the scheduled wake and for exec.run to be in flight, then kill the service (crash, not graceful).
    killed_at = None
    deadline = time.time() + 300
    while time.time() < deadline:
        m = mission()
        if m:
            for e in cmd("executions.list", {"agent_id": mai}):
                if e["trigger"].startswith("trigger:"):
                    lg = cmd("executions.log", {"id": e["id"]})["log"]
                    if any(l["kind"] == "tool_call" and l["data"]["tool"] == "exec.run" for l in lg) and not any(l["kind"] == "tool_result" and l["data"]["tool"] == "exec.run" for l in lg):
                        time.sleep(3)
                        log("exec.run em andamento na execução", e["id"], "-> matando o serviço (SIGKILL)")
                        server.send_signal(signal.SIGKILL); server.wait(); killed_at = e["id"]; break
        if killed_at: break
        time.sleep(1)
    if not killed_at: raise SystemExit("did not reach exec.run in time")
    time.sleep(5)
    start_server()
    log("serviço reiniciado; aguardando a missão terminar")
    deadline = time.time() + 600
    while time.time() < deadline:
        m = mission()
        if m and m["state"] in ("done", "failed", "cancelled"): break
        time.sleep(3)
    time.sleep(70)  # one more trigger firing: must not redo the delivered work
    m = cmd("missions.get", {"id": mission()["id"]})
    arts = cmd("artifacts.list", {"mission_id": m["id"]})
    runs = cmd("executions.list", {"agent_id": mai}) + [r for ag in cmd("agents.list", {}) if ag["name"] == "Revisora" for r in cmd("executions.list", {"agent_id": ag["id"]})]
    events = cmd("events.list", {"limit": 1000}) if "events.list" else []
    ev = events if isinstance(events, list) else events.get("items", [])
    def count(t): return sum(1 for e in ev if e.get("type") == t and e.get("subject_id") in (m["id"], killed_at))
    report = next(x for x in arts if x["name"] == "relatorio-testes.txt")
    report_text = cmd("artifacts.read", {"id": report["id"]})["content"]
    zipf = cmd("missions.export_package", {"id": m["id"]})["file"]
    zbytes = urllib.request.urlopen(urllib.request.Request(BASE + "/api/v1/files/handoff/" + zipf, headers={"Authorization": "Bearer " + TOKEN})).read()
    md = zipfile.ZipFile(io.BytesIO(zbytes)).read("MISSION.md").decode()
    open(os.path.join(a.out, "MISSION.md"), "w").write(md)
    open(os.path.join(a.out, "relatorio-testes.txt"), "w").write(report_text)
    interrupted = [l for l in cmd("executions.log", {"id": killed_at})["log"] if l["kind"] in ("recovered", "tool_result") ]
    result = {
        "inferencia": "SIMULADA (planner_stub.py, rotulada [stub]); nenhuma credencial de provedor usada",
        "execucao": "REAL (servidor, gatilho, fila, SIGKILL e reinício, bwrap + python3 unittest)",
        "missao": {k: m.get(k) for k in ("id", "title", "state", "result", "assignee_name", "reviewer_name")},
        "artefatos": [{k: x[k] for k in ("name", "version", "sha256", "size", "source")} for x in arts],
        "artefatos_duplicados": len(arts) != len({x["name"] for x in arts}) or any(x["version"] != 1 for x in arts),
        "submissoes": count("mission.review"), "aceites": count("mission.done"), "ferramenta_interrompida": count("execution.tool_interrupted"),
        "execucao_interrompida": killed_at,
        "retomada": [{"kind": l["kind"], "tool": (l["data"] or {}).get("tool"), "status": (l["data"] or {}).get("status")} for l in interrupted],
        "relatorio_ok": "OK" in report_text and "FAILED" not in report_text,
        "md_tem_resultado_e_revisao": ("## Resultado" in md and "## Revisão" in md and "aceita" in md),
        "execucoes": [{k: r.get(k) for k in ("id", "agent_name", "trigger", "state", "usage")} for r in runs],
    }
    json.dump(result, open(os.path.join(a.out, "resultado.json"), "w"), ensure_ascii=False, indent=2)
    ok = m["state"] == "done" and not result["artefatos_duplicados"] and result["submissoes"] == 1 and result["aceites"] == 1 and result["relatorio_ok"] and result["ferramenta_interrompida"] == 1
    log("RESULTADO:", "PASSOU" if ok else "FALHOU", json.dumps({k: result[k] for k in ("artefatos_duplicados", "submissoes", "aceites", "ferramenta_interrompida", "relatorio_ok")}))
    sys.exit(0 if ok else 1)
finally:
    stub.terminate()
    if server and server.poll() is None: server.terminate(); server.wait()
