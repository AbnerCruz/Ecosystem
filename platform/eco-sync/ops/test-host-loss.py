#!/usr/bin/env python3
"""P13/P52: synthetic host loss only. No live issuer, service installation or operational data."""
from contextlib import contextmanager
from http.client import HTTPConnection
import json
import os
from pathlib import Path
import runpy
import shutil
import socket
import subprocess
import sys
from tempfile import TemporaryDirectory
import time

lab = runpy.run_path(str(Path(__file__).with_name("test-numa-ops.py")))
sha, require, token = (lab[k] for k in ("sha", "require", "token"))
subject, vault, space = (lab[k] for k in ("SUBJECT", "VAULT", "SPACE"))


def journey(tmp, archive, expected, consumer):
    require(sha(archive) == expected, "package pin")
    with socket.socket() as probe:
        probe.bind(("127.0.0.1", 0))
        port = probe.getsockname()[1]
    site, kit, history, receipts, auth, register, identity, device = [
        tmp / d for d in ("site", "kit", "history", "receipts", "auth", "register", "identity", "device")]
    for folder in (site, kit, history, receipts, auth, register, identity, device):
        folder.mkdir()
    key, review = lab["fixture"](archive, kit, f"http://127.0.0.1:{port}")
    seal = None

    def command(*args):
        extra = ["--selector-sha256", seal] if seal else []
        return [sys.executable, "-I", lab["OPS"], *extra, site, kit, sha(kit / "review.json"), *args]

    def call(*args, deny=False):
        p = subprocess.run(command(*args), capture_output=True, text=True, timeout=55)
        require((p.returncode != 0) == deny, f"unexpected {args[0]}: {p.returncode} {p.stdout[:160]} {p.stderr[:200]}")
        return p.stdout

    def get(route, who=subject, generation=None):
        conn = HTTPConnection("127.0.0.1", port, timeout=4)
        try:
            headers = {"Authorization": "Bearer " + token(key, subject=who)}
            if generation:
                headers.update({"X-Numa-Vault": vault, "X-Numa-History": generation})
            conn.request("GET", "/eco-sync/v1/" + route, headers=headers)
            result = conn.getresponse()
            return result.status, json.loads(result.read())
        finally:
            conn.close()

    @contextmanager
    def serving():
        with subprocess.Popen(command("run-lab"), stdout=subprocess.DEVNULL) as p:
            try:
                deadline = time.monotonic() + 30
                while True:
                    require(p.poll() is None, "host failed to start")
                    try:
                        require(get("info")[0] == 200, "wrong host")
                        break
                    except ConnectionRefusedError:
                        require(time.monotonic() < deadline, "host timeout")
                        time.sleep(.1)
                yield
            finally:
                if p.poll() is None:
                    p.terminate()
                    require(p.wait(15) == 0, "unclean shutdown")

    def client(mode):
        p = subprocess.run(["dotnet", consumer, mode, str(port), str(device)],
                           input=token(key) + "\n", capture_output=True, text=True, timeout=40)
        require(p.returncode == 0, f"client {mode} failed: {p.returncode}")
        return p.stdout.strip()

    call("prepare", "generation-before-loss")
    call("migrate")
    for who, vid, area in ((subject, vault, space), ("withdrawn", "old-vault", "old-space")):
        call("owner-assign", who, area, "lab")
        call("grant-rw", who, area, "lab")
        call("bind", who, vid, area, "lab", "--allow-local-edits")
    pull = f"spaces/{space}/pull?limit=10"
    with serving():
        require(get("me/vault", "withdrawn")[0] == 200, "grant not active before backup")
        client("offline")
        client("other")
        status, before = get(pull, generation="generation-before-loss")
        require(status == 200 and len(before["deltas"]) == 4, "expected original and concurrent revisions")

    def original_queue():
        return {str(f.relative_to(device)): sha(f) for journal in ("original", "concurrent")
                for f in (device / journal).rglob("*") if f.is_file()}

    pristine = original_queue()
    require(pristine, "missing durable queue")
    snapshot = [history / "copy", receipts / "receipt"]
    call("backup", *snapshot)
    call("export-authority", *snapshot, auth / "stale")
    call("grant-revoke", "withdrawn", "old-space")
    checkpoint = auth / "current"
    call("export-authority", *snapshot, checkpoint)
    witness = register / "current.json"
    idp = identity / "receipt.json"
    directory = identity / "synthetic-directory.json"
    directory.write_text(json.dumps(dict(issuer=lab["ISSUER"], subjects=[subject, "withdrawn"])))
    idp.write_text(json.dumps(dict(format="numa-identity-continuity-1", issuer=lab["ISSUER"],
        instance=lab["INSTANCE"], jwksSha256=review["public.jwks.json"], recoverySha256=sha(directory),
        subjectsPreserved=True, withdrawalsCurrent=True)))
    decision = dict(format="numa-recovery-1", checkpointSha256=sha(checkpoint / "checkpoint.json"),
                    identityReceiptSha256=sha(idp), nextGeneration="generation-after-loss")
    witness.write_text(json.dumps(decision))
    pin = sha(witness)
    # Discard the entire synthetic installation, including all slots and every selector.
    shutil.rmtree(site)
    site.mkdir()

    def restore(cp=checkpoint, stamp=pin, deny=True):
        result = call("recover-host", *snapshot, cp, witness, idp, stamp, deny=deny)
        if deny:
            require(not list(site.iterdir()), "refusal left state on new host")
        return result

    witness.rename(register / "held")
    restore()
    (register / "held").rename(witness)
    restore(auth / "absent")
    restore(auth / "stale")
    restore(stamp="0" * 64)
    witness.write_text(json.dumps(decision | {"nextGeneration": "generation-before-loss"}))
    restore(stamp=sha(witness))
    witness.write_text(json.dumps(decision))
    original = idp.read_bytes()
    idp.write_bytes(original + b" ")
    restore()
    idp.write_bytes(original)
    saved = (checkpoint / "authorization.db").read_bytes()
    shutil.copyfile(auth / "stale" / "authorization.db", checkpoint / "authorization.db")
    restore()
    (checkpoint / "authorization.db").write_bytes(saved)
    print("refused absent/stale authority, wrong pin, generation rollback, changed IdP receipt and stale grants")
    result = restore(deny=False)
    marker = site / "install/current.json"
    record = json.loads((register / ("used-" + decision["checkpointSha256"]) / "current.json").read_text())
    require(record["approval"] == pin and record["selectorSha256"] == sha(marker)
            and "selector_sha256=" + sha(marker) in result, "independent selector not recorded")
    call("check", deny=True)
    seal = record["selectorSha256"]
    selected = marker.read_bytes()
    state = json.loads(selected)
    require(state["used"] == ["generation-before-loss", "generation-after-loss"], "lost generations")
    marker.write_text(json.dumps(state | {"generation": "generation-before-loss", "used": state["used"][:1]}))
    call("check", deny=True)
    marker.write_bytes(selected)
    call("check")
    with serving():
        require(get("me/vault", "withdrawn")[0] in (403, 404), "withdrawn grant revived")
        require(get("me/vault")[1]["historyGeneration"] == "generation-after-loss", "generation not rotated")
        require(get(pull, generation="generation-before-loss")[0] == 409, "old generation accepted")
        print(client("review"))
        require(original_queue() == pristine, "offline journal changed during recovery")
        require(get(pull, generation="generation-after-loss") == (200, before), "review rewrote history")
    call("grant-rw", "withdrawn", "old-space", "lab")
    with serving():
        require(get("me/vault", "withdrawn")[0] in (403, 404), "old binding revived")
    site.rename(tmp / "recovered")
    site.mkdir()
    seal = None
    restore()
    witness.write_text(json.dumps(decision | {"nextGeneration": "generation-unseen"}))
    restore(stamp=sha(witness))
    print("new host: verified selection, stale client blocked, same data, no revived vault or decision replay")


if __name__ == "__main__":
    os.umask(0o077)
    with TemporaryDirectory() as temp:
        journey(Path(temp).resolve(), Path(sys.argv[1]).resolve(strict=True), sys.argv[2],
                Path(sys.argv[3]).resolve(strict=True))
