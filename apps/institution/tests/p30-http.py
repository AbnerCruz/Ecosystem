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
from urllib.request import Request, urlopen


def main():
    if not sys.argv[1:]:
        raise SystemExit("usage: python3 p30-http.py <server executable and optional DLL>")
    with TemporaryDirectory(prefix="eco-p30-") as folder:
        data = Path(folder) / "data"
        log = Path(folder) / "server.log"
        with socket.socket() as port:
            port.bind(("127.0.0.1", 0))
            url = f"http://127.0.0.1:{port.getsockname()[1]}"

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
                with urlopen(req, timeout=5) as res:
                    code, result = res.status, res.read()
            except HTTPError as err:
                code, result = err.code, err.read()
            assert code == status, (path, code, status)
            return json.loads(result)

        def command(name, body, token, key=None, status=200):
            return call("/api/v1/commands/" + name, body, token, key, status)

        def start():
            with log.open("wb") as output:
                return subprocess.Popen([*sys.argv[1:], "serve", "--data", str(data), "--urls", url],
                                        stdout=output, stderr=subprocess.STDOUT)

        def ready(process):
            for _ in range(120):
                if process.poll() is not None:
                    raise RuntimeError(f"Laboratory server exited: {process.returncode}")
                try:
                    call("/ready")
                    return
                except URLError:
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
            ready(server)
            match = re.search(r"install code written to (.+?) \(readable", log.read_text())
            assert match, "Installation code location not reported for clean laboratory"
            path = Path(match[1]).resolve()
            assert path.is_relative_to(data.resolve()), "Installation code must belong to laboratory"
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
            ra = command("messages.send", first, a["token"], "lab-a")["data"]
            rb = command("messages.send", second, b["token"], "lab-b")["data"]
            stop(server)
            server = start()
            ready(server)
            assert command("messages.send", first, a["token"], "lab-a")["data"] == ra
            query = {"conversation_id": conversation, "limit": 10, "after_seq": 0}
            page = command("messages.list", query, a["token"])["data"]
            assert page == command("messages.list", query, b["token"])["data"]
            assert not page["has_more"]
            assert [(m["id"], m["sender_id"]) for m in page["items"]] == [
                (ra["id"], a["id"]), (rb["id"], b["id"])
            ]
            sessions = command("tokens.list", {}, owner)["data"]
            session, = [t for t in sessions if t["principal_id"] == b["id"]]
            command("tokens.revoke", {"token_id": session["id"]}, owner)
            command("messages.list", query, b["token"], status=401)
            assert command("messages.list", query, a["token"])["data"] == page
            print("PASS P30 HTTP: one history across two principals and server restart")
        finally:
            stop(server)


if __name__ == "__main__":
    main()
