"""Two one-use encrypted responses. Neither job publishes the signed APK."""
from contextlib import contextmanager
import hashlib
import json
import os
from pathlib import Path
import sys
sys.path.insert(0,str(Path(__file__).resolve().parent))
import authorization as a
from authorization import n,require
import job
import recipient
import promotion


def admitted(env, token, report):
    sha = env["GITHUB_SHA"]
    rid = int(env["GITHUB_RUN_ID"])
    get = lambda p:n.pull.api(a.REPO+p,token)
    api = lambda p:get("/actions/"+p)
    signed = env.get("RESUME_SIGNED","")
    if signed:
        require(signed == a.RESUME_DIGEST and env["SOURCE_SHA"] == a.RESUME_SOURCE
                and sha != a.RESUME_SOURCE and env["INTENT"] == a.RESUME_INTENT, "wrong resume request")
        i,fields = a.resume(get,sha)
        require(fields["source"] == a.RESUME_SOURCE, "wrong verifier revision")
    else:
        i = a.source(get,sha)
    require(str(i["environment_id"]) == env["ENVIRONMENT_ID"] and n.seal(i) == env["INTENT"]
            and env["GITHUB_RUN_ATTEMPT"] == "1" and sha == env["EXPECTED_MAIN"], "admission changed")
    a.environment(get,i)
    if not signed:
        a.checks(api,sha)
        fields = a.build(api,sha,i,i["previous"])
    # The child may be scheduled before the coordinator's final artifact upload.
    if not report:
        parent = env["COORDINATOR"]
        require(n.re.fullmatch("[1-9][0-9]{0,19}",parent),"coordinator")
        for _ in range(12):
            caller=api("runs/"+parent)
            a.workflow(caller,a.PARENT,sha)
            events = ("workflow_dispatch",) if signed else ("schedule","workflow_run")
            require(caller["event"] in events, "wrong caller")  # child verifies origin below
            if caller["status"]!="in_progress":
                break
            n.time.sleep(5)
    r = a.resume_child(api,sha,i,False) if signed else a.child(api,a.PROMOTE,sha,i,False)
    require(r["id"]==rid and r["display_title"].split()[1]==env["COORDINATOR"] and env["GITHUB_ACTOR_ID"]==str(a.BOT),"wrong receiver")
    if report is not None:
        a.owner(api,rid,i)
    policy = a.policy(i,fields,rid,report)
    if signed and report is not None:
        require(policy["signed_sha256"] == a.RESUME_DIGEST and policy["signed_size"] == a.RESUME_SIZE
                and policy["receipt_sha256"] == a.RESUME_RECEIPT, "wrong review proof")
    require(promotion.channel(get,i) is True, "official predecessor changed")
    return i,fields,policy


def verify_artifact(cfg, apk, r, fields, previous):
    require(r["state"] == "signed-private-not-published" and r["input"] == fields
            and apk.stat().st_size == r["signed_size"] and n.sign.digest(apk) == r["signed_sha256"]
            and n.sign.payload(apk) == r["payload_sha256"], "wrong signed artifact")
    n.sign.check_version(fields, previous)
    n.sign.inspect(cfg, apk, n.CERT)
    promotion.verify_profiles(apk)
    n.static(cfg, apk, fields)
    return a.artifact(fields, previous, r["signed_sha256"], r["payload_sha256"])


@contextmanager
def stage(env, label):
    # The workflow suppresses stderr. Write only constants to the job summary.
    try:
        yield
    except Exception as exc:
        if isinstance(exc, job.NoEnvelope):
            label = "NO_ENVELOPE"
        elif isinstance(exc, job.WindowClosed):
            label = "WINDOW_CLOSED"
        try:
            with open(env["GITHUB_STEP_SUMMARY"],"a") as out:
                print("Numa STOP · "+label,file=out)
        except (KeyError, OSError):
            pass
        raise


def run(phase,env):
    os.umask(0o077)
    token=os.environ.pop("GH_TOKEN")
    rid=int(env["GITHUB_RUN_ID"])
    publish=env["GITHUB_JOB"]=="promote"
    require(publish or env["GITHUB_JOB"]=="review","wrong role")
    report=json.loads(env["REPORT"],object_pairs_hook=n.approval.unique) if publish else None
    require(not publish or isinstance(report,dict),"missing validation")
    with stage(env,"ADMISSION"):
        i,fields,policy=admitted(env,token,report)
    digest=n.seal(policy)
    raw=a.canonical(policy)
    work=Path(env["RUNNER_TEMP"])/"numa-delivery"
    if phase=="issue":
        work.mkdir(mode=0o700)
        job.verified_tools(env,i,work)
        ticket,cap=recipient.issue(work,rid,digest,raw)
        n.record(work/"recipient.json",ticket)
        n.record(work/"session.json",dict(cap=cap,binding=n.seal(ticket)))
        return
    with stage(env,"SESSION"):
        require(phase=="finish" and work.resolve()==work and not work.stat().st_mode & 0o077,"bad stage")
        ticket=json.loads((work/"recipient.json").read_bytes())
        session=json.loads((work/"session.json").read_bytes())
        require(session["binding"]==n.seal(ticket) and ticket["run"]==rid and ticket["attempt"]==1,"session changed")
        cfg=job.verified_tools(env,i,work)
    with stage(env,"DELIVERY"):
        apk,r=job.fetch(env["APPROVED_RETURN_HOST"],ticket,session["cap"],recipient.resume(work,ticket,digest,raw))
    with stage(env,"ARTIFACT"):
        if env.get("RESUME_SIGNED"):
            require(r["signed_sha256"] == a.RESUME_DIGEST and r["signed_size"] == a.RESUME_SIZE
                    and n.seal(r) == a.RESUME_RECEIPT, "wrong original receipt")
        evidence=verify_artifact(cfg,apk,r,fields,i["previous"])
    def guard():
        with stage(env,"REVALIDATION"):
            require(admitted(env,token,report)==(i,fields,policy),"revoked")
    if not publish:
        guard()
        result=dict(evidence=evidence,receipt_sha256=n.seal(r),validation=digest,signed_size=r["signed_size"])
        target=a.policy(i,fields,rid,result)
        n.record(work/"report.json",result)
        with open(env["GITHUB_STEP_SUMMARY"],"a") as out:
            print("### Numa Conta Abi · solicitação de publicação\n\nDEC-0084 · APK verificado. Prova em dispositivo, SAF e Sync offline pendente.\n\n```json",file=out)
            print(json.dumps(dict(run=rid,attempt=1,environment=a.ENV,definition=env["DEFINITION"],
                  candidate=fields,previous=i["previous"],proof=result,expires=i["expires"],
                  origin=target["origin"],generation=target["generation"],decision=n.seal(target)),indent=2),file=out)
            print("```",file=out)
        with open(env["GITHUB_OUTPUT"],"a") as out:
            print("report="+a.canonical(result).decode(),file=out)
            print("signed="+r["signed_sha256"],file=out)
        return
    require(report["evidence"] == evidence and report["receipt_sha256"] == n.seal(r), "artifact changed")
    with stage(env,"FINAL_PROOF"):
        result=promotion.reconcile(i,policy,r,apk,evidence,ticket,report,guard)
        with open(env["GITHUB_OUTPUT"],"a") as out:
            print("seal="+n.seal(result),file=out)
        print(a.canonical(result).decode())


if __name__=="__main__":
    try:
        run(sys.argv[1],os.environ)
    except Exception:
        sys.exit("Numa stopped. Check admission, artifact, receipt, deployment review and custody ledger.")
