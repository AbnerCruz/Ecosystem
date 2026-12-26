"""DEC-0085. Read the two public fields for a future reviewed intent. No dispatch, key or write."""
import base64
import hashlib
import http.client
import json
import re
import ssl
import subprocess
import sys
import tempfile
import time
from pathlib import Path

HOST = "conta.abicruz.com.br"
PATH = "/numa/entrada.json"
LIMIT = 6144


def require(condition):
    if not condition:
        raise ValueError("invalid transport proposal")


def fields(raw, deadline):
    def unique(items):
        require(len(items) == len(dict(items)))
        return dict(items)

    require(0 < len(raw) <= LIMIT)
    doc = json.loads(raw, object_pairs_hook=unique)
    require(set(doc) == {"transfer_certificate", "return_cert_sha256"})
    pin = doc["return_cert_sha256"]
    require(re.fullmatch("[0-9a-f]{64}", pin))
    der = base64.b64decode(doc["transfer_certificate"], validate=True)
    require(0 < len(der) <= 4096 and base64.b64encode(der).decode() == doc["transfer_certificate"])
    require(hashlib.sha256(der).hexdigest() != pin)

    def openssl(*args, data=der):
        return subprocess.run(["openssl", *args], input=data, capture_output=True,
                              timeout=10, check=True).stdout

    def cert(*args):
        return openssl("x509", "-inform", "DER", *args)

    require(cert("-outform", "DER") == der)
    require(cert("-subject", "-nameopt", "RFC2253", "-noout").strip() == b"subject=CN=Numa-transfer")
    public = cert("-pubkey", "-noout")
    require(b"(3072 bit)" in openssl("rsa", "-pubin", "-noout", "-text", data=public).splitlines()[0])
    start, end = [ssl.cert_time_to_seconds(s.split("=", 1)[1]) for s in
                  cert("-dates", "-noout").decode().splitlines()]
    require(type(deadline) is int and start <= time.time() < deadline <= end <= start + 7*86400)
    with tempfile.TemporaryDirectory() as tmp:
        path = Path(tmp)/"public.pem"
        path.write_bytes(cert("-outform", "PEM"))
        openssl("verify", "-check_ss_sig", "-CAfile", path, path, data=b"")
    return doc


def fetch(deadline):
    conn = http.client.HTTPSConnection(HOST, 443, timeout=12, context=ssl.create_default_context())
    try:
        conn.request("GET", PATH, headers={"Accept-Encoding": "identity"})
        with conn.getresponse() as r:
            require(r.status == 200 and r.getheader("Content-Type") == "application/json"
                    and r.getheader("Cache-Control") == "no-store"
                    and all(r.getheader(h) is None for h in ("Location", "Content-Encoding",
                                                             "Content-Range", "Transfer-Encoding")))
            raw = r.read(LIMIT+1)
            require(r.getheader("Content-Length") == str(len(raw)))
            return fields(raw, deadline)
    finally:
        conn.close()


if __name__ == "__main__":
    try:
        _, deadline = sys.argv
        print(json.dumps(fetch(int(deadline)), sort_keys=True, separators=(",", ":")))
    except Exception:
        sys.exit("STOP: public transport fields unavailable, invalid or expired")
