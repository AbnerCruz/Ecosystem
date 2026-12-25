#!/usr/bin/env python3
"""Exercise the actual packaged systemd entry point using private AF_UNIX sockets only."""
from contextlib import closing, contextmanager
import hashlib
from http.client import HTTPConnection
import json
import os
from pathlib import Path
import runpy
import socket
import sqlite3
import subprocess
import sys
from tempfile import TemporaryDirectory
import time
from urllib.parse import urlsplit

lab = runpy.run_path(str(Path(__file__).with_name("test-numa-ops.py")))
require, token, sha = lab["require"], lab["token"], lab["sha"]
subject, vault, space = lab["SUBJECT"], lab["VAULT"], lab["SPACE"]
host = urlsplit(lab["ORIGIN"]).netloc


def check_units(archive, tmp):
    # The system-wide socket name is validated as metadata only. No unit is installed.
    root, kit, units = (tmp / name for name in ("state", "review", "units"))
    root.mkdir(mode=0o700)
    kit.mkdir(mode=0o700)
    lab["fixture"](archive, kit, "unix:/run/eco-sync.sock")
    cmd = [sys.executable, "-I", Path(__file__).with_name("stage-service.py"), root, kit,
           sha(kit / "review.json"), "--edge-group", "example-edge", "--units", units,
           "--prepare-and-migrate", "example-first"]
    for repetition in range(2):
        subprocess.run(cmd, check=True, timeout=60, stdout=subprocess.DEVNULL)
        state = json.loads((root / "install/current.json").read_bytes())
        writable = root / "install" / state["slot"]
        digests = {name.name: sha(name) for name in units.iterdir()}
        if repetition:
            require(initial == (digests, state), "repeated staging changed units or installation")
        initial = (digests, state)
    service, listener = units / "eco-sync.service", units / "eco-sync.socket"
    require("ReadWritePaths=" + str(writable) + "\n" in service.read_text()
            and "RestrictAddressFamilies=AF_UNIX" in service.read_text()
            and "User=eco-sync" in service.read_text()
            and "ListenStream=/run/eco-sync.sock" in listener.read_text()
            and "SocketMode=0660" in listener.read_text(), "unexpected permissions or paths")
    # Static syntax check with no system manager. The operator still verifies
    # system-level semantics and the edge group on the destination host.
    subprocess.run(["systemd-analyze", "--user", "verify", "--generators=no", "--man=no", listener, service],
                   timeout=20, check=True, env=os.environ | {"XDG_RUNTIME_DIR": str(tmp), "HOME": str(tmp)})
    changed = service.read_bytes() + b"# preserved\n"
    service.write_bytes(changed)
    result = subprocess.run(cmd[:-2], timeout=30, capture_output=True)
    require(result.returncode and service.read_bytes() == changed, "divergent units overwritten")
    print("units: offline preparation twice, identical slot and files, user-scope syntax and no overwrite OK", flush=True)


