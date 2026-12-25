#!/usr/bin/env python3
"""Exercise the packaged Linux binary offline. Requires Python 3.11+ and cryptography on the test bench only."""
import base64
from contextlib import contextmanager
import gzip
import hashlib
from http.client import HTTPConnection
import json
import os
from pathlib import Path
import shutil
import socket
import subprocess
from uuid import uuid4
import sys
from tempfile import TemporaryDirectory
import time
from cryptography.hazmat.primitives import hashes
from cryptography.hazmat.primitives.asymmetric import padding, rsa

OPS = Path(__file__).resolve().with_name("numa-ops.py")
ARCHIVE = "eco-sync-linux-x64.tar.gz"
ISSUER, CLIENT, AUD = "https://identity.example.invalid/realms/test", "test-numa", "test-sync"
ORIGIN, INSTANCE = "https://sync.example.invalid/", "test-instance"
SUBJECT, VAULT, SPACE = "test-subject", "anonymous-test-id", "test-space"


def require(ok, message):
    if not ok:
        raise RuntimeError(message)


def b64(value):
    return base64.urlsafe_b64encode(value).rstrip(b"=").decode("ascii")


def number(value):
    return b64(value.to_bytes((value.bit_length() + 7) // 8, "big"))


def sha(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def token(key, *, client=CLIENT, audience=AUD, typ="at+jwt", subject=SUBJECT):
    now = int(time.time())
    header = dict(typ=typ, alg="RS256", kid="test-only")
    claims = dict(iss=ISSUER, aud=audience, client_id=client, sub=subject, iat=now, exp=now + 180, jti=uuid4().hex)
    code = ".".join(b64(json.dumps(part).encode()) for part in (header, claims))
    return code + "." + b64(key.sign(code.encode(), padding.PKCS1v15(), hashes.SHA256()))


def fixture(archive, profiles, listen):
    # Never write the test key to disk. No real certificate, host, user, device or session is used.
    key = rsa.generate_private_key(public_exponent=65537, key_size=2048)
    pub = key.public_key().public_numbers()
    jwks = {"keys": [{"kty": "RSA", "kid": "test-only", "alg": "RS256", "use": "sig",
                      "n": number(pub.n), "e": number(pub.e)}]}
    if archive.stat().st_dev == profiles.stat().st_dev:
        os.link(archive, profiles / ARCHIVE)
    else:
        shutil.copyfile(archive, profiles / ARCHIVE)
    package = "invalid.example.numa"
    fp = hashlib.sha256(b"synthetic-test-profile-only").hexdigest().upper()
    fields = [package, fp, ISSUER, CLIENT, AUD, "identity.example.invalid", "/numa/account/callback"]
    (profiles / "NumaAndroid.profile").write_text("|".join(fields) + "\n")
    (profiles / "NumaSync.profile").write_text(f"{ORIGIN}|{INSTANCE}\n")
    (profiles / "public.jwks.json").write_text(json.dumps(jwks))
    review = {f.name: sha(f) for f in profiles.iterdir()}
    review["listen"] = listen
    (profiles / "review.json").write_text(json.dumps(review))
    return key, review


def run(archive, expected, consumer, tmp):
    require(sha(archive) == expected, "Unexpected package")
    print("archive", expected, flush=True)
    with socket.socket() as probe:
        probe.bind(("127.0.0.1", 0))
        port = probe.getsockname()[1]
    data, profiles, rollback, backups, receipts = [tmp / d for d in ("instance", "first", "second", "snapshots", "receipts")]
    for directory in (data, profiles, rollback, backups, receipts):
        directory.mkdir(mode=0o700)
    key, review = fixture(archive, profiles, f"http://127.0.0.1:{port}")

    def command(action, *args, kit=profiles):
        return [sys.executable, "-I", OPS, data, kit, sha(kit / "review.json"), action, *args]

    def call(action, *args, kit=profiles, reject=False, reason=None):
        proc = subprocess.run(command(action, *args, kit=kit), text=True, stdout=subprocess.PIPE,
                              stderr=subprocess.STDOUT, timeout=45)
        require((proc.returncode != 0) == reject and (not reason or reason in proc.stdout),
                f"{action} failed expectation: {proc.returncode}: {proc.stdout[:520]}")
        return proc.stdout

    def request(path, auth=False, *, vault=None, generation=None):
        conn = HTTPConnection("127.0.0.1", port, timeout=3)
        try:
            headers = {"Authorization": "Bearer " + token(key)} if auth else {}
            if vault is not None:
                headers.update({"X-Numa-Vault": vault, "X-Numa-History": generation})
            conn.request("GET", "/eco-sync/v1/" + path, headers=headers)
            res = conn.getresponse()
            return res.status, json.loads(res.read())
        finally:
            conn.close()

    @contextmanager
    def live(kit=profiles):
        with subprocess.Popen(command("run-lab", kit=kit), stdout=subprocess.DEVNULL) as proc:
            try:
                deadline = time.monotonic() + 25
                while True:
                    require(proc.poll() is None, "packaged host did not start")
                    try:
                        status, info = request("info")
                        require(status == 200 and "eco-sync" in info.values(), "wrong service")
                        break
                    except ConnectionRefusedError:
                        require(time.monotonic() < deadline, "timeout starting the local server")
                        time.sleep(0.05)
                yield
            finally:
                if proc.poll() is None:
                    proc.terminate()
                    proc.wait(15)
                    require(proc.returncode == 0, "unclean shutdown")

    def numa(mode):
        # A new process, a new short-lived test credential and separate disposable journals each time.
        result = subprocess.run(["dotnet", consumer, mode, str(port)], input=token(key) + "\n", text=True,
                                stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=35)
        require(result.returncode == 0, f"Numa Core {mode} failed ({result.returncode})")
        return json.loads(result.stdout)

    def discover(generation, visible, vault=VAULT):
        status, body = request("me/vault", True)
        if visible:
            require(status == 200 and body == dict(issuer=ISSUER, audience=AUD, client=CLIENT,
                    serviceOrigin=ORIGIN, serviceInstance=INSTANCE, subject=SUBJECT,
                    vaultId=vault, space=SPACE, allowLocalEdits=True, historyGeneration=generation),
                    f"expected the exact binding; status={status} fields={list(body)}")
        else:
            require(status in (403, 404) and "space" not in body, f"binding recreated: {status}")

    # A second reviewed launch record selects a distinct artifact slot with the same application.
    # Switch and rollback exercise the real binary without changing any app version.
    def second_kit():
        for name in ("NumaAndroid.profile", "NumaSync.profile", "public.jwks.json"):
            shutil.copyfile(profiles / name, rollback / name)
        with gzip.open(archive, "rb") as src, gzip.GzipFile(filename=str(rollback / ARCHIVE),
                                                         mode="wb", compresslevel=1, mtime=0) as dst:
            shutil.copyfileobj(src, dst)
        alternate = review | {ARCHIVE: sha(rollback / ARCHIVE)}
        require(alternate[ARCHIVE] != review[ARCHIVE], "expected distinct transport")
        (rollback / "review.json").write_text(json.dumps(alternate))

    previous = (profiles / "NumaSync.profile").read_bytes()
    (profiles / "NumaSync.profile").write_bytes(previous + b"\n")
    call("prepare", "g1", reject=True)
    require(not list(data.iterdir()), "mismatch touched destination")
    (profiles / "NumaSync.profile").write_bytes(previous)
    call("prepare", "g1")
    call("prepare", "g1")
    call("check", reject=True)
    call("owner-assign", SUBJECT, SPACE, "operator", reject=True)
    call("migrate")
    call("check")
    print("preparation: pin mismatch refused, idempotent prepare, explicit migration and check passed", flush=True)
    binding = [SUBJECT, VAULT, SPACE, "operator", "--allow-local-edits"]
    call("bind", *binding, reject=True)
    call("owner-assign", SUBJECT, SPACE, "operator")
    call("bind", *binding, reject=True)
    call("grant-rw", SUBJECT, SPACE, "operator")
    require("Created" in call("bind", *binding), "missing binding")
    require("AlreadyBound" in call("bind", *binding), "duplicate binding")
    note = "Uma nota descartável com autoria preservada."
    pull = f"spaces/{SPACE}/pull?limit=5"
    with live():
        discover("g1", True)
        original_data = numa("write")
        status, before = request(pull, True, vault=VAULT, generation="g1")
        deltas = before["deltas"]
        notes = [row for row in deltas if row["recordType"] == "numa.note"]
        require(status == 200 and len(deltas) == 3 and len(notes) == 1
                and sum(row["recordType"] == "numa.data.tx" for row in deltas) == 2
                and all(row["author"] == SUBJECT for row in deltas) and notes[0]["body"] == note
                and notes[0]["revision"] == original_data["note"], "incomplete authored data before backup")
        call("migrate", reject=True, reason="em uso")
    print("host: explicit owner + grant + binding, verified discovery and maintenance exclusion passed", flush=True)
    original = [backups / "original", receipts / "original"]
    call("backup", *original)
    call("verify-backup", *original)
    with live():
        discover("g1", True)
        call("grant-revoke", SUBJECT, SPACE)
        discover("g1", False)
    print("live revocation: running process observed removal on its next authenticated request", flush=True)
    second_kit()
    current = sha(profiles / "review.json")
    other = sha(rollback / "review.json")
    call("select", current, backups / "switch", receipts / "switch", kit=rollback)
    call("check", reject=True)
    with live(rollback):
        discover("g1", False)
    call("rollback", other, backups / "return", receipts / "return")
    with live():
        discover("g1", False)
    print("rollback: two transport digests of same binary; revoked grant remained withdrawn", flush=True)
    call("restore", *original, "g1", reject=True)
    # A local interruption immediately before the last atomic rename must leave a retryable install.
    marker = data / "install" / "current.json"
    old_state = marker.read_bytes()
    interrupt = """
import os, runpy, sys
from pathlib import Path
def replace(src, target):
    if Path(target).name != "current.json":
        raise RuntimeError("unexpected replacement")
    raise OSError("disposable target interrupted before selection")
os.replace = replace
runpy.run_path(sys.argv[0], run_name="__main__")
"""
    restore = command("restore", *original, "g2")
    result = subprocess.run([*restore[:2], "-c", "import sys; sys.argv.pop(0)\n" + interrupt,
                             *restore[2:]], stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                            text=True, timeout=45)
    require(result.returncode != 0 and "Serviço parado" not in result.stdout and marker.read_bytes() == old_state
            and len(list((data / "install").glob("data-*"))) == 2, "interrupted restore changed selected state")
    call("restore", *original, "g2")
    with live():
        discover("g2", False)
    call("grant-rw", SUBJECT, SPACE, "operator")
    with live():
        discover("g2", False)
    call("bind", *binding, reject=True, reason="Conflict")
    new_vault = "separate-test-vault"
    require("Created" in call("bind", SUBJECT, new_vault, *binding[2:]), "explicit new binding absent")
    with live():
        discover("g2", True, new_vault)
        status, after = request(pull, True, vault=new_vault, generation="g2")
        require(status == 200 and before == after, "restored page diverges from original data")
        require(numa("read") == original_data, "new client did not reopen the same note and table")
    print("Numa Core: same authored note revision, table definition and one persisted row in a second process", flush=True)
    require(len(list((data / "install").glob("data-*"))) == 3, "original or interrupted store not preserved")
    print("restore: interrupted switch retried, distinct generation; no revival on regrant; only a new vault issued", flush=True)


if __name__ == "__main__":
    os.umask(0o077)
    with TemporaryDirectory() as temp:
        run(Path(sys.argv[1]).resolve(strict=True), sys.argv[2], Path(sys.argv[3]).resolve(strict=True),
            Path(temp).resolve())
