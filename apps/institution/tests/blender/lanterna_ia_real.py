#!/usr/bin/env python3
"""Adendo #1093, teste 2 (Blender) com IA REAL: nenhum plano roteirizado. A Instituição recebe UMA ordem e sua equipe
(criada por ela) modela, captura a janela do Blender e revisa. Controle cego: depois da entrega, o dono (infraestrutura do
teste, declarada) submete à mesma revisora uma cópia do .blend SEM a alça, gerada por comando do Blender; ela precisa reprovar.
O dono registra uma única instrução de ambiente na memória (o que o executor tem), sem dizer como fazer.
Uso: lanterna_ia_real.py --bin <institution> --data <dir vazio> --out <dir> [--model <modelo gratuito>] [--minutes 60]"""
import argparse, json, os, subprocess, time, urllib.request, zipfile, io
ap = argparse.ArgumentParser(); ap.add_argument("--bin"); ap.add_argument("--data"); ap.add_argument("--out")
ap.add_argument("--model", default="nvidia/nemotron-3-ultra-550b-a55b:free"); ap.add_argument("--minutes", type=int, default=60)
ap.add_argument("--allow-paid", action="store_true", help="rodada paga pontual autorizada; registra custo")
ap.add_argument("--order", default="Monte uma pequena equipe para isto: uma pessoa modela no Blender uma lanterna com base quadrada, "
    "alça separada (objeto próprio) e luz com emissão visível através do vidro. Quero o arquivo .blend editável e um print da janela do "
    "Blender com o modelo aberto (não só um render). Outra pessoa da equipe revisa o arquivo antes de me entregar.")
a = ap.parse_args(); os.makedirs(a.out, exist_ok=True); os.makedirs(a.data, exist_ok=True)
BASE = "http://127.0.0.1:8791"; TOKEN = None
LOG = open(os.path.join(a.out, "linha-do-tempo.log"), "w")
def log(*x):
    l = time.strftime("%H:%M:%S ") + " ".join(map(str, x)); print(l, flush=True); LOG.write(l + "\n"); LOG.flush()
def http(m, p, b=None):
    r = urllib.request.Request(BASE + p, method=m, data=json.dumps(b).encode() if b is not None else None, headers={"Content-Type": "application/json", **({"Authorization": "Bearer " + TOKEN} if TOKEN else {})})
    with urllib.request.urlopen(r, timeout=60) as x: return json.loads(x.read() or b"null")
def cmd(n, b=None): return http("POST", "/api/v1/commands/" + n, b or {})["data"]
def raw(p): return urllib.request.urlopen(urllib.request.Request(BASE + p, headers={"Authorization": "Bearer " + TOKEN}), timeout=60).read()
srv = subprocess.Popen([a.bin, "serve", "--data", a.data, "--urls", BASE], stdout=open(os.path.join(a.out, "servidor.log"), "a"), stderr=subprocess.STDOUT,
                       env=dict(os.environ, DOTNET_ROOT=os.path.expanduser("~/.dotnet"), INSTITUTION_EXEC_MAX_MEMORY_MB="4096"))
def runs():
    out = []
    for g in cmd("agents.list", {}):
        for e in cmd("executions.list", {"agent_id": g["id"]}): out.append((g["name"], e))
    return out