def run(archive, expected, tmp):
    require(sha(archive) == expected, "unexpected package")
    print("archive", expected, flush=True)
    check_units(archive, tmp)
    state, kit, backups, receipts = [tmp / part for part in ("instance", "kit", "copies", "receipts")]
    for path in (state, kit, backups, receipts):
        path.mkdir(mode=0o700)
    endpoint = tmp / "sync.sock"
    key, review = lab["fixture"](archive, kit, "unix:" + str(endpoint))
    pin = sha(kit / "review.json")
    cli = [sys.executable, "-I", lab["OPS"], state, kit, pin]
    generation = "synthetic-first"
    headers = {"Host": host, "X-Forwarded-Proto": "https"}
    binding = {"X-Numa-Vault": vault, "X-Numa-History": generation}

    def call(*args, reject=False):
        result = subprocess.run(cli + list(args), timeout=35, capture_output=True, text=True)
        require((result.returncode != 0) == reject, f"{args[0]}: {result.returncode}, {result.stderr[:300]}")

    def request(route, auth=None, extra=None, data=None, method=None):
        with socket.socket(socket.AF_UNIX, socket.SOCK_STREAM) as channel:
            channel.settimeout(10)
            channel.connect(str(endpoint))
            conn = HTTPConnection(host)
            conn.sock = channel
            try:
                fields = headers | (extra or {})
                if auth:
                    fields["Authorization"] = "Bearer " + auth
                if data:
                    fields["Content-Type"] = "application/json"
                conn.request(method or ("POST" if data else "GET"), route if route.startswith("/") else "/eco-sync/v1/" + route,
                             json.dumps(data) if data else None, fields)
                res = conn.getresponse()
                body = res.read()
                require(res.getheader("Cache-Control") == "no-store", "response is cacheable")
                return res.status, json.loads(body) if body else None
            finally:
                conn.close()

    @contextmanager
    def start():
        # Real sd_listen_fds handoff. This is not a system-wide unit or an installed proxy.
        with subprocess.Popen(["systemd-socket-activate", "--listen=" + str(endpoint),
                               *cli, "run-service"], stdout=subprocess.DEVNULL) as proc:
            try:
                deadline = time.monotonic() + 5
                while not endpoint.is_socket():
                    require(time.monotonic() < deadline and proc.poll() is None, "socket unavailable")
                    time.sleep(0.025)
                endpoint.chmod(0o600)
                call("health")
                yield
            finally:
                if proc.poll() is None:
                    proc.terminate()
                    proc.wait(18)
                    require(proc.returncode == 0, "unclean shutdown")
                endpoint.unlink(missing_ok=True)

    call("prepare", generation)
    call("check", reject=True)
    call("migrate")
    call("check")
    call("run-lab", reject=True)
    call("run-service", reject=True)
    with start():
        require(request("me/vault", token(key))[0] == 404, "implicit access")
        activation = "me/vault/activate"
        require(request(activation, method="POST")[0] == 401, "anonymous activation")
        for altered in (dict(client="eco-hub"), dict(audience="eco-hub"),
                        dict(audience=[lab["AUD"], "eco-hub"]), dict(typ="JWT")):
            require(request(activation, token(key, **altered), method="POST")[0] == 401, "wrong activation token")
        fresh = token(key, subject="fresh-op-test")
        require(request(activation, fresh, data={"space": space})[0] == 400, "caller-chosen space")
        status, new = request(activation, fresh, method="POST")
        require(status == 200 and new["subject"] == "fresh-op-test" and new["space"] != space,
                "self activation wrongly scoped")
        require(request(activation, token(key, subject="fresh-op-test"), method="POST") == (200, new),
                "repeat activation changed the vault")
        require(request(f"spaces/{new['space']}/pull", token(key),
                        {"X-Numa-Vault": new["vaultId"], "X-Numa-History": generation})[0] == 404,
                "other account accessed vault")
        require(request("/health/live") == (200, {"status": "live"}), "liveness")
        require(request("/health/ready") == (200, {"status": "ready"}), "readiness")
        current = json.loads((state / "install/current.json").read_bytes())
        authority = state / "install" / current["slot"] / current["namespace"] / "authorization.db"
        # A disposable instance only. Without the binding schema the anonymous
        # discovery (401) and metadata (200) alone would still report false green.
        with closing(sqlite3.connect(authority)) as connection:
            connection.execute("PRAGMA user_version=999")
        try:
            require(request("/health/live") == (200, {"status": "live"}), "process not live")
            require(request("/health/ready") == (503, {"status": "unavailable"}), "false readiness")
            require(request("me/vault")[0] == 401 and request("info")[0] == 200, "changed public contract")
            call("health", reject=True)
        finally:
            with closing(sqlite3.connect(authority)) as connection:
                connection.execute("PRAGMA user_version=1")
        call("health")
        require(request("/health/ready", extra={"Host": "other.example.invalid"})[0] == 421, "probe host mismatch")
        require(request("info", extra={"Host": "other.example.invalid"})[0] == 421, "host mismatch")
        require(request("info", extra={"X-Forwarded-Proto": "http"})[0] == 421, "scheme mismatch")
        call("owner-assign", subject, space, "operator", reject=True)
    print("service: migration, socket-only startup, liveness/readiness, unavailable authority rejected by health, origin and offline lock OK", flush=True)
    call("owner-assign", subject, space, "operator")
    call("grant-rw", subject, space, "operator")
    call("bind", subject, vault, space, "operator", "--allow-local-edits")
    pull, push = f"spaces/{space}/pull", f"spaces/{space}/push"
    text = "nota de verificação"
    change = dict(replicaId="a", opId="one", recordType="note", recordId="one", kind="put",
                  revision="rev1", body=text, bodyHash=hashlib.sha256(text.encode()).hexdigest())
    with start():
        for altered in (dict(client="eco-hub"), dict(audience="eco-hub"),
                        dict(audience=[lab["AUD"], "eco-hub"]), dict(typ="JWT")):
            require(request("me/vault", token(key, **altered))[0] == 401, "unexpected token profile")
        status, result = request("me/vault", token(key, audience=[lab["AUD"]]))
        require(status == 200 and result["subject"] == subject and result["historyGeneration"] == generation
                and result["vaultId"] == vault and result["serviceOrigin"] == lab["ORIGIN"], "wrong discovery")
        require(request(push, token(key), {}, change)[0] == 403, "missing vault accepted")
        require(request(push, token(key), binding | {"X-Numa-History": "old"}, change)[0] == 409, "old history accepted")
        status, ack = request(push, token(key), binding, change)
        require(status == 200 and ack["outcome"] == "accepted" and ack["receipt"]["author"] == subject,
                "no authoritative receipt")
    print("service: Hub and multi-audience refused, Numa binding, generation and authored receipt OK", flush=True)
    call("backup", backups / "initial", receipts / "initial")
    call("verify-backup", backups / "initial", receipts / "initial")
    with start():
        same = token(key)
        status, page = request(pull, same, binding)
        require(status == 200 and len(page["deltas"]) == 1 and page["deltas"][0]["body"] == text, "lost edit")
        call("grant-revoke", subject, space)
        for route, body in ((push, change), (pull, None), ("me/vault", None)):
            require(request(route, same, binding, body)[0] in (403, 404), "revoked access survived")
    call("restore", backups / "initial", receipts / "initial", "second-generation")
    with start():
        require(request("me/vault", token(key))[0] in (403, 404), "restored revoked binding")
        require(request("me/vault/activate", token(key), method="POST")[0] in (403, 404),
                "restore caused automatic reissuance")
        status, recovered = request("me/vault", token(key, subject="fresh-op-test"))
        require(status == 200 and recovered["vaultId"] == new["vaultId"] and recovered["space"] == new["space"]
                and recovered["historyGeneration"] == "second-generation", "self activation lost on recovery")

    print("service: restart, verified backup, live revocation and offline restore preserved withdrawal OK", flush=True)


if __name__ == "__main__":
    os.umask(0o077)
    with TemporaryDirectory() as directory:
        run(Path(sys.argv[1]).resolve(strict=True), sys.argv[2], Path(directory).resolve())
