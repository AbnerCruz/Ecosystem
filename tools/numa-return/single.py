"""Two one-use encrypted responses. Only the second job may write."""
import hashlib
import json
import os
from pathlib import Path
import sys
sys.path.insert(0,str(Path(__file__).resolve().parent))
import authorization as a
from authorization import n,require
import devices
import job
import recipient
import promotion


def admitted(env, token, report):
    sha = env["GITHUB_SHA"]
    rid = int(env["GITHUB_RUN_ID"])
    get = lambda p:n.pull.api(a.REPO+p,token)
    api = lambda p:get("/actions/"+p)
    i = a.source(get,sha)
    require(str(i["environment_id"]) == env["ENVIRONMENT_ID"] and n.seal(i) == env["INTENT"]
            and env["GITHUB_RUN_ATTEMPT"] == "1" and sha == env["EXPECTED_MAIN"], "admission changed")
    a.environment(get,i)
    a.checks(api,sha)
    fields = a.build(api,sha,i,i["previous"])
    # The child may be scheduled before the coordinator's final artifact upload.
    if not report:
        parent = env["COORDINATOR"]
        require(n.re.fullmatch("[1-9][0-9]{0,19}",parent),"coordinator")
        for _ in range(12):
            caller=api("runs/"+parent)
            a.workflow(caller,a.PARENT,sha)
            require(caller["event"]=="schedule","wrong caller")
            if caller["status"]!="in_progress":
                break
            n.time.sleep(5)
    r = a.child(api,a.PROMOTE,sha,i,False)
    require(r["id"]==rid and r["display_title"].split()[1]==env["COORDINATOR"] and env["GITHUB_ACTOR_ID"]==str(a.BOT),"wrong receiver")
    if report is not None:
        a.owner(api,rid,i)
    return i,fields,a.policy(i,fields,rid,report)


def run(phase,env):
    os.umask(0o077)
    token=os.environ.pop("GH_TOKEN")
    rid=int(env["GITHUB_RUN_ID"])
    publish=env["GITHUB_JOB"]=="promote"
    require(publish or env["GITHUB_JOB"]=="review","wrong role")
    report=json.loads(env["REPORT"],object_pairs_hook=n.approval.unique) if publish else None
    require(not publish or isinstance(report,dict),"missing validation")
    i,fields,policy=admitted(env,token,report)
    digest=n.seal(policy)
    raw=a.canonical(policy)
    work=Path(env["RUNNER_TEMP"])/"numa-delivery"
    if phase=="issue":
        if not publish:
            devices.available(env["LAB_DRIVER_SHA256"])
        work.mkdir(mode=0o700)
        job.verified_tools(env,i,work)
        ticket,cap=recipient.issue(work,rid,digest,raw)
        n.record(work/"recipient.json",ticket)
        n.record(work/"session.json",dict(cap=cap,binding=n.seal(ticket)))
        return
    require(phase=="finish" and work.resolve()==work and not work.stat().st_mode & 0o077,"bad stage")
    ticket=json.loads((work/"recipient.json").read_bytes())
    session=json.loads((work/"session.json").read_bytes())
    require(session["binding"]==n.seal(ticket) and ticket["run"]==rid and ticket["attempt"]==1,"session changed")
    cfg=job.verified_tools(env,i,work)
    apk,r=job.fetch(env["APPROVED_RETURN_HOST"],ticket,session["cap"],recipient.resume(work,ticket,digest,raw))
    require(r["input"]==fields,"wrong build")
    n.sign.inspect(cfg,apk,n.CERT)
    n.static(cfg,apk,fields)
    def guard():
        require(admitted(env,token,report)==(i,fields,policy),"revoked")
    if not publish:
        evidence=devices.prove(cfg,apk,r,i["previous"],env["LAB_DRIVER_SHA256"])
        guard()
        result=dict(evidence=evidence,receipt_sha256=n.seal(r),validation=digest)
        target=a.policy(i,fields,rid,result)
        n.record(work/"report.json",result)
        with open(env["GITHUB_STEP_SUMMARY"],"a") as out:
            print("### Numa Conta Abi · solicitação de publicação\n\n```json",file=out)
            print(json.dumps(dict(run=rid,attempt=1,environment=a.ENV,definition=env["DEFINITION"],
                  candidate=fields,previous=i["previous"],proof=result,expires=i["expires"],
                  publication=n.seal(target)),indent=2),file=out)
            print("```",file=out)
        with open(env["GITHUB_OUTPUT"],"a") as out:
            print("report="+a.canonical(result).decode(),file=out)
            print("signed="+r["signed_sha256"],file=out)
        return
    guard()
    result=promotion.reconcile(promotion.GitHub(token),policy,i["previous"],r,apk,report["evidence"],guard)
    print(json.dumps({k:result[k] for k in ("state","tag","release","asset","source","signed_sha256")}))


if __name__=="__main__":
    try:
        run(sys.argv[1],os.environ)
    except Exception:
        sys.exit("Numa stopped. Check admission, Android lab, receipt, deployment review and custody ledger.")
