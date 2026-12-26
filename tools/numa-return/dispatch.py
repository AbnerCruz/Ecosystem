"""Scheduled coordinator. No publishing token or signing credentials."""
import json
import os
from pathlib import Path
import sys
import urllib.request
sys.path.insert(0, str(Path(__file__).resolve().parent))
import authorization as a
from authorization import n,require


def plan(get,sha,run,admission):
    api = lambda p: get("/actions/"+p)
    parent = api("runs/"+str(run))
    a.workflow(parent,a.PARENT,sha)
    require(parent["event"] == "schedule" and parent["status"]=="in_progress" and parent["id"]==run,"parent")
    i = a.source(get,sha)
    require(admission == n.seal(i), "intent not admitted")
    a.environment(get,i)
    a.checks(api,sha)
    inputs = {"coordinator":str(run),"intent":admission}
    if a.runs(api,a.PROMOTE,sha):
        return None
    if not a.runs(api,a.BUILD,sha):
        return a.BUILD, dict(inputs,source_sha=sha,identity_sha256=n.IDENTITY,sync_sha256=n.SYNC,
                             transfer_certificate_der_b64=i["transfer_certificate"],
                             transfer_certificate_sha256=a.intent(i,i["previous"]),
                             version_name=i["versionName"],version_code=i["versionCode"])
    a.build(api,sha,i,i["previous"])
    return a.PROMOTE,dict(inputs,main_sha=sha)


def main():
    token = os.environ.pop("GH_TOKEN")
    sha = os.environ["GITHUB_SHA"]
    get = lambda p: n.pull.api(a.REPO+p,token)
    i = json.loads(Path("../../docs/distribution/numa-next.json").read_bytes(),object_pairs_hook=n.approval.unique)
    if i["base"] != get("/git/commits/"+sha)["parents"][0]["sha"] or i["expires"] <= n.time.time():
        return
    require(os.environ["DEFINITION"] == n.sign.digest(Path("../../.github/workflows/"+a.PROMOTE))
            and os.environ["ENVIRONMENT_ID"]==str(i["environment_id"]),"not admitted")
    selection = plan(get,sha,int(os.environ["GITHUB_RUN_ID"]),n.seal(i))
    if not selection:
        return
    name,inputs = selection
    require(get("/git/ref/heads/main")["object"]["sha"]==sha, "stale")
    url = n.pull.API+a.REPO+"/actions/workflows/"+name+"/dispatches"
    request = urllib.request.Request(url,data=a.canonical(dict(ref="main",inputs=inputs)),
        headers={"Authorization":"Bearer "+token,"X-GitHub-Api-Version":"2026-03-10",
                 "Content-Type":"application/json","User-Agent":"NumaCoordinator"})
    with n.pull.CLIENT.open(request,timeout=30) as resp:
        require(resp.status == 200, "ambiguous dispatch")
        rid = json.load(resp)["workflow_run_id"]
    require(type(rid) is int and rid>0,"missing run id")
    name = f'numa-dispatch-{rid}-{inputs["intent"]}'
    Path(os.environ["RUNNER_TEMP"],"numa-dispatch.txt").write_text(name+"\n")
    with open(os.environ["GITHUB_OUTPUT"],"a") as out:
        print("receipt="+name,file=out)


if __name__=="__main__":
    main()
