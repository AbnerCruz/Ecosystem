#!/usr/bin/env python3
"""Blender proof against the REAL server process. Real: server, team created by the assistant through the product, grants,
queue, bwrap executor running Blender 4 + Xvfb, window capture, artifacts with SHA-256, review, export.
SIMULATED: inference (equipe_stub.py, "[stub]", not AI). No credential. The owner only configures the assistant
(the app's switches: organize, run programs, create helpers) and sends ONE order.
Usage: prova_blender.py --bin <institution> --data <empty dir> --out <dir>"""
import argparse, json, os, subprocess, sys, time, urllib.request, zipfile, io
ap = argparse.ArgumentParser(); ap.add_argument("--bin"); ap.add_argument("--data"); ap.add_argument("--out")
a = ap.parse_args(); os.makedirs(a.out, exist_ok=True); os.makedirs(a.data, exist_ok=True)
BASE = "http://127.0.0.1:8771"; TOKEN = None
LOG = open(os.path.join(a.out, "linha-do-tempo.log"), "w")
def log(*x):
    l = time.strftime("%H:%M:%S ") + " ".join(map(str, x)); print(l, flush=True); LOG.write(l + "\n"); LOG.flush()
def raw(path):
    return urllib.request.urlopen(urllib.request.Request(BASE + path, headers={"Authorization": "Bearer " + TOKEN}), timeout=60).read()
def http(m, p, b=None):
    r = urllib.request.Request(BASE + p, method=m, data=json.dumps(b).encode() if b is not None else None, headers={"Content-Type": "application/json", **({"Authorization": "Bearer " + TOKEN} if TOKEN else {})})
    with urllib.request.urlopen(r, timeout=60) as x: return json.loads(x.read() or b"null")
def cmd(n, b=None): return http("POST", "/api/v1/commands/" + n, b or {})["data"]
stub = subprocess.Popen([sys.executable, "-I", os.path.join(os.path.dirname(os.path.abspath(__file__)), "equipe_stub.py"), "8797"])
# The owner's server setting: programs may use up to 4 GB (Blender needs more than the 512 MB default). Isolation unchanged.
srv = subprocess.Popen([a.bin, "serve", "--data", a.data, "--urls", BASE], stdout=open(os.path.join(a.out, "servidor.log"), "a"), stderr=subprocess.STDOUT,
                       env=dict(os.environ, DOTNET_ROOT=os.path.expanduser("~/.dotnet"), INSTITUTION_EXEC_MAX_MEMORY_MB="4096"))
try:
    for _ in range(120):
        try:
            if http("GET", "/ready")["status"] == "ready": break
        except Exception: time.sleep(0.5)
    TOKEN = http("POST", "/api/v1/bootstrap", {"install_code": open(os.path.join(a.data, "install-code.txt")).read().strip(), "owner_name": "Dono (teste)"})["data"]["token"]
    st = cmd("instance.status"); log("instância nova e privada; agentes:", st.get("counts", st).get("agents"), "sandbox:", json.dumps(st.get("sandbox"))[:160])
    prov = cmd("providers.create", {"name": "Equipe stub (não é IA)", "base_url": "http://127.0.0.1:8797/v1", "default_model": "stub/equipe", "cost_policy": "declared_free"})["id"]
    mai = cmd("agents.create", {"name": "Mai", "description": "Assistente pessoal (coordenação)", "provider_id": prov, "model": "stub/equipe", "max_steps": 40,
                                "instructions": "Papel: Coordenação. Você é o assistente pessoal do dono.",
                                "tools": ["messages.*", "missions.*", "knowledge.*", "files.*", "artifacts.*", "exec.run", "agents.create", "grants.create"]})["id"]
    # Exactly what AssistantSetup does with organize + exec + helpers switched on.
    for act, deleg in [("missions.*", True), ("artifacts.*", True), ("exec.run", True), ("agents.create", False), ("grants.create", False)]:
        cmd("grants.create", {"subject_id": mai, "action": act, "scope": "instance", "delegable": deleg, "requires_approval": False})
    conv = cmd("conversations.create", {"title": "Mai", "participants": [mai], "kind": "direct"})["id"]
    cmd("messages.send", {"conversation_id": conv, "body": "Monte uma equipe e faça um farol low poly no Blender: alguém modela e outra pessoa revisa o arquivo. Me entregue o .blend e um print da janela do Blender."})
    log("UMA ordem enviada pelo dono; nenhuma outra ação dele daqui em diante")
    mid = None; t0 = time.time()
    while time.time() - t0 < 900:
        ms = [m for m in cmd("missions.list", {}) if "Farol" in m["title"]]
        if ms:
            mid = ms[0]["id"]
            if ms[0]["state"] in ("done", "failed", "cancelled"): break
        time.sleep(3)
    m = cmd("missions.get", {"id": mid}); log("missão", mid, "estado:", m["state"], "responsável:", m.get("assignee_name"), "revisora:", m.get("reviewer_name"))
    arts = cmd("artifacts.list", {"mission_id": mid})
    for x in arts:
        open(os.path.join(a.out, x["name"]), "wb").write(raw(f"/api/v1/artifacts/{x['id']}/content")); log("artefato", x["name"], x["size"], "bytes sha256", x["sha256"][:16], "por", x.get("source") or x.get("created_by"))
    zipf = cmd("missions.export_package", {"id": mid})["file"]
    open(os.path.join(a.out, "missao.zip"), "wb").write(raw("/api/v1/files/handoff/" + zipf))
    open(os.path.join(a.out, "MISSION.md"), "w").write(zipfile.ZipFile(io.BytesIO(open(os.path.join(a.out, "missao.zip"), "rb").read())).read("MISSION.md").decode())
    agents = {g["id"]: g["name"] for g in cmd("agents.list", {})}
    runs = []
    for gid, name in agents.items():
        for e in cmd("executions.list", {"agent_id": gid}):
            lg = cmd("executions.log", {"id": e["id"]})["log"]
            runs.append({"agente": name, "execucao": e["id"], "gatilho": e["trigger"], "estado": e["state"],
                         "ferramentas": [l["data"]["tool"] for l in lg if l["kind"] == "tool_call"]})
    created = [e for e in cmd("events.list", {"limit": 1000}) if e.get("type") in ("agent.created", "grant.created", "mission.created", "mission.review", "mission.done", "artifact.created")] if True else []
    res = {"inferencia": "SIMULADA (equipe_stub.py, [stub]); nenhuma credencial", "execucao": "REAL (servidor, fila, bwrap, Blender 4.0.2, Xvfb, captura da janela)",
           "missao": {k: m.get(k) for k in ("id", "title", "state", "result", "assignee_name", "reviewer_name")},
           "agentes_criados_pela_coordenacao": [n for n in agents.values() if n != "Mai"],
           "artefatos": [{k: x.get(k) for k in ("name", "version", "size", "sha256", "media_type")} for x in arts], "execucoes": runs,
           "eventos": [{k: e.get(k) for k in ("type", "subject_id", "actor_id", "at", "created_at")} for e in created]}
    json.dump(res, open(os.path.join(a.out, "resultado.json"), "w"), ensure_ascii=False, indent=2)
    ok = m["state"] == "done" and {"farol.blend", "janela-blender.png"} <= {x["name"] for x in arts}
    log("RESULTADO:", "PASSOU" if ok else "FALHOU")
finally:
    stub.terminate(); srv.terminate()