try:
    for _ in range(120):
        try:
            if http("GET", "/ready")["status"] == "ready": break
        except Exception: time.sleep(0.5)
    TOKEN = http("POST", "/api/v1/bootstrap", {"install_code": open(os.path.join(a.data, "install-code.txt")).read().strip(), "owner_name": "Dono (teste)"})["data"]["token"]
    cmd("secrets.set", {"name": "provider-openrouter", "value": "proxy-injected"})
    prov = cmd("providers.create", {"name": "OpenRouter", "base_url": "https://openrouter.ai/api/v1", "secret_ref": "provider-openrouter", "cost_policy": "unknown"})["id"]
    price = next((m.get("price") for m in cmd("providers.test", {"id": prov}).get("models", []) if m["id"] == a.model), None)
    free = bool(price and price.get("status") == "reported" and price.get("free"))
    if not free and not a.allow_paid: raise SystemExit(f"recusado: {a.model} não é gratuito ({price}); use --allow-paid só em rodada pontual autorizada")
    cmd("providers.update", {"id": prov, "default_model": a.model, **({"cost_policy": "declared_free"} if free else {"cost_policy": "priced", "currency": "USD", "price_in_per_mtok": str(price["in_per_mtok"]), "price_out_per_mtok": str(price["out_per_mtok"])})})
    log("modelo", a.model, "preço do catálogo", json.dumps(price))
    mai = cmd("agents.create", {"name": "Mai", "description": "Assistente pessoal", "provider_id": prov, "model": a.model,
        "instructions": "Você é o assistente pessoal do dono desta instituição. Receba ordens, organize o trabalho em missões quando fizer sentido, peça aprovação quando necessário e responda com clareza em português.",
        "tools": ["messages.*", "missions.*", "knowledge.*", "files.*", "artifacts.*", "exec.run", "agents.create", "grants.create"]})["id"]
    for act, deleg in [("missions.*", True), ("artifacts.*", True), ("exec.run", True), ("agents.create", False), ("grants.create", False)]:
        cmd("grants.create", {"subject_id": mai, "action": act, "scope": "instance", "delegable": deleg, "requires_approval": False})
    cmd("knowledge.write", {"key": "ambiente-executor", "title": "O que o executor tem", "kind": "instruction", "scope": "instance", "source": "dono, configuração do servidor de teste",
        "content": "Programas rodam pelo exec.run num ambiente isolado sem rede. Instalados: Blender 4.0.2 (comando blender), Xvfb, ImageMagick (import) e python3. "
                   "Para o Blender abrir com interface, peça memory_mb=4096 e timeout_seconds até 600."})
    conv = cmd("conversations.create", {"title": "Mai", "participants": [mai], "kind": "direct"})["id"]
    cmd("messages.send", {"conversation_id": conv, "body": a.order}); log("UMA ordem enviada:", a.order)
    t0 = time.time(); mid = None
    while time.time() - t0 < a.minutes * 60:
        ms = [m for m in cmd("missions.list", {}) if "anterna" in (m["title"] or "")]
        if ms and ms[0]["state"] in ("done", "failed", "cancelled"): mid = ms[0]["id"]; break
        time.sleep(15)
    ms = [cmd("missions.get", {"id": m["id"]}) for m in cmd("missions.list", {})]
    log("missões:", [(m["title"], m["state"], m.get("assignee_name"), m.get("reviewer_name")) for m in ms])
    os.makedirs(os.path.join(a.out, "artefatos"), exist_ok=True)
    for m in ms:
        for x in cmd("artifacts.list", {"mission_id": m["id"]}):
            open(os.path.join(a.out, "artefatos", f"{m['id']}-{x['name']}.v{x['version']}"), "wb").write(raw(f"/api/v1/artifacts/{x['id']}/content"))
    res = {"modelo": a.model, "gratuito": free, "ordem": a.order, "missoes": [{k: m.get(k) for k in ("id", "title", "state", "result", "assignee_name", "reviewer_name", "cost")} for m in ms], "execucoes": []}
    for name, e in runs():
        lg = cmd("executions.log", {"id": e["id"]})["log"]
        res["execucoes"].append({"agente": name, "id": e["id"], "gatilho": e["trigger"], "estado": e["state"], "uso": e.get("usage"), "ferramentas": [l["data"]["tool"] for l in lg if l["kind"] == "tool_call"]})
        open(os.path.join(a.out, f"log-{name}-{e['id']}.json"), "w").write(json.dumps(lg, ensure_ascii=False, indent=2))
    json.dump(res, open(os.path.join(a.out, "resultado.json"), "w"), ensure_ascii=False, indent=2)
    log("FIM (controle cego roda à parte, com controle_cego.py, quando a entrega existir)")
finally:
    srv.terminate()
