"""Ephemeral job-local recipient. Keep the key and capability off command lines and logs."""
import base64
import hashlib
import json
import re
import secrets
import subprocess
import time
import numa as n
import authorization as a


def check(r, fields):
    n.require(set(r) == {"input", "signed_sha256", "payload_sha256", "cipher_sha256",
                         "signed_size", "state"} and r["input"] == fields and
              r["state"] == "signed-private-not-published" and type(r["signed_size"]) is int
              and 0 < r["signed_size"] <= LIMIT and r["signed_sha256"] != fields["apk_sha256"],
              "wrong receipt")
    for k in ("signed_sha256", "payload_sha256", "cipher_sha256"):
        n.require(n.pull.HEX.fullmatch(r[k]), "bad digest")
META = 8192
TTL = 600
LIMIT = n.pull.LIMIT + 65536
WORKFLOW = ".github/workflows/numa-account-promote.yml"


def approval_for(decision_digest, decision_bytes):
    n.require(hashlib.sha256(decision_bytes).hexdigest() == decision_digest, "wrong decision bytes")
    approval = json.loads(decision_bytes, object_pairs_hook=n.approval.unique)
    n.require(((approval["allow_publication"] is True and approval["mode"]==a.DIRECT)
               or (approval["allow_publication"] is False and approval["mode"]=="numa-test-v1"
                   and n.pull.HEX.fullmatch(approval["build"]))) and approval["app"] == "numa"
              and approval.get("origin") == a.ORIGIN
              and type(approval.get("previous_generation")) is int and approval["previous_generation"] > 0
              and type(approval.get("generation")) is int and approval["generation"] == approval["previous_generation"]+1
              and type(approval["expires"]) is int and approval["expires"] > time.time(), "decision")
    return approval


def issue(work, run, decision_digest, decision_bytes):
    approval = approval_for(decision_digest, decision_bytes)
    pem, key = work/"recipient.pem", work/"private.pem"
    subprocess.run(["openssl","req","-newkey","rsa:3072","-nodes","-x509","-days","1",
                    "-subj","/CN=disposable","-keyout",key,"-out",pem], check=True,
                   stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=40)
    key.chmod(0o600)
    der = subprocess.check_output(["openssl","x509","-in",pem,"-outform","DER"],timeout=10)
    cap = secrets.token_hex(32)
    ticket = dict(run=run, attempt=1, decision=decision_digest,
                  commitment=hashlib.sha256(cap.encode("ascii")).hexdigest(),
                  certificate=base64.b64encode(der).decode("ascii"),
                  expires=min(approval["expires"], int(time.time())+TTL))
    return ticket, cap


def resume(work, ticket, decision_digest, decision_bytes):
    approval = approval_for(decision_digest, decision_bytes)
    pem, key = work/"recipient.pem", work/"private.pem"
    n.require(ticket["decision"] == decision_digest and time.time() < ticket["expires"] <= approval["expires"],
              "different or expired session")
    binding = n.seal(ticket)
    used = False

    def accept(status, headers, stream):
        # Raw header pairs, not a dict which would hide duplicate content lengths.
        nonlocal used
        n.require(not used and n.seal(ticket) == binding and time.time() < ticket["expires"],
                  "consumed or expired")
        used = True
        meta = {}
        for k,v in headers:
            k = k.lower()
            n.require(k not in meta, "duplicate header")
            meta[k] = v
        n.require(status == 200 and meta.get("content-type") == "application/pkcs7-mime"
                  and meta.get("cache-control") == "no-store"
                  and not set(meta).intersection({"content-encoding","content-range","transfer-encoding","location"})
                  and re.fullmatch("[1-9][0-9]{0,8}",meta.get("content-length","")), "unexpected response")
        remaining = int(meta["content-length"])
        n.require(remaining <= LIMIT, "oversize")
        cipher, clear = work/"reply.cms", work/"private"
        with cipher.open("xb") as f:
            while remaining:
                block = stream.read(min(65536, remaining))
                n.require(0 < len(block) <= remaining and time.time() < ticket["expires"], "short reply")
                f.write(block)
                remaining -= len(block)
            n.require(not stream.read(1), "trailing bytes")
        subprocess.run(["openssl","cms","-decrypt","-binary","-inform","DER","-in",cipher,
                        "-recip",pem,"-inkey",key,"-out",clear],check=True,timeout=90,
                       stderr=subprocess.DEVNULL, stdin=subprocess.DEVNULL)
        apk = work/"Numa-signed.apk"
        with clear.open("rb") as src, apk.open("xb") as out:
            header = src.readline(META)
            n.require(header.endswith(b"\n"), "missing binding")
            doc = json.loads(header,object_pairs_hook=n.approval.unique)
            r = doc["receipt"]
            fields = r["input"]
            check(r, {k:fields[k] for k in n.FIELDS})
            n.require(set(doc) == {"ticket_sha256","receipt"} and doc["ticket_sha256"] == binding
                      and ((approval["mode"] == "numa-test-v1" and n.seal(fields)==approval["build"])
                           or (approval["allow_publication"] is True and n.seal(r)==approval["receipt_sha256"]
                               and r["signed_sha256"]==approval["signed_sha256"] and r["signed_size"]==approval["signed_size"]))
                      and all(approval[k] == fields[k] for k in ("versionCode","versionName","source")),
                      "wrong original receipt")
            while block := src.read(65536):
                out.write(block)
        n.require(apk.stat().st_size == r["signed_size"] and n.sign.digest(apk) == r["signed_sha256"]
                  and n.sign.payload(apk) == r["payload_sha256"]
                  and time.time() < ticket["expires"], "wrong or stale candidate")
        # No authority to install or publish. Full promotion checks remain mandatory.
        return apk, r

    return accept
