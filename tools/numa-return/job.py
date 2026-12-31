"""Shared receiver helpers only. The pre-DEC-0083 standalone promotion path is retired."""
import hashlib
import subprocess
import http.client
import os
from pathlib import Path
import re
import ssl
import sys
import time
sys.path.insert(0, str(Path(__file__).resolve().parent))
import numa as n


class NoEnvelope(ValueError):
    """Only valid empty 404 responses were observed."""


class WindowClosed(ValueError):
    """Insufficient ticket lifetime for another request."""


def fetch(host,ticket,cap,accept):
    n.require(re.fullmatch(r"[a-z0-9][a-z0-9.-]{1,250}[a-z0-9]", host) and "." in host
              and ticket["commitment"] == hashlib.sha256(cap.encode("ascii")).hexdigest(),"bad destination")
    headers = {"Authorization":"Bearer "+cap,"X-Numa-Ticket":n.seal(ticket)}
    # Only a definite empty 404 can mean not ready. Never retry a failed or partial body.
    for attempt in range(36):
        if not ticket["expires"] > time.time()+20:
            raise WindowClosed("delivery window closed")
        conn = http.client.HTTPSConnection(host,443,timeout=15,context=ssl.create_default_context())
        try:
            conn.request("GET","/numa/return",headers=headers)
            r=conn.getresponse()
            if r.status != 404:
                return accept(r.status,r.getheaders(),r)
            n.require(r.getheader("Content-Length") == "0" and not r.getheader("Transfer-Encoding")
                      and r.getheader("Cache-Control") == "no-store","unexpected origin")
        finally:
            conn.close()
        time.sleep(15)
    raise NoEnvelope("no envelope")


def verified_tools(env, inputs, work):
    # Fixed HTTPS origin from the approved identity profile. No proxy, redirects or job token.
    sdk = Path(env["ANDROID_HOME"])
    tools = sdk/"build-tools"/"37.0.0"
    cfg = {k:tools/k for k in ("apksigner","zipalign","aapt2")}
    cfg["apkanalyzer"] = sdk/"cmdline-tools/latest/bin/apkanalyzer"
    n.require(all(p.is_file() and os.access(p,os.X_OK) for p in cfg.values()),"missing Android tools")
    source = Path(env["GITHUB_WORKSPACE"])/"source"
    n.pinned_verifiers(source)
    n.require(subprocess.check_output(["git","-C",source,"rev-parse","HEAD"],text=True).strip()
              == env["SOURCE_SHA"], "wrong checkout")
    conn = http.client.HTTPSConnection("conta.abicruz.com.br",443,timeout=15,context=ssl.create_default_context())
    try:
        conn.request("GET","/.well-known/assetlinks.json")
        resp=conn.getresponse()
        raw=resp.read(262145)
        n.require(resp.status == 200 and len(raw)<=262144
                  and hashlib.sha256(raw).hexdigest()==inputs["assetlinks_sha256"],"association changed")
    finally:
        conn.close()
    dal=work/"dal.json"
    dal.write_bytes(raw)
    return dict(cfg,trusted_checkout=source,assetlinks=dal,assetlinks_sha256=inputs["assetlinks_sha256"])


if __name__ == "__main__":
    sys.exit("Standalone promotion is disabled.")
