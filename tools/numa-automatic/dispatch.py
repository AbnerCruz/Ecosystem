"""Completion-driven coordinator with scheduled recovery. No publishing token or signing credentials."""
import json
import os
from pathlib import Path
import sys
import urllib.request
sys.path.insert(0, str(Path(__file__).resolve().parent))
import authorization as a
import promotion
from authorization import n,require


def active_parent(api,sha,run,trigger):
    # Only repeat the GET. An intermediate state never authorizes dispatch.
    for attempt in range(3):
        parent = api("runs/"+str(run))
        a.workflow(parent,a.PARENT,sha)
        require(parent["id"] == run, "parent id mismatch")
        require(parent["conclusion"] is None, "parent already concluded")
        upstream = a.origin(api,parent,sha)
        require(trigger == (str(upstream["id"]) if upstream else ""), "wrong triggering event")
        if parent["status"] == "in_progress":
            return upstream
        require(parent["status"] in ("queued","requested","pending"), "parent state rejected")
        if attempt < 2:
            n.time.sleep(attempt+1)
    raise ValueError("parent not active")


def wait_wake(get,sha,trigger,expires,attempts=100):
    """Only wait on reads. Re-run all admission checks in plan before the sole POST."""
    require(not trigger or a.re.fullmatch(r"[1-9][0-9]{0,19}",trigger),"bad build id")
    api = lambda path:get("/actions/"+path)
    for attempt in range(attempts):
        require(n.time.time() < expires and get("/git/ref/heads/main")["object"]["sha"] == sha,
                "wake expired or superseded")
        if a.runs(api,a.PROMOTE,sha):
            return False
        builds = a.runs(api,a.BUILD,sha)
        require(len(builds) <= 1,"ambiguous build")
        if not trigger:
            if builds:
                return False
            checks = [a.runs(api,name,sha) for name in a.CHECKS]
            require(all(r["status"] != "completed" or r["conclusion"] == "success"
                        for rows in checks for r in rows),"failed checks")
            if all(any(r["actor"]["id"] == a.BOT and r["event"] == "workflow_dispatch"
                       for r in rows) and all(r["status"] == "completed" for r in rows)
                   for rows in checks):
                return True
        else:
            # A new run may be readable by ID just before it enters the listing.
            row = builds[0] if builds else api("runs/"+trigger)
            a.workflow(row,a.BUILD,sha)
            require(str(row["id"]) == trigger and row["event"] == "workflow_dispatch"
                    and row["actor"]["id"] == row["triggering_actor"]["id"] == a.BOT,
                    "unexpected build")
            require(builds or attempt < 2,"build absent from history")
            if builds and row["status"] == "completed":
                require(row["conclusion"] == "success","failed build")
                return True
        if attempt+1 < attempts:
            n.time.sleep(20)
    raise ValueError("wake timed out, scheduled reconciliation remains active")


def plan(get,sha,run,i,channel,trigger):
    api = lambda p: get("/actions/"+p)
    upstream = active_parent(api,sha,run,trigger)
    admission = n.seal(i)
    a.environment(get,i)
    inputs = {"coordinator":str(run),"intent":admission}
    if a.runs(api,a.PROMOTE,sha):
        return None
    builds = a.runs(api,a.BUILD,sha)
    from_build = upstream and upstream["path"] == ".github/workflows/"+a.BUILD
    if upstream and not from_build:
        # The two post-integration checks may finish in either order.
        if builds or any(not any(r["event"] == "workflow_dispatch" and r["actor"]["id"] == a.BOT
                                 and r["status"] == "completed" for r in a.runs(api,name,sha))
                         for name in a.CHECKS):
            return None
    a.checks(api,sha)
    require(channel(i, not builds) is True, "origin not verified")
    require(i["expires"] > n.time.time(), "intent expired during origin check")
    if not builds:
        require(not from_build, "missing triggering build")
        return a.BUILD, dict(inputs,source_sha=sha,identity_sha256=n.IDENTITY,sync_sha256=n.SYNC,
                             transfer_certificate_der_b64=i["transfer_certificate"],
                             transfer_certificate_sha256=a.intent(i,i["previous"]),
                             version_name=i["versionName"],version_code=i["versionCode"])
    if not upstream and len(builds) == 1 and builds[0]["status"] != "completed":
        return None
    fields = a.build(api,sha,i,i["previous"])
    require(not upstream or fields["run_id"] == upstream["id"], "different triggering build")
    return a.PROMOTE,dict(inputs,main_sha=sha,proposal=a.canonical(i).decode())


def main():
    token = os.environ.pop("GH_TOKEN")
    sha = os.environ["GITHUB_SHA"]
    get = lambda p: n.pull.api(a.REPO+p,token)
    commit = a.integration(get,sha)
    if a.deadline(commit)<=n.time.time() or not a.eligible(get,sha,commit):
        return
    api=lambda path:get("/actions/"+path)
    if a.runs(api,a.PROMOTE,sha):
        return
    require(os.environ["DEFINITION"] == n.sign.digest(Path("../../.github/workflows/"+a.PROMOTE))
            and os.environ["ENVIRONMENT_ID"]==str(a.ENV_ID),"not admitted")
    wake = os.environ["GITHUB_EVENT_NAME"] == "workflow_dispatch"
    trigger = os.environ["COMPLETED_RUN"]
    if wake:
        require(os.environ["NUMA_SOURCE"] == sha, "detached wake")
        if not wait_wake(get,sha,trigger,a.deadline(commit)):
            return
    import transport
    catalog = json.loads(b"".join(promotion._read("catalog.json",4096)),object_pairs_hook=n.approval.unique)
    prior = dict(package=catalog["package"],signer_sha256=catalog["certificate"],
                 versionCode=str(catalog["code"]),versionName=catalog["version"],signed_sha256=catalog["sha256"])
    i = a.derive(commit,prior,catalog["generation"],transport.fetch(a.deadline(commit)))
    selection = plan(get,sha,int(os.environ["GITHUB_RUN_ID"]),i,
                     lambda intent,full:promotion.channel(get,intent,full),trigger)
    if not selection:
        return
    name,inputs = selection
    if wake:
        require(name == (a.PROMOTE if trigger else a.BUILD), "wake phase changed")
    require(get("/git/ref/heads/main")["object"]["sha"]==sha, "stale")
    url = n.pull.API+a.REPO+"/actions/workflows/"+name+"/dispatches"
    request = urllib.request.Request(url,data=a.canonical(dict(ref="main",inputs=inputs)),
        headers={"Authorization":"Bearer "+token,"X-GitHub-Api-Version":"2026-03-10",
                 "Content-Type":"application/json","User-Agent":"NumaCoordinator"})
    with n.pull.CLIENT.open(request,timeout=30) as resp:
        require(resp.status == 200, "ambiguous dispatch")
        rid = json.load(resp)["workflow_run_id"]
    require(type(rid) is int and rid>0,"missing run id")
    receipt = f'numa-dispatch-{rid}-{inputs["intent"]}'
    Path(os.environ["RUNNER_TEMP"],"numa-dispatch.txt").write_text(receipt+"\n")
    with open(os.environ["GITHUB_OUTPUT"],"a") as out:
        print("receipt="+receipt,file=out)
        if name == a.BUILD:
            print("build="+str(rid),file=out)


if __name__=="__main__":
    main()
