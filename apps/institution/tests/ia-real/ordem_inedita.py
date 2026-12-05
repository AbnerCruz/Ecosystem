#!/usr/bin/env python3
"""REAL-AI run: the Institution executes an order it has never seen, with no scripted plan.
Inference: a real model via OpenRouter (credential injected by the session's network proxy; the server stores only the
placeholder "proxy-injected", the real key never enters code, prompts, logs or the data dir). Claude is NOT the runtime model. Only free routes (catalog price 0, no paid fallback; the server pauses a "free" provider that reports any charge).
The owner does what the app does (provider, model, assistant with its switches), sends ONE order, then only watches.
Mid-work the service is killed (SIGKILL) while a program runs, and restarted.
Usage: ordem_inedita.py --bin <institution> --data <empty dir> --out <dir> [--model openai/gpt-4.1-mini] [--order "..."]"""
import argparse, json, os, signal, subprocess, time, urllib.request, zipfile, io
ap = argparse.ArgumentParser(); ap.add_argument("--bin"); ap.add_argument("--data"); ap.add_argument("--out")
ap.add_argument("--model", default="nvidia/nemotron-3-ultra-550b-a55b:free"); ap.add_argument("--minutes", type=int, default=40)
ap.add_argument("--allow-paid", action="store_true", help="rodada paga pontual autorizada pelo dono; exige --budget-usd")
ap.add_argument("--budget-usd", default=None, help="teto rígido de gasto da instância, imposto pelo servidor")
ap.add_argument("--max-tokens", default=None, help="limite de saída por resposta (configuração do dono)")
ap.add_argument("--order", default="Quero uma ferramenta de linha de comando em Python que leia um extrato bancário em CSV "
    "(colunas data;descricao;valor, separador ponto e vírgula, valores com vírgula decimal e negativos para saídas) e gere um resumo "
    "em Markdown com total de entradas, total de saídas, saldo e os 3 maiores gastos. Precisa de testes automatizados que passem. "
    "Não comece agora: agende o trabalho para daqui a 1 minuto, porque vou fechar o app. Quero que outra pessoa da equipe revise antes de me entregar.")
a = ap.parse_args(); os.makedirs(a.out, exist_ok=True); os.makedirs(a.data, exist_ok=True)
BASE = "http://127.0.0.1:8781"; TOKEN = None
LOG = open(os.path.join(a.out, "linha-do-tempo.log"), "w")
def log(*x):
    l = time.strftime("%H:%M:%S ") + " ".join(map(str, x)); print(l, flush=True); LOG.write(l + "\n"); LOG.flush()
def http(m, p, b=None):
    r = urllib.request.Request(BASE + p, method=m, data=json.dumps(b).encode() if b is not None else None, headers={"Content-Type": "application/json", **({"Authorization": "Bearer " + TOKEN} if TOKEN else {})})
    with urllib.request.urlopen(r, timeout=60) as x: return json.loads(x.read() or b"null")
def cmd(n, b=None): return http("POST", "/api/v1/commands/" + n, b or {})["data"]
def raw(p): return urllib.request.urlopen(urllib.request.Request(BASE + p, headers={"Authorization": "Bearer " + TOKEN}), timeout=60).read()
srv = None
def start():
    global srv
    srv = subprocess.Popen([a.bin, "serve", "--data", a.data, "--urls", BASE], stdout=open(os.path.join(a.out, "servidor.log"), "a"), stderr=subprocess.STDOUT,
                           env=dict(os.environ, DOTNET_ROOT=os.path.expanduser("~/.dotnet")))
    for _ in range(120):
        try:
            if http("GET", "/ready")["status"] == "ready": log("servidor pronto, pid", srv.pid); return
        except Exception: time.sleep(0.5)
    raise SystemExit("server did not start")
def all_runs():
    out = []
    for g in cmd("agents.list", {}):
        for e in cmd("executions.list", {"agent_id": g["id"]}): out.append((g["name"], e))
    return out
