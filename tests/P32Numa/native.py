"""Disposable native Numa ↔ Mensagens journey. Never accepts a URL, account or token."""
import json
import os
from pathlib import Path
import re
import socket
import ssl
import subprocess
import sys
import tempfile
import time
from contextlib import ExitStack
from urllib.error import URLError
from urllib.request import HTTPRedirectHandler, HTTPSHandler, ProxyHandler, Request, build_opener


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, *args):
        return None


def check(condition, message):
    if not condition:
        raise RuntimeError(message)


def stop(process):
    process.terminate()
    try:
        process.wait(timeout=5)
    except subprocess.TimeoutExpired:
        process.kill()
        process.wait()


def run(service, tests, caddy):
    service, tests, caddy = (str(Path(p).resolve(strict=True)) for p in (service, tests, caddy))
    check(os.geteuid() != 0, "Use an unprivileged disposable Linux namespace.")
    with tempfile.TemporaryDirectory(prefix="p32-") as folder, ExitStack() as stack:
        base = Path(folder)
        env = {k: os.environ[k] for k in ("PATH", "DOTNET_ROOT", "LANG") if k in os.environ}
        env.update(HOME=folder, XDG_DATA_HOME=folder, XDG_CONFIG_HOME=folder, TMPDIR=folder)
        with socket.socket() as sock:
            sock.bind(("127.0.0.1", 443))  # exact default HTTPS port, never a public interface
        with socket.socket() as sock:
            sock.bind(("127.0.0.1", 0))
            upstream = f"127.0.0.1:{sock.getsockname()[1]}"
        subprocess.run(["openssl", "req", "-x509", "-newkey", "rsa:2048", "-noenc", "-days", "1",
                        "-subj", "/CN=127.0.0.1", "-addext", "subjectAltName=IP:127.0.0.1",
                        "-addext", "extendedKeyUsage=serverAuth", "-keyout", "local.key", "-out", "local.pem"],
                       check=True, cwd=folder, env=env, stderr=subprocess.DEVNULL)
        (base / "Caddyfile").write_text("""{
    admin off
    auto_https off
}
https://127.0.0.1 {
    bind 127.0.0.1
    tls local.pem local.key
    reverse_proxy """ + upstream + "\n}\n")
        env["SSL_CERT_FILE"] = str(base / "local.pem")
        http = build_opener(ProxyHandler({}), NoRedirect(),
                            HTTPSHandler(context=ssl.create_default_context(cafile=env["SSL_CERT_FILE"])))

        def post(command, payload, token=None):
            headers = {"Content-Type": "application/json"}
            if token:
                headers["Authorization"] = "Bearer " + token
            request = Request("https://127.0.0.1/api/v1/" + command, json.dumps(payload).encode(), headers)
            with http.open(request, timeout=8) as response:
                return json.load(response)["data"]

        data = base / "server"
        for name, cmd in [("server", ["dotnet", service, "serve", "--data", str(data), "--urls", "http://" + upstream]),
                          ("edge", [caddy, "run", "--config", "Caddyfile", "--adapter", "caddyfile"])]:
            log = stack.enter_context((base / (name + ".log")).open("wb"))
            proc = subprocess.Popen(cmd, cwd=folder, env=env, stdout=log, stderr=subprocess.STDOUT)
            stack.callback(stop, proc)
        deadline = time.monotonic() + 20
        while True:
            check(time.monotonic() < deadline and proc.poll() is None, "Local TLS startup failed")
            try:
                with http.open("https://127.0.0.1/ready", timeout=2) as response:
                    state = json.load(response)
                check(state["status"] == "ready" and state["installed"] is False, "Not an empty lab")
                break
            except URLError:
                time.sleep(.1)
        match = re.search(r"install code written to (.+?) \(readable", (base / "server.log").read_text())
        check(match and (source := Path(match[1]).resolve()).is_relative_to(data), "No local bootstrap")
        admin = post("bootstrap", {"install_code": source.read_text().strip(), "owner_name": "fixture"})
        a, b = [post("commands/principals.create_human", {"name": "Pessoa " + x}, admin["token"]) for x in "AB"]
        thread = post("commands/conversations.create", {"title": "Entrega", "participants": [b["id"]]}, a["token"])
        post("commands/conversations.create", {"title": "Reservada", "participants": []}, a["token"])
        for phase in ("send", "resume"):
            # Only the participant is passed, never the administrator or the respondent.
            msg = dict(instance=admin["instance_id"], principal=b["id"], participant=b["token"], phase=phase)
            result = subprocess.run(["dotnet", tests, "-explicit", "only", "-method",
                                     "Urbe.Client.Tests.HeadlessUiTests.P32_NativeMessagesFromNote"],
                                    text=True, input=json.dumps(msg), cwd=folder, env=env,
                                    capture_output=True, timeout=90)
            # Report only source locations, never child output or a bearer value.
            locations = re.findall(r"NativeMessagesJourneyUiTests[.]cs[(]([0-9]+),", result.stdout + result.stderr)
            check(result.returncode == 0 and re.search(r"Total: +1, Errors: 0, Failed: 0, Skipped: 0, Not Run: 0", result.stdout),
                  f"Native UI failed ({phase}), rc={result.returncode}, lines={locations[:4]}")
            rows = post("commands/messages.list", {"conversation_id": thread["id"]}, a["token"])["items"]
            expected = [(b["id"], "Conferir a entrega")]
            if phase == "resume":
                expected.append((a["id"], "Entrega confirmada"))
            check([(m["sender_id"], m["body"]) for m in rows] == expected, "Unexpected authorship or duplicate")
            if phase == "send":
                post("commands/messages.send", {"conversation_id": thread["id"], "body": "Entrega confirmada"}, a["token"])
            print(f"PASS {phase}: native menu, participant scope, server authorship and exact history")


if __name__ == "__main__":
    run(*sys.argv[1:])
