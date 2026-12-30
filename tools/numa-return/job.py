"""Owner dispatch only. Verify, receive and promote within a single protected job."""
import base64
import hashlib
import subprocess
import http.client
import json
import os
from pathlib import Path
import re
import ssl
import sys
import time
sys.path.insert(0, str(Path(__file__).resolve().parent))
import recipient
import numa as n
import promotion


def review(env, token):
    repo = n.pull.SOURCE_REPO
    sha = env["GITHUB_SHA"]
    n.require(env["GITHUB_ACTIONS"] == "true" and env["GITHUB_EVENT_NAME"] == "workflow_dispatch"
              and env["GITHUB_REPOSITORY"] == repo and env["GITHUB_REPOSITORY_ID"] == str(n.pull.SOURCE_ID)
              and env["GITHUB_REF"] == "refs/heads/main" and env["GITHUB_RUN_ATTEMPT"] == "1"
              and env["GITHUB_ACTOR_ID"] == "64279184"
              and env["GITHUB_ACTOR"] == env["GITHUB_TRIGGERING_ACTOR"] == "AbnerCruz"
              and env["GITHUB_WORKFLOW_REF"] == repo+"/"+recipient.WORKFLOW+"@refs/heads/main"
              and sha == env["GITHUB_WORKFLOW_SHA"] == env["EXPECTED_MAIN"]
              and re.fullmatch("[a-f0-9]{40}",sha), "unreviewed context")
    code = env["VERSION_CODE"]
    proof = n.approval.read_promotion(int(env["APPROVAL_PR"]),code,token)
    digest = env["DECISION_SHA256"]
    n.require(proof["approval_head"] == env["APPROVAL_HEAD"]
              and digest == env["READ_DIGEST"] == proof["manifest_sha256"]
              and proof["record"]["source"] == env["SOURCE_SHA"]
              and proof["record"]["versionCode"] == code, "review mismatch")
    base = "/repos/"+repo
    meta = n.pull.api(base+"/contents/docs/distribution/numa-approvals/"+code+".json?ref="+sha,token)
    raw = base64.b64decode("".join(meta["content"].split()),validate=True)
    approval = recipient.approval_for(digest,raw)
    n.require(approval == proof["record"] and all(n.pull.HEX.fullmatch(approval[k])
              for k in ("signed_sha256","receipt_sha256","evidence_sha256","previous_sha256"))
              and n.pull.api(base+"/git/ref/heads/main",token)["object"]["sha"] == sha,"main or decision changed")
    return raw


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


def reviewed_inputs(env, token, policy):
    proof = n.approval.reviewed_file(n.pull.SOURCE_REPO,n.pull.SOURCE_ID,int(env["APPROVAL_PR"]),
                                     env["VERSION_CODE"],token,"docs/distribution/numa-proofs",{64279184})
    inputs = proof["record"]
    n.require(proof["approval_head"] == env["APPROVAL_HEAD"]
              and set(inputs) == {"previous","evidence","assetlinks_sha256"}
              and n.seal(inputs["previous"]) == policy["previous_sha256"]
              and n.seal(inputs["evidence"]) == policy["evidence_sha256"]
              and n.pull.HEX.fullmatch(inputs["assetlinks_sha256"]), "reviewed proofs missing")
    previous, evidence = inputs["previous"], inputs["evidence"]
    n.require(set(previous) == {"versionCode","versionName","package","signer_sha256","signed_sha256"}
              and previous["package"] == n.PACKAGE and previous["signer_sha256"] == n.CERT
              and previous["versionCode"] != "0" and n.pull.HEX.fullmatch(previous["signed_sha256"])
              and int(policy["versionCode"]) == int(previous["versionCode"])+1
              and n.version(policy["versionName"]) > n.version(previous["versionName"])
              and set(evidence) == {"signed_sha256","previous_sha256","source","clean_install","upgrade",
                                    "app_link_verified","offline_restart_two_clients"}
              and evidence["source"] == policy["source"] and evidence["signed_sha256"] == policy["signed_sha256"]
              and evidence["previous_sha256"] == previous["signed_sha256"]
              and all(n.pull.HEX.fullmatch(v) for k,v in evidence.items() if k != "source"), "wrong proofs")
    return inputs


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


def run(phase, env):
    os.umask(0o077)
    token = os.environ.pop("GH_TOKEN")
    raw = review(env,token)
    digest = env["DECISION_SHA256"]
    policy = json.loads(raw, object_pairs_hook=n.approval.unique)
    inputs = reviewed_inputs(env,token,policy)
    work = Path(env["RUNNER_TEMP"])/"numa-delivery"
    rid = int(env["GITHUB_RUN_ID"])
    if phase == "issue":
        work.mkdir(mode=0o700)
        verified_tools(env,inputs,work)
        ticket,cap = recipient.issue(work,rid,digest,raw)
        n.record(work/"recipient.json",ticket)
        n.record(work/"session.json",dict(cap=cap,binding=n.seal(ticket)))
        return
    n.require(phase == "promote" and work.resolve() == work and not work.stat().st_mode & 0o077,"bad stage")
    ticket = json.loads((work/"recipient.json").read_bytes(),object_pairs_hook=n.approval.unique)
    session = json.loads((work/"session.json").read_bytes(),object_pairs_hook=n.approval.unique)
    n.require(session["binding"] == n.seal(ticket) and ticket["run"] == rid and ticket["attempt"] == 1,
              "different job")
    cfg = verified_tools(env,inputs,work)
    apk,r = fetch(env["APPROVED_RETURN_HOST"],ticket,session["cap"],recipient.resume(work,ticket,digest,raw))
    fields = r["input"]
    n.require(fields["package"] == n.PACKAGE and fields["signer_sha256"] == n.CERT
              and fields["identityProfileSha256"] == n.IDENTITY and fields["syncProfileSha256"] == n.SYNC,
              "wrong account release")

    previous, evidence = inputs["previous"],inputs["evidence"]
    pointer=dict(pr=int(env["APPROVAL_PR"]),head=env["APPROVAL_HEAD"],digest=digest,
                 notes=policy["notes"],expires=policy["expires"])
    def guard():
        n.require(promotion.publication(fields["versionCode"],pointer,evidence,r,previous,token)==policy
                  and reviewed_inputs(env,token,policy)==inputs and review(env,token)==raw,
                  "publication no longer approved")
    guard()
    promotion.validate(policy,previous,r,apk,evidence)
    n.sign.inspect(cfg,apk,n.CERT)
    n.static(cfg,apk,fields)
    result=promotion.reconcile(promotion.GitHub(token),policy,previous,r,apk,evidence,guard)
    print(json.dumps({k:result[k] for k in ("state","tag","release","asset","source","signed_sha256")}))


if __name__ == "__main__":
    try:
        run(sys.argv[1],os.environ)
    except Exception:
        sys.exit("Promotion stopped. Reconcile the origin ledger and GitHub release before any new decision.")
