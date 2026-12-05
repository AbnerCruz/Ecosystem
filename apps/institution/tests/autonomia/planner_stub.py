# PLANNER STUB — scripted OpenAI-compatible endpoint for the autonomy proof. NOT AI.
# It replaces only the inference step with a fixed plan so that everything else (server, triggers, queue, restart,
# isolated execution of real code and tests, artifacts, review, export) runs for real. Every text it writes starts with "[stub]".
import json, re, sys, http.server
PORT = int(sys.argv[1]) if len(sys.argv) > 1 else 8799
CALC = 'def soma(a, b):\n    return a + b\n\n\ndef divide(a, b):\n    if b == 0:\n        raise ValueError("divisao por zero")\n    return a / b\n'
TESTS = ('import time, unittest\nfrom calc import soma, divide\n\n\nclass CalcTest(unittest.TestCase):\n'
         '    def test_soma(self):\n        self.assertEqual(soma(2, 3), 5)\n\n'
         '    def test_divide(self):\n        time.sleep(20)  # janela para o reinicio no meio do trabalho\n        self.assertEqual(divide(6, 3), 2)\n\n'
         '    def test_divide_por_zero(self):\n        with self.assertRaises(ValueError):\n            divide(1, 0)\n\n\nif __name__ == "__main__":\n    unittest.main()\n')
RUN = ["sh", "-c", "python3 -m unittest -v > relatorio-testes.txt 2>&1; echo exit=$?; cat relatorio-testes.txt"]

def call(name, args): return {"role": "assistant", "content": None, "tool_calls": [{"id": "c%d" % abs(hash((name, json.dumps(args, sort_keys=True)))) , "type": "function", "function": {"name": name.replace(".", "__"), "arguments": json.dumps(args)}}]}
def text(t): return {"role": "assistant", "content": "[stub] " + t}
def results(msgs):
    out = []
    for m in msgs:
        if m.get("role") == "tool":
            try: out.append(json.loads(m["content"]))
            except Exception: out.append({"raw": m["content"]})
    return out
def calls(msgs): return [tc["function"]["name"].replace("__", ".") for m in msgs if m.get("role") == "assistant" for tc in (m.get("tool_calls") or [])]

