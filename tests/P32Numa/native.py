"""Disposable native Numa ↔ Mensagens journey. Never accepts a URL, account or token."""
import base64
import hashlib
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
from concurrent.futures import ThreadPoolExecutor
from contextlib import ExitStack
from urllib.error import HTTPError, URLError
from urllib.request import HTTPRedirectHandler, HTTPSHandler, ProxyHandler, Request, build_opener


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, *args):
        return None


def check(condition, message):
    if not condition:
        raise RuntimeError(message)


def stop(process):
    if process.poll() is not None:
        return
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
            if name == "server":
                initial = proc
                command = cmd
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
        # Switch only this disposable instance to the pinned, optional credential path.
        stop(initial)
        def openssl(*args, payload=None):
            return subprocess.run(["openssl", *args], input=payload, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
                                  env=env, cwd=folder, check=True).stdout
        openssl("genpkey", "-algorithm", "RSA", "-pkeyopt", "rsa_keygen_bits:2048", "-out", "issuer.key")
        public = openssl("pkey", "-in", "issuer.key", "-pubout").decode()
        profile = base / "messages.json"
        issuer = "https://identity.invalid/realms/abi"
        profile.write_text(json.dumps(dict(Origin="https://127.0.0.1/", Instance=admin["instance_id"], Issuer=issuer,
                                           Client="numa-test", Audience="messages-test", SyncAudience="sync-test",
                                           KeyId="ephemeral", PublicKey=public)))
        ledger = base / "messages.json.grants"
        def grants(*rows, digest=None):
            staged = base / "grants.new"
            staged.write_text(json.dumps(dict(Profile=digest or hashlib.sha256(profile.read_bytes()).hexdigest(),
                                              Grants=rows)))
            staged.replace(ledger)
        def encode(value):
            return base64.urlsafe_b64encode(value).rstrip(b"=")
        def issue(**changes):
            now = int(time.time())
            claims = dict(iss=issuer, aud="messages-test", client_id="numa-test", sub="subject-b", jti="first",
                          sid="session", iat=now, exp=now + 300)
            claims.update(changes)
            head = dict(kid="ephemeral", alg="RS256", typ="at+jwt")
            payload = b".".join(encode(json.dumps(part).encode()) for part in [head, claims])
            return (payload + b"." + encode(openssl("dgst", "-sha256", "-sign", "issuer.key", payload=payload))).decode()
        def denied(token, path="whoami", body=None, host=None):
            headers = {"Authorization": "Bearer " + token, "Content-Type": "application/json"}
            if path == "commands/messages.send":
                headers["Idempotency-Key"] = "must-be-refused"
            if host:
                headers["Host"] = host
            origin = "http://" + upstream if host else "https://127.0.0.1"
            request = Request(origin + "/api/v1/" + path, None if body is None else json.dumps(body).encode(), headers)
            try:
                with http.open(request, timeout=5):
                    raise RuntimeError("Unauthorized access")
            except HTTPError as response:
                check(response.code in (401, 403), "Unexpected failure mode")

        row = dict(Subject="subject-b", Participant=b["id"], Session="session", TokenId="first")
        grants(row)
        def start():
            server = subprocess.Popen(command + ["--messages-profile", str(profile)], cwd=folder, env=env,
                                      stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
            stack.callback(stop, server)
            deadline = time.monotonic() + 20
            while True:
                check(time.monotonic() < deadline and server.poll() is None, "Scoped server unavailable")
                try:
                    with http.open("https://127.0.0.1/ready", timeout=2) as response:
                        check(json.load(response)["installed"] is True, "Wrong instance")
                    break
                except URLError:
                    time.sleep(.1)
            return server
        server = start()
        bearer = issue()
        for delta in [dict(aud="sync-test"), dict(aud=["messages-test", "sync-test"]), dict(sub="other"),
                      dict(iss="https://wrong.invalid"), dict(client_id="hub"), dict(sid="revoked"), dict(jti="other"),
                      dict(exp=int(time.time()) - 1)]:
            denied(issue(**delta))
        denied(bearer, host="different.invalid")
        with http.open(Request("https://127.0.0.1/api/v1/whoami", headers={"Authorization": "Bearer " + bearer})) as res:
            check(json.load(res)["data"] == dict(you=b["id"], is_owner=False, instance_id=admin["instance_id"],
                  iss=issuer, aud="messages-test", client_id="numa-test", sub="subject-b", origin="https://127.0.0.1/"),
                  "Not an exact participant scope")
        # Split cases to respect the server's normal ten-failures lockout.
        stop(server)
        server = start()
        denied(bearer, "commands/executions.list", {})
        denied(bearer, "commands/messages.send", dict(to_principal_id=a["id"], body="fora"))
        denied(bearer, "commands/messages.send", dict(conversation_id=thread["id"], sender_id=a["id"], body="fora"))
        for invalid in [[], [row, dict(row, Participant=a["id"])], [dict(row, Participant=admin["owner_id"])]]:
            grants(*invalid)
            denied(bearer)
        grants(row, digest="0" * 64)
        denied(bearer)
        grants(row)
        print("PASS scoped authority: resource, issuer, login, subject, grant, participant and operation")
        def client(msg):
            return subprocess.run(["dotnet", tests, "-explicit", "only", "-method",
                                   "Urbe.Client.Tests.HeadlessUiTests.P32_NativeMessagesFromNote"],
                                  text=True, input=json.dumps(msg), cwd=client_dir, env=env | {"TMPDIR": str(client_dir)},
                                  capture_output=True, timeout=90)

        for phase in ("send", "resume"):
            # No local actor ID, local service token or issuer key goes to the client.
            client_dir = base / phase
            client_dir.mkdir()
            msg = dict(instance=admin["instance_id"], participant=bearer, phase=phase)
            with ThreadPoolExecutor(max_workers=1) as pool:
                task = pool.submit(client, msg)
                if phase == "resume":
                    while not task.done() and not (client_dir / "revoke.request").exists():
                        time.sleep(.01)
                    grants()
                    (client_dir / "revoke.done").touch()
                result = task.result()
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
            grants()
            denied(bearer, "commands/messages.list", dict(conversation_id=thread["id"]))
            denied(bearer, "commands/messages.send", dict(conversation_id=thread["id"], body="revogada"))
            if phase == "send":
                grants(dict(row, TokenId="renewed"))
                denied(bearer)
                bearer = issue(jti="renewed")
            print(f"PASS {phase}: native menu, participant scope, server authorship and exact history")


if __name__ == "__main__":
    run(*sys.argv[1:])
