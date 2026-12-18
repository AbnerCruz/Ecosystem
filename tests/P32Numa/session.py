"""Isolated P32 session. A trusted runner supplies an ephemeral endpoint and synthetic principals."""
import json
import os
from pathlib import Path
import re
import socket
import subprocess
import sys
from tempfile import TemporaryDirectory
import time
from urllib.error import URLError
from urllib.request import HTTPRedirectHandler, ProxyHandler, Request, build_opener


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, *args):
        return None


def run(dll, executable, *options):
    if options not in [(), ("--history",), ("--window",), ("--membership",)]:
        raise ValueError("Optional flag: --history, --window or --membership")
    with TemporaryDirectory(prefix="numa-inbox-") as folder:
        root = Path(folder)
        data = root / "data"
        log = root / "server.log"
        with socket.socket() as sock:
            sock.bind(("127.0.0.1", 0))
            origin = f"http://127.0.0.1:{sock.getsockname()[1]}"
        http = build_opener(ProxyHandler({}), NoRedirect())

        def post(path, payload, token=None):
            headers = {"Content-Type": "application/json"}
            if token:
                headers["Authorization"] = "Bearer " + token
            request = Request(origin + "/api/v1/" + path, json.dumps(payload).encode(), headers)
            with http.open(request, timeout=6) as response:
                return json.load(response)["data"]

        with log.open("wb") as output:
            server = subprocess.Popen([executable, "serve", "--data", str(data), "--urls", origin],
                                      stdout=output, stderr=subprocess.STDOUT)
        try:
            deadline = time.monotonic() + 20
            while True:
                if server.poll() is not None or time.monotonic() > deadline:
                    raise RuntimeError("local server unavailable")
                try:
                    with http.open(origin + "/ready", timeout=2) as response:
                        state = json.load(response)
                        if state["status"] == "ready" and state["installed"] is False:
                            break
                except (URLError, TimeoutError):
                    pass
                time.sleep(.2)
            match = re.search(r"install code written to (.+?) \(readable", log.read_text())
            if not match or not (path := Path(match[1]).resolve()).is_relative_to(data.resolve()):
                raise RuntimeError("expected local bootstrap")
            owner = post("bootstrap", {"install_code": path.read_text().strip(), "owner_name": "lab"})
            a, b = [post("commands/principals.create_human", {"name": "Alex"}, owner["token"]) for _ in range(2)]
            for title in ("Equipe", "Agenda", "Private"):
                conv = post("commands/conversations.create",
                            {"title": title, "participants": [] if title == "Private" else [b["id"]]}, a["token"])
                if title == "Equipe":
                    team = conv["id"]
                    post("commands/messages.send", {"conversation_id": team, "body": "mensagem da equipe"}, a["token"])

            if options == ("--history",):
                for n in range(2, 402):
                    post("commands/messages.send", {"conversation_id": team, "body": f"linha {n}"}, a["token"])

            seed = dict(url=origin, instance=owner["instance_id"], principal=b["id"], subject="synthetic-b", token=b["token"])
            if options == ("--membership",):
                for principal, credential, expected in [(b["id"], b["token"], "participant"),
                                                         (owner["owner_id"], owner["token"], "owner")]:
                    sample = dict(seed, principal=principal, token=credential, role=expected, subject="synthetic-" + expected)
                    subprocess.run(["dotnet", dll, *options], input=json.dumps(sample), text=True,
                                   check=True, env=dict(os.environ, XDG_DATA_HOME=folder), timeout=30)
                return
            if not options:
                seed["other"] = a["token"]  # same display name, different authenticated principal
            subprocess.run(["dotnet", dll, *options], input=json.dumps(seed), text=True, check=True,
                           env=dict(os.environ, XDG_DATA_HOME=folder), timeout=None if options else 60)
            if not options:
                rows = post("commands/messages.list", {"conversation_id": team}, a["token"])["items"]
                if len(rows) != 2 or rows[-1]["sender_id"] != b["id"] or rows[-1]["body"] != "resposta do Numa":
                    raise RuntimeError("author or history mismatch")
                print("PASS peer confirms one reply by the selected principal despite equal display names")
        finally:
            if server.poll() is None:
                server.terminate()
                try:
                    server.wait(timeout=5)
                except subprocess.TimeoutExpired:
                    server.kill()
                    server.wait()


if __name__ == "__main__":
    run(*sys.argv[1:])