def plan(msgs):
    sysm = msgs[0]["content"]; user = msgs[1]["content"]
    me = re.search(r"principal id (agt_\w+)", sysm).group(1)
    act = re.search(r"Activation: ([^\n]+)\.", user).group(1)
    done, res = calls(msgs), results(msgs)
    last = res[-1] if res else {}
    if "Revisora" in sysm:  # reviewer: reads the test report artifact and decides from it
        mid = re.search(r"Mission (mis_\w+)", user).group(1)
        if "artifacts.list" not in done: return call("artifacts.list", {"mission_id": mid})
        if "artifacts.read" not in done:
            rep = [a for a in res[0] if isinstance(a, dict) and a.get("name") == "relatorio-testes.txt"] if isinstance(res[0], list) else []
            if not rep: return call("missions.review", {"id": mid, "decision": "reject", "feedback": "[stub] Sem relatorio de testes anexado."})
            return call("artifacts.read", {"id": rep[0]["id"]})
        if "missions.review" not in done:
            ok = "OK" in last.get("content", "") and "FAILED" not in last.get("content", "")
            return call("missions.review", {"id": mid, "decision": "accept" if ok else "reject",
                    "feedback": "[stub] Conferido em relatorio-testes.txt: " + ("3 testes passaram (OK)." if ok else "ha falhas.")})
        return text("revisao registrada.")
    if act.startswith("message"):  # the owner's single order
        if "agents.create" not in done:
            return call("agents.create", {"name": "Revisora", "description": "Revisa entregas com base nas evidencias", "instructions": "Revisora: leia as evidencias anexadas e decida.", "tools": ["missions.*", "artifacts.*"]})
        rev = next(r["id"] for r in res if isinstance(r, dict) and str(r.get("id", "")).startswith("agt_"))
        if "grants.create" not in done:
            return call("grants.create", {"subject_id": rev, "action": "missions.review", "scope": "instance", "delegable": False, "requires_approval": False})
        if "missions.create" not in done:
            return call("missions.create", {"title": "Calculadora com testes", "description": "Modulo calc.py com soma e divisao e testes unitarios.", "acceptance": "Testes passando, relatorio anexado.", "reviewer_id": rev, "requires_evidence": True})
        mid = next(r["id"] for r in res if isinstance(r, dict) and str(r.get("id", "")).startswith("mis_"))
        if "triggers.create" not in done:
            return call("triggers.create", {"agent_id": me, "kind": "interval", "spec": "60", "prompt": "Trabalhe na missao " + mid + " (Calculadora com testes) e entregue com evidencias."})
        return text("Combinado. Montei a revisora, criei a missao e agendei o trabalho; pode fechar o app.")
    if act.startswith("trigger:"):
        m = re.search(r"missao (mis_\w+)", user)
        if not m: return text("nada a fazer.")
        mid = m.group(1); ws = "mission:" + mid
        if "missions.get" not in done: return call("missions.get", {"id": mid})
        if res and res[0].get("state") in ("review", "done"): return text("missao ja entregue; nada a repetir.")
        if "missions.assign" not in done and res[0].get("assignee_id") != me: return call("missions.assign", {"id": mid, "assignee_id": me})
        n_write = done.count("files.write")
        if n_write == 0: return call("files.write", {"path": "calc.py", "content": CALC, "workspace": ws})
        if n_write == 1: return call("files.write", {"path": "test_calc.py", "content": TESTS, "workspace": ws})
        if done.count("exec.run") == 0 or (last.get("error") == "interrupted" and done[-1] == "exec.run"):
            # After an interruption the agent decides to re-run: these tests only rewrite their own report (safe to repeat).
            return call("exec.run", {"argv": RUN, "workspace": ws, "timeout_seconds": 120})
        names = ["calc.py", "test_calc.py", "relatorio-testes.txt"]
        made = [r for r in res if isinstance(r, dict) and str(r.get("id", "")).startswith("art_")]
        if len(made) < 3: return call("artifacts.create", {"name": names[len(made)], "from_path": names[len(made)], "workspace": ws, "mission_id": mid})
        if "missions.submit" not in done:
            ok = "exit=0" in json.dumps(res)
            return call("missions.submit", {"id": mid, "result": "[stub] calc.py com testes; execucao no executor isolado: " + ("todos passaram" if ok else "falhas"), "evidence": [a["id"] for a in made]})
        if "triggers.set_enabled" not in done:
            trg = re.search(r"trigger:interval:(trg_\w+)", act)
            if trg: return call("triggers.set_enabled", {"id": trg.group(1), "enabled": False})
        return text("entregue para revisao; agendamento desligado.")
    return text("aguardando o horario combinado.")

class H(http.server.BaseHTTPRequestHandler):
    def _j(self, o):
        b = json.dumps(o).encode(); self.send_response(200); self.send_header("Content-Type", "application/json"); self.send_header("Content-Length", str(len(b))); self.end_headers(); self.wfile.write(b)
    def do_GET(self): self._j({"data": [{"id": "stub/planner", "name": "Planner stub (nao e IA)", "pricing": {"prompt": "0", "completion": "0"}, "supported_parameters": ["tools"]}]})
    def do_POST(self):
        req = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        msg = plan(req["messages"])
        self._j({"choices": [{"message": msg, "finish_reason": "tool_calls" if msg.get("tool_calls") else "stop"}], "usage": {"prompt_tokens": 900, "completion_tokens": 80}, "model": req["model"]})
    def log_message(self, *a): pass
http.server.ThreadingHTTPServer(("127.0.0.1", PORT), H).serve_forever()
