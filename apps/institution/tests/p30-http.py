"""P30 lab: run with the exact Institution server executable as argv[1:]."""
import json
from pathlib import Path
import re
import socket
import subprocess
import sys
from tempfile import TemporaryDirectory
import time
from urllib.error import HTTPError, URLError
from urllib.request import HTTPRedirectHandler, ProxyHandler, Request, build_opener


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


def check(condition, reason):
    if not condition:
        raise RuntimeError(reason)


def main():
    # Optional independent P34 consumer. Keep the original P30 run unchanged without this flag.
    consumer = None
    if sys.argv[1:2] == ["--consumer"]:
        consumer = sys.argv[2]
        del sys.argv[1:3]
    if not sys.argv[1:]:
        raise SystemExit("usage: python3 p30-http.py [--consumer MiniClient.dll] <server executable and optional DLL>")
    with TemporaryDirectory(prefix="eco-p30-") as folder:
        data = Path(folder) / "data"
        log = Path(folder) / "server.log"
        with socket.socket() as port:
            port.bind(("127.0.0.1", 0))
            url = f"http://127.0.0.1:{port.getsockname()[1]}"

        http = build_opener(ProxyHandler({}), NoRedirect())

        def call(path, body=None, token=None, key=None, status=200):
            headers = {}
            if token:
                headers["Authorization"] = "Bearer " + token
            if key:
                headers["Idempotency-Key"] = key
            if body is not None:
                headers["Content-Type"] = "application/json"
            req = Request(url + path, None if body is None else json.dumps(body).encode(), headers)
            try:
                with http.open(req, timeout=5) as res:
                    code, result = res.status, res.read()
            except HTTPError as err:
                code, result = err.code, err.read()
            check(code == status, f"{path}: expected HTTP {status}, got {code}")
            return json.loads(result)

        def command(name, body, token, key=None, status=200):
            return call("/api/v1/commands/" + name, body, token, key, status)

        def start():
            with log.open("wb") as output:
                return subprocess.Popen([*sys.argv[1:], "serve", "--data", str(data), "--urls", url],
                                        stdout=output, stderr=subprocess.STDOUT)

        def ready(process, installed):
            deadline = time.monotonic() + 30
            while time.monotonic() < deadline:
                if process.poll() is not None:
                    raise RuntimeError(f"Laboratory server exited: {process.returncode}")
                try:
                    with http.open(url + "/ready", timeout=2) as response:
                        state = json.load(response)
                        check(response.status == 200 and state.get("status") == "ready",
                              "Unexpected readiness response")
                        check(state.get("installed") is installed, "Unexpected installation state")
                        return
                except HTTPError as err:
                    err.close()
                    if err.code != 503:
                        raise
                except (URLError, TimeoutError):
                    pass
                time.sleep(.25)
            raise RuntimeError("Laboratory server did not become ready")

        def stop(process):
            if process.poll() is None:
                process.terminate()
                try:
                    process.wait(timeout=5)
                except subprocess.TimeoutExpired:
                    process.kill()
                    process.wait(timeout=5)

        server = start()
        try:
            ready(server, installed=False)
            match = re.search(r"install code written to (.+?) \(readable", log.read_text())
            check(match, "Installation code location not reported for clean laboratory")
            path = Path(match[1]).resolve()
            check(path.is_relative_to(data.resolve()), "Installation code must belong to laboratory")
            owner = call("/api/v1/bootstrap", {
                "install_code": path.read_text().strip(), "owner_name": "p30-owner"
            })["data"]["token"]
            a, b = (command("principals.create_human", {"name": name}, owner)["data"]
                    for name in ("surface-a", "surface-b"))
            conversation = command("conversations.create", {
                "title": "HTTP test", "participants": [b["id"]]
            }, a["token"])["data"]["id"]
            first = {"conversation_id": conversation, "body": "synthetic A"}
            second = {"conversation_id": conversation, "body": "synthetic B"}
            if consumer:
                content = "Tarefa independente · revisão 1"
                artifact = command("artifacts.create", {"name": "task.txt", "content": content}, b["token"])["data"]
                second["refs"] = [artifact["id"]]
                instance = call("/api/v1/whoami", token=b["token"])["data"]["instance_id"]
            ra = command("messages.send", first, a["token"], "lab-a")["data"]
            rb = command("messages.send", second, b["token"], "lab-b")["data"]
            stop(server)
            server = start()
            ready(server, installed=True)
            query = {"conversation_id": conversation, "limit": 10, "after_seq": 0}
            page = command("messages.list", query, a["token"])["data"]
            check(a["id"] != b["id"] and ra["id"] != rb["id"], "Expected distinct senders and messages")
            check(page["has_more"] is False, "Unexpected extra history")
            check([(m["id"], m["sender_id"], m["body"]) for m in page["items"]] == [
                (ra["id"], a["id"], first["body"]), (rb["id"], b["id"], second["body"])
            ], "Unexpected persisted message identity, order, sender or body")
            # Read before retry so resending cannot repair a missing message.
            replay = command("messages.send", first, a["token"], "lab-a")["data"]
            check(replay == ra, "Retry did not return the original receipt")
            check(page == command("messages.list", query, b["token"])["data"],
                  "Second participant did not see the same history after retry")
            if consumer:
                def read(actor, expected, receipt=rb, file=artifact):
                    payload = dict(instance=instance, principal=actor["id"], message=receipt, artifact=file)
                    result = subprocess.run(["dotnet", consumer, "receipt", url.rsplit(":", 1)[1]],
                                            input=actor["token"] + "\n" + json.dumps(payload) + "\n",
                                            capture_output=True, text=True, timeout=15)
                    check(result.returncode == expected, f"receipt expected {expected}, got {result.returncode}")
                    if expected == 0:
                        check(json.loads(result.stdout) == content, "wrong artifact body")
                    else:
                        check(not result.stdout, "unexpected content after denial")

                read(a, 10)  # conversation participant without artifact access
                read(b, 12, receipt=ra)  # real message without the artifact reference
                read(b, 12, file=dict(artifact, sha256="0" * 64))
                read(b, 0)
            sessions = command("tokens.list", {}, owner)["data"]
            session, = [t for t in sessions if t["principal_id"] == b["id"]]
            command("tokens.revoke", {"token_id": session["id"]}, owner)
            command("messages.list", query, b["token"], status=401)
            check(command("messages.list", query, a["token"])["data"] == page,
                  "Remaining participant lost history after revocation")
            if consumer:
                read(b, 11)
                print("PASS P34 independent receipt, content, access isolation and revocation")
            print("PASS P30 HTTP: one history across two principals and server restart")
        finally:
            stop(server)


if __name__ == "__main__":
    main()