try:
    start()
    TOKEN = http("POST", "/api/v1/bootstrap", {"install_code": open(os.path.join(a.data, "install-code.txt")).read().strip(), "owner_name": "Dono (teste)"})["data"]["token"]
    log("instância nova e privada; nenhuma equipe:", cmd("instance.status").get("counts"))
    # App flow: provider with key (here the placeholder the proxy replaces), model from the provider's catalog with its reported price.
    cmd("secrets.set", {"name": "provider-openrouter", "value": "proxy-injected"})
    prov = cmd("providers.create", {"name": "OpenRouter", "base_url": "https://openrouter.ai/api/v1", "secret_ref": "provider-openrouter", "cost_policy": "unknown"})["id"]
    test = cmd("providers.test", {"id": prov}); price = next((m.get("price") for m in test.get("models", []) if m["id"] == a.model), None)
    log("provedor testado; modelo", a.model, "preço do catálogo:", json.dumps(price))
    # Owner's standing rule (05/12): only a route the catalog reports as free; declared free so any reported charge pauses the provider.
    free = bool(price and price.get("status") == "reported" and price.get("free"))
    if free: cmd("providers.update", {"id": prov, "default_model": a.model, "cost_policy": "declared_free"})
    else:
        if not (a.allow_paid and a.budget_usd and price and price.get("status") == "reported"): raise SystemExit(f"recusado: {a.model} não é gratuito ({price}); rodada paga exige --allow-paid e --budget-usd")
        cmd("providers.update", {"id": prov, "default_model": a.model, "cost_policy": "priced", "currency": "USD", "price_in_per_mtok": str(price["in_per_mtok"]), "price_out_per_mtok": str(price["out_per_mtok"])})
        cmd("resources.create_account", {"scope": "instance", "unit": "USD", "amount": a.budget_usd, "kind": "limit", "hard": True})
        log("RODADA PAGA pontual: teto rígido da instância US$", a.budget_usd)
    if a.max_tokens: cmd("settings.set", {"key": "runs.default_max_tokens", "value": a.max_tokens}); log("limite de saída por resposta:", a.max_tokens)
    # Assistant exactly as AssistantSetup.NameAssistant creates it, all switches on.
    mai = cmd("agents.create", {"name": "Mai", "description": "Assistente pessoal", "provider_id": prov, "model": a.model,
        "instructions": "Você é o assistente pessoal do dono desta instituição. Receba ordens, organize o trabalho em missões quando fizer sentido, peça aprovação quando necessário e responda com clareza em português.",
        "tools": ["messages.*", "missions.*", "knowledge.*", "files.*", "artifacts.*", "triggers.*", "exec.run", "agents.create", "grants.create"]})["id"]
    for act, deleg in [("missions.*", True), ("artifacts.*", True), ("triggers.create", False), ("triggers.fire", False), ("exec.run", True), ("agents.create", False), ("grants.create", False)]:
        cmd("grants.create", {"subject_id": mai, "action": act, "scope": "instance", "delegable": deleg, "requires_approval": False})
    conv = cmd("conversations.create", {"title": "Mai", "participants": [mai], "kind": "direct"})["id"]
    cmd("messages.send", {"conversation_id": conv, "body": a.order})
    log("UMA ordem enviada; o app fica fechado daqui em diante. Ordem:", a.order)
    # Kill the service once while a program is running (any agent), then restart.
    killed = None; t0 = time.time()
    while time.time() - t0 < a.minutes * 60 and not killed:
        try:
            for name, e in all_runs():
                if e["state"] != "running": continue
                lg = cmd("executions.log", {"id": e["id"]})["log"]
                calls = [l for l in lg if l["kind"] == "tool_call" and l["data"]["tool"] == "exec.run"]
                res = [l for l in lg if l["kind"] == "tool_result" and l["data"]["tool"] == "exec.run"]
                if len(calls) > len(res):
                    log("exec.run em andamento em", name, e["id"], "-> SIGKILL no serviço"); srv.send_signal(signal.SIGKILL); srv.wait(); killed = e["id"]; break
        except Exception as ex: log("aviso ao observar:", ex)
        time.sleep(0.5)
    if killed: time.sleep(5); start(); log("serviço reiniciado")
    else: log("nenhum programa em andamento foi flagrado para o reinício")
    while time.time() - t0 < a.minutes * 60:
        ms = cmd("missions.list", {})
        if ms and all(m["state"] in ("done", "failed", "cancelled") for m in ms): break
        time.sleep(10)
    # Evidence.
    msgs = cmd("messages.list", {"conversation_id": conv})
    open(os.path.join(a.out, "conversa.json"), "w").write(json.dumps(msgs, ensure_ascii=False, indent=2))
    ms = [cmd("missions.get", {"id": m["id"]}) for m in cmd("missions.list", {})]
    res = {"inferencia": f"REAL ({a.model} via OpenRouter; chave injetada pelo proxy, nunca no servidor)", "ordem": a.order, "reinicio_em": killed,
           "missoes": [{k: m.get(k) for k in ("id", "title", "state", "result", "assignee_name", "reviewer_name", "cost", "progress")} for m in ms],
           "agentes": [g["name"] for g in cmd("agents.list", {})], "execucoes": []}
    for name, e in all_runs():
        lg = cmd("executions.log", {"id": e["id"]})["log"]
        res["execucoes"].append({"agente": name, "id": e["id"], "gatilho": e["trigger"], "estado": e["state"], "uso": e.get("usage"),
            "ferramentas": [(l["data"]["tool"], (l["data"].get("status") if l["kind"] == "tool_result" else None)) for l in lg if l["kind"] in ("tool_call",)],
            "retomadas": sum(1 for l in lg if l["kind"] == "recovered"), "interrompidas": sum(1 for l in lg if l["kind"] == "tool_result" and "interrupted" in json.dumps(l["data"]))})
        open(os.path.join(a.out, f"log-{name}-{e['id']}.json"), "w").write(json.dumps(lg, ensure_ascii=False, indent=2))
    os.makedirs(os.path.join(a.out, "artefatos"), exist_ok=True)
    for m in ms:
        for x in cmd("artifacts.list", {"mission_id": m["id"]}):
            open(os.path.join(a.out, "artefatos", f"{x['name'].replace('/', '_')}.v{x['version']}"), "wb").write(raw(f"/api/v1/artifacts/{x['id']}/content"))
        try:
            z = cmd("missions.export_package", {"id": m["id"]})["file"]
            open(os.path.join(a.out, f"MISSION-{m['id']}.md"), "w").write(zipfile.ZipFile(io.BytesIO(raw("/api/v1/files/handoff/" + z))).read("MISSION.md").decode())
        except Exception as ex: log("export falhou", m["id"], ex)
    json.dump(res, open(os.path.join(a.out, "resultado.json"), "w"), ensure_ascii=False, indent=2)
    log("FIM; missões:", [(m["title"], m["state"]) for m in ms])
finally:
    if srv and srv.poll() is None: srv.terminate()
