#!/usr/bin/env python3
"""SCRIPTED model for the Blender proof. NOT AI: a fixed plan, every reply prefixed "[stub]".
It speaks the OpenAI chat API to the Institution, which runs the tool calls under its own grants, sandbox and audit.
Roles by the agent's instructions: Coordenação (Mai) builds the team and delegates; Modeladora writes the scene scripts
and runs Blender in the isolated executor; Revisora checks the delivered files and decides."""
import json, os, re, sys
from http.server import BaseHTTPRequestHandler, HTTPServer
HERE = os.path.dirname(os.path.abspath(__file__))
SRC = {n: open(os.path.join(HERE, n)).read() for n in ("farol.py", "vista.py", "inspeciona.py", "janela.sh")}
def call(name, args): return {"role": "assistant", "content": None, "tool_calls": [{"id": "c%x" % (abs(hash((name, json.dumps(args, sort_keys=True)))) % 16**10), "type": "function", "function": {"name": name.replace(".", "__"), "arguments": json.dumps(args)}}]}
def text(t): return {"role": "assistant", "content": "[stub] " + t}
def results(msgs):
    out = []
    for m in msgs:
        if m.get("role") == "tool":
            try: out.append(json.loads(m["content"]))
            except Exception: out.append({"raw": m["content"]})
    return out
def calls(msgs): return [tc["function"]["name"].replace("__", ".") for m in msgs if m.get("role") == "assistant" for tc in (m.get("tool_calls") or [])]
def ids(res, prefix): return [r["id"] for r in res if isinstance(r, dict) and str(r.get("id", "")).startswith(prefix)]

def plan(msgs):
    sysm, user = msgs[0]["content"], msgs[1]["content"]
    act = re.search(r"Activation: ([^\n]+)\.", user).group(1)
    done, res = calls(msgs), results(msgs); last = res[-1] if res else {}
    if "Papel: Revisora" in sysm:
        mid = re.search(r"(mis_\w+)", user).group(1)
        if "artifacts.list" not in done: return call("artifacts.list", {"mission_id": mid})
        arts = {a["name"]: a for a in res[0]} if isinstance(res[0], list) else {}
        if "artifacts.read" not in done and "inspecao.txt" in arts: return call("artifacts.read", {"id": arts["inspecao.txt"]["id"]})
        if "missions.review" not in done:
            insp = last.get("content", "") if "artifacts.read" in done else ""
            blend, png = arts.get("farol.blend"), arts.get("janela-blender.png")
            m = re.search(r"objetos=(\d+) faces=(\d+)", insp)
            ok = bool(blend and png and m and int(m.group(1)) >= 5 and blend["size"] > 10000 and png["size"] > 10000 and "farol.blend" in insp)
            why = (f"farol.blend ({blend and blend['size']} bytes, sha {blend and blend['sha256'][:12]}) reaberto no Blender: {m and m.group(0)}; "
                   f"janela-blender.png ({png and png['size']} bytes) anexado.") if ok else "faltam arquivos ou a inspecao nao confirma o modelo."
            return call("missions.review", {"id": mid, "decision": "accept" if ok else "reject", "feedback": "[stub] " + why})
        return text("revisao registrada.")
    if "Papel: Modeladora" in sysm:
        mid = re.search(r"(mis_\w+)", user).group(1); ws = "mission:" + mid
        writes = done.count("files.write"); names = list(SRC)
        if writes < len(names): return call("files.write", {"path": names[writes], "content": SRC[names[writes]], "workspace": ws})
        if "exec.run" not in done or (last.get("error") == "interrupted" and done[-1] == "exec.run"):
            return call("exec.run", {"argv": ["sh", "janela.sh"], "workspace": ws, "timeout_seconds": 300, "memory_mb": 4096})
        if "exec.run" == done[-1] and last.get("exit_code") not in (0, None):
            return call("missions.submit", {"id": mid, "result": "[stub] Blender falhou: " + str(last.get("stderr", ""))[-400:], "evidence": []})
        out = ["farol.blend", "janela-blender.png", "inspecao.txt", "farol.py", "janela.sh"]
        made = ids(res, "art_")
        if len(made) < len(out):
            n = out[len(made)]
            mt = {"farol.blend": "application/x-blender", "janela-blender.png": "image/png"}.get(n, "text/plain")
            return call("artifacts.create", {"name": n, "from_path": n, "workspace": ws, "mission_id": mid, "media_type": mt})
        if "missions.submit" not in done:
            return call("missions.submit", {"id": mid, "result": "[stub] Farol low poly criado no Blender pelo executor isolado; janela real capturada (Xvfb) e arquivo reaberto para inspecao.", "evidence": made})
        return text("entregue.")
    if act.startswith("message"):  # Coordenação: the owner's single order
        if done.count("agents.create") == 0:
            return call("agents.create", {"name": "Modeladora", "description": "Cria cenas 3D no Blender", "instructions": "Papel: Modeladora. Crie a cena no Blender pelo executor isolado e entregue os arquivos.", "tools": ["missions.*", "files.*", "exec.run", "artifacts.*"]})
        if done.count("agents.create") == 1:
            return call("agents.create", {"name": "Revisora", "description": "Confere os arquivos entregues", "instructions": "Papel: Revisora. Confira os arquivos anexados e decida.", "tools": ["missions.*", "artifacts.*"]})
        mod, rev = ids(res, "agt_")[:2]
        g = [("missions.*", mod), ("artifacts.*", mod), ("exec.run", mod), ("missions.review", rev), ("artifacts.*", rev)]
        n = done.count("grants.create")
        if n < len(g): return call("grants.create", {"subject_id": g[n][1], "action": g[n][0], "scope": "instance", "delegable": False, "requires_approval": False})
        if "missions.create" not in done:
            return call("missions.create", {"title": "Farol low poly no Blender", "description": "Modelo 3D simples e reconhecivel: farol listrado low poly. Entregar farol.blend e captura da janela real do Blender.",
                    "acceptance": "farol.blend abre no Blender; PNG da janela mostra o modelo; revisora confere.", "assignee_id": mod, "reviewer_id": rev, "requires_evidence": True})
        return text("Montei a equipe (Modeladora e Revisora), deleguei a missao e a revisao. Aviso quando estiver revisado.")
    return text("nada a fazer.")

class H(BaseHTTPRequestHandler):
    def _j(self, o):
        b = json.dumps(o).encode(); self.send_response(200); self.send_header("Content-Type", "application/json"); self.send_header("Content-Length", str(len(b))); self.end_headers(); self.wfile.write(b)
    def do_GET(self): self._j({"data": [{"id": "stub/equipe", "name": "Equipe stub (nao e IA)", "pricing": {"prompt": "0", "completion": "0"}, "supported_parameters": ["tools"]}]})
    def do_POST(self):
        body = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        msg = plan(body["messages"])
        self._j({"id": "stub", "object": "chat.completion", "model": "stub/equipe", "choices": [{"index": 0, "message": msg, "finish_reason": "tool_calls" if msg.get("tool_calls") else "stop"}], "usage": {"prompt_tokens": 900, "completion_tokens": 80, "total_tokens": 980}})
    def log_message(self, *a): pass
HTTPServer(("127.0.0.1", int(sys.argv[1])), H).serve_forever()
