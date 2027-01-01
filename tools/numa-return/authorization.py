"""DEC-0083 / DEC-0084. Pure admission checks shared with custody. No permissions granted here."""
import base64
import hashlib
import json
import re
import time
import numa as n

ENV_ID = 32218457850
SCOPE = "DEC-0084"
OWNER = 64279184
BOT = 41898282
ENV = "numa-account-promotion"
PARENT = "release-reconcile.yml"
CHECKS = ("consistency.yml", "integrate.yml")
BUILD = "numa-account-unsigned.yml"
PROMOTE = "numa-account-promote.yml"
NEXT = "docs/distribution/numa-next.json"
REPO = "/repos/" + n.pull.SOURCE_REPO
MODE = "numa-delegated-build-v1"
ORIGIN = "https://abicruz.com.br/abi/urbe/current/"
DIRECT = "numa-direct-v1"
require = n.require


def canonical(obj):
    return json.dumps(obj, sort_keys=True, separators=(",", ":")).encode()


# DEC-0087. Exact canonical closure shared with custody.
# Never read a replacement pin from inputs, the environment or an artifact.
INTERRUPTION_PIN = "8479d88746fd2ecdd8d7ba28cc5cbc7643680413e43a903b2ce92d35df6fbc05"
OLD_SOURCE = "0232133225f2bc13f67f140fb18eaafb846ec36b"
OLD_INTENT = "edd727e2397e42bf3151a320a6f1a3b3424afdad1d1cc2378dd33631b30dd9cb"
OLD_CERTS = {"77928284ce52800df81d3b76cdca1c1520ec6ce20f36df1ad0c483f12075f2a5",
             "90c6d1ff75db26f2727d8335c2996ed357310303a9e47deba346b6b464d9d59c"}
# No runtime override. Both copies must pin the reviewed closure after consent and audit.
SECOND_PIN = "d23a304b0e36008ed765ee3072c26105242716b9a18072e8c0b8976c023abc20"
LAST_SOURCE = "ecbc8734f4779b3dce3d183a67fb2b1b4c8cb127"
LAST_INTENT = "208c96a381a0db1bac300e702598c3fc35d31c5fcb5e74173a22fb9e7e893fa9"
OLD_CERTS.update(("54a80a5dfc8da79b3a1aa80fc910fc16d4d58ce4b25fcd1baa59d52870c3cb8a",
                  "03689b956e7fcae585fb509da0a2083721cb75352640a4e68bc7f83c84090472"))
HALTED_RUNS = (52428737121, 52777367492)
HALTED_SOURCES = (OLD_SOURCE, LAST_SOURCE)
PREDECESSOR = dict(package=n.PACKAGE, signer_sha256=n.CERT, versionName="2.0.2",
                   versionCode="2000086",
                   signed_sha256="2fdc395eaf7a75a9b02d05f4d732912fe227737336d842b12b7d164aa044abfe")


def successor(prior):
    code = prior["versionCode"]
    require(code not in ("2000087", "2000088"), "interrupted code is not a published predecessor")
    if code != "2000086":
        return str(int(code)+1)
    require(prior == PREDECESSOR and isinstance(INTERRUPTION_PIN, str)
            and n.pull.HEX.fullmatch(INTERRUPTION_PIN), "interruption not admitted")
    require(isinstance(SECOND_PIN, str) and n.pull.HEX.fullmatch(SECOND_PIN)
            and SECOND_PIN != INTERRUPTION_PIN, "second closure not admitted")
    return "2000089"


def recovery_identity(i, transfer):
    if i["previous"]["versionCode"] != "2000086":
        return
    require(i["versionCode"] == successor(i["previous"]) and i["versionName"] == "2.0.3"
            and i["base"] not in HALTED_SOURCES and n.seal(i) not in (OLD_INTENT, LAST_INTENT)
            and OLD_CERTS.isdisjoint({transfer, i["return_cert_sha256"]}),
            "recovery identity or reused recipient")


def generation(i):
    # New intents only. Never rewrite historical receipts or interrupted requests.
    previous = i.get("previous_generation")
    require(type(previous) is int and 0 < previous < 2**63-1
            and (i["previous"]["versionCode"] != "2000086" or previous == 1),
            "invalid predecessor generation")
    return previous + 1


def intent(i, prior):
    require(set(i) == {"base","versionCode","versionName","previous","previous_generation","expires","assetlinks_sha256",
                       "transfer_certificate","return_cert_sha256","environment_id","notes","mode"}
            and i["mode"] == MODE and re.fullmatch("[0-9a-f]{40}",i["base"])
            and type(i["expires"]) is int and time.time() < i["expires"] <= time.time()+604800
            and type(i["environment_id"]) is int and i["environment_id"] == ENV_ID
            and isinstance(i["notes"],str) and 0 < len(i["notes"].strip()) <= 2000
            and n.pull.HEX.fullmatch(i["assetlinks_sha256"])
            and n.pull.HEX.fullmatch(i["return_cert_sha256"]), "invalid or expired intent")
    require(i["previous"] == prior and set(prior) == {"versionCode","versionName","package","signer_sha256","signed_sha256"}
            and prior["package"] == n.PACKAGE and prior["signer_sha256"] == n.CERT
            and n.pull.HEX.fullmatch(prior["signed_sha256"])
            and re.fullmatch("[1-9][0-9]{0,9}", prior["versionCode"])
            and i["versionCode"] == successor(prior)
            and int(i["versionCode"]) <= 2100000000 and n.version(i["versionName"]) > n.version(prior["versionName"]),
            "wrong predecessor")
    generation(i)
    cert = base64.b64decode(i["transfer_certificate"],validate=True)
    transfer = hashlib.sha256(cert).hexdigest()
    require(0 < len(cert) <= 4096 and len({transfer,i["return_cert_sha256"],n.CERT}) == 3, "certificate roles")
    recovery_identity(i, transfer)
    return transfer


def source(get, sha):
    require(re.fullmatch("[0-9a-f]{40}",sha) and get("/git/ref/heads/main")["object"]["sha"] == sha,
            "detached source")
    return _integrated_intent(get,sha)


def _integrated_intent(get, sha):
    r = get("/contents/"+NEXT+"?ref="+sha)
    require(r["type"]=="file" and r["path"]==NEXT and r["encoding"]=="base64" and 0 < r["size"] <= 16384,"intent")
    i = json.loads(base64.b64decode("".join(r["content"].split()),validate=True),object_pairs_hook=n.approval.unique)
    intent(i,i["previous"])
    commit = get("/git/commits/"+sha)
    require(commit["sha"] == sha and commit["parents"][0]["sha"] == i["base"]
            and ("Integration-Main: "+i["base"]) in commit["message"].splitlines(), "not an integrated intent")
    return i


def workflow(r, name, sha):
    require(r["head_sha"] == sha and r["repository"]["id"] == r["head_repository"]["id"] == n.pull.SOURCE_ID
            and r["head_branch"] == "main" and r["run_attempt"] == 1
            and r["path"] == ".github/workflows/"+name, "workflow mismatch")


def runs(api, name, sha):
    page = api(f"workflows/{name}/runs?head_sha={sha}&branch=main&per_page=100")
    require(page["total_count"] == len(page["workflow_runs"]) < 100,"ambiguous history")
    return page["workflow_runs"]


def checks(api, sha):
    for name in CHECKS:
        rows = runs(api,name,sha)
        require(rows and all(r["conclusion"] == "success" for r in rows), "checks incomplete")
        require(any(r["actor"]["id"] == BOT and r["event"]=="workflow_dispatch" for r in rows), "official checks")


def origin(api, parent, sha):
    # Only the pinned coordinator sets this title, from the GitHub event ID.
    # Resolve the upstream run again in both the receiver and custody.
    if parent["event"] == "schedule":
        return None
    require(parent["event"] == "workflow_run" and parent["actor"]["id"] ==
            parent["triggering_actor"]["id"] == BOT, "wrong coordinator event")
    match = re.fullmatch(r"Numa after ([1-9][0-9]{0,19})", parent["display_title"])
    require(match, "missing upstream ID")
    r = api("runs/"+match[1])
    name = r["path"].split("/")[-1]
    require(name in (*CHECKS, BUILD) and str(r["id"]) == match[1], "wrong upstream")
    workflow(r, name, sha)
    require(r["actor"]["id"] == r["triggering_actor"]["id"] == BOT
            and r["event"] == "workflow_dispatch"
            and (r["status"], r["conclusion"]) == ("completed", "success"), "untrusted completion")
    return r


def child(api, name, sha, i, completed):
    r, = runs(api,name,sha)
    workflow(r,name,sha)
    require(r["id"] not in HALTED_RUNS, "interrupted run")
    require(r["actor"]["id"] == r["triggering_actor"]["id"] == BOT and r["event"] == "workflow_dispatch"
            and (r["status"],r["conclusion"]) == (("completed","success") if completed else ("in_progress",None)),
            "wrong initiator or state")
    match = re.fullmatch(r"Numa ([1-9][0-9]*) ([0-9a-f]{64})",r["display_title"])
    require(match and match[2] == n.seal(i),"intent not bound")
    parent = api("runs/"+match[1])
    workflow(parent,PARENT,sha)
    require(str(parent["id"]) == match[1] and parent["conclusion"] == "success",
            "coordinator not verified")
    upstream = origin(api, parent, sha)
    if upstream:
        if name == BUILD:
            require(upstream["path"].split("/")[-1] in CHECKS, "wrong build trigger")
        else:
            require(name == PROMOTE and upstream["id"] == child(api, BUILD, sha, i, True)["id"],
                    "different triggering build")
    artifact, = api("runs/"+match[1]+"/artifacts")["artifacts"]
    require(artifact["name"] == f'numa-dispatch-{r["id"]}-{n.seal(i)}' and artifact["expired"] is False,
            "dispatch receipt missing")
    return r


def build(api,sha,i,prior):
    transfer = intent(i,prior)
    r = child(api,BUILD,sha,i,True)
    rows = api(f'runs/{r["id"]}/artifacts')
    require(rows["total_count"] == len(rows["artifacts"]) == 2 and all(not a["expired"] for a in rows["artifacts"]),
            "missing build proof")
    a, = [a for a in rows["artifacts"] if a["name"] == "numa-account-transfer-"+sha+"-1"]
    receipt, = [b["name"] for b in rows["artifacts"] if b["name"].startswith("numa-hashes-")]
    match = re.fullmatch("numa-hashes-([a-f0-9]{64})-([a-f0-9]{64})",receipt)
    require(match and re.fullmatch("sha256:[a-f0-9]{64}",a["digest"]) and 0<a["size_in_bytes"]<=n.pull.LIMIT,"bad build")
    if prior == PREDECESSOR:
        require(sha not in HALTED_SOURCES and r["id"] not in (52351165837, 52694398938)
                and a["id"] not in (18074265926, 18216089410)
                and a["digest"][7:] != "e0332b751b5ae68d25fd40bb807fea599076ce118a8ed7aba122823ee3d51f2b"
                and match[1] != "359afe690952c8582cf56aa4cb3f6098cf058877538d5f507fa89cab7ce405d3"
                and match[2] != "f9ce88ae683b61916164ec5773234c85317b6d5782a77daac625709baebce415"
                and a["digest"][7:] != "ce8190be12c4de260a707d94a66b4fed3b07c7b321b6a077552e60cf43aff7e6"
                and match[1] != "68778a514f3e9f0cb159cf6538fc509f75b5026bd2176211a33ba83fe301de5f"
                and match[2] != "d21439c7b08f269d7af0cb218bcbfa10e0bda6d3d9b6616ecf0d0ac516488d4f",
                "interrupted build")
    return dict(source=sha, package=n.PACKAGE, signer_sha256=n.CERT, versionName=i["versionName"],
                versionCode=i["versionCode"], identityProfileSha256=n.IDENTITY, syncProfileSha256=n.SYNC,
                run_id=r["id"],attempt=1,artifact_id=a["id"],zip_sha256=a["digest"][7:],
                apk_sha256=match[1],envelope_sha256=match[2],transfer_cert_sha256=transfer,
                return_cert_sha256=i["return_cert_sha256"])


# One recovery of the existing private artifact. Its build and recipient have distinct
# authenticated revisions. All pins are constants of the reviewed kit, never inputs.
RESUME_SOURCE = "b0c5f3ab43c790a32eee0708cb74309986cca80b"
RESUME_DIGEST = "6360bca70228368ffe089c0dab99b056f6e421091308ab5eb7768e83683fd4c8"
RESUME_SIZE = 49666874
RESUME_RECEIPT = "90820245b2431112fd4c5be7a2e1981cd4ff6a2c50dbadeeadc2bb6dcff3b792"
RESUME_FAILED = 53172801344
RESUME_INTENT = "133d10419318cdc5252e836b3aa52d804f0fae09843716fac6fefc0282740516"
RESUME_FIELDS = "da778ccb0476b7563dfbb132b87bb5d8eba4c24d8313cac2fda6eaa1491d44e1"
RESUME_FILES = frozenset((
    ".github/workflows/numa-account-promote.yml",
    ".github/workflows/release-reconcile.yml",
    "tools/numa-return/authorization.py",
    "tools/numa-return/dispatch.py",
    "tools/numa-return/single.py",
    "tools/numa-return/test_return89.py",
    "tools/numa-return/test_resume_dispatch.py",
    "docs/governance/handoffs/HO-20270101-urbe-retorno-2000089.json",
))


def _resume_checks(api,sha):
    for name in CHECKS:
        rows = runs(api,name,sha)
        require(rows and all((r["status"],r["conclusion"]) == ("completed","success")
                             for r in rows), "incomplete recovery checks")
        official = [r for r in rows if r["event"] == "workflow_dispatch" and r["actor"]["id"] == BOT]
        require(official, "missing official check")
        for row in official:
            workflow(row,name,sha)
            require(row["triggering_actor"]["id"] == BOT, "untrusted check")


def _failed_review(api):
    row, = runs(api,PROMOTE,RESUME_SOURCE)
    workflow(row,PROMOTE,RESUME_SOURCE)
    require(row["id"] == RESUME_FAILED and row["event"] == "workflow_dispatch"
            and row["actor"]["id"] == row["triggering_actor"]["id"] == BOT
            and row["display_title"] == "Numa 53172773460 "+RESUME_INTENT
            and (row["status"],row["conclusion"]) == ("completed","failure"),
            "different interrupted review")
    prefix = "runs/"+str(RESUME_FAILED)
    page = api(prefix+"/attempts/1/jobs")
    review, publish = page["jobs"]
    require(page["total_count"] == 2 and review["name"] == "review"
            and (review["status"],review["conclusion"]) == ("completed","failure")
            and [s["name"] for s in review["steps"] if s["conclusion"] == "failure"] ==
                ["Receive and verify signed bytes in this job"]
            and publish["name"].startswith("Publish ")
            and (publish["status"],publish["conclusion"]) == ("completed","skipped")
            and api(prefix+"/approvals") == [], "original review not closed before approval")
    page = api(prefix+"/artifacts")
    ticket, = page["artifacts"]
    # Identify the old ticket only. Never download it, enrol it, or reuse its recipient.
    require(page["total_count"] == 1 and ticket["id"] == 18414323725
            and ticket["name"] == f"numa-review-{RESUME_FAILED}-1"
            and ticket["digest"] == "sha256:5fbbe08ca17a8696de9efa3d51e91d85f32d54e37c12e4752850b96d02546339",
            "wrong original review ticket")


def resume(get,sha):
    """Validate the original build and one direct, delivery-only integration on main."""
    require(re.fullmatch("[0-9a-f]{40}",sha) and sha != RESUME_SOURCE
            and get("/git/ref/heads/main")["object"]["sha"] == sha, "not the recovery head")
    commit = get("/commits/"+sha)
    first, second = commit["parents"]
    lines = commit["commit"]["message"].splitlines()
    require(commit["sha"] == sha and first["sha"] == RESUME_SOURCE
            and re.fullmatch("[0-9a-f]{40}",second["sha"]) and second["sha"] != RESUME_SOURCE
            and [s for s in lines if s.startswith("Integration-Main:")] == ["Integration-Main: "+RESUME_SOURCE]
            and [s for s in lines if s.startswith("Integration-PR-Head:")] == ["Integration-PR-Head: "+second["sha"]],
            "not the reviewed integration")
    # The permitted scope fits strictly within the first REST page. No change to
    # the intent, application, unsigned workflow, profiles or static verifiers.
    files = commit["files"]
    require(0 < len(files) < 30 and len(files) == len(RESUME_FILES)
            and {f["filename"] for f in files} == RESUME_FILES
            and all(f["status"] in ("added","modified") and "previous_filename" not in f for f in files),
            "unexpected recovery changes")
    i = _integrated_intent(get,RESUME_SOURCE)
    require(n.seal(i) == RESUME_INTENT and i["previous"] == PREDECESSOR
            and i["versionCode"] == "2000089" and generation(i) == 2
            and n.pull.HEX.fullmatch(RESUME_RECEIPT) and n.pull.HEX.fullmatch(RESUME_DIGEST),
            "different recovery intent")
    api = lambda path:get("/actions/"+path)
    _resume_checks(api,RESUME_SOURCE)
    _resume_checks(api,sha)
    fields = build(api,RESUME_SOURCE,i,PREDECESSOR)
    require(fields["run_id"] == 53112145076 and n.seal(fields) == RESUME_FIELDS,
            "different recovery build")
    _failed_review(api)
    require(get("/git/ref/heads/main")["object"]["sha"] == sha and i["expires"] > time.time(),
            "superseded or expired recovery")
    return i,fields


def resume_child(api,sha,i,completed):
    """One original bot receiver, tied to a successful owner wake, never a deployment approval."""
    require(re.fullmatch("[0-9a-f]{40}",sha) and sha != RESUME_SOURCE
            and n.seal(i) == RESUME_INTENT and i["expires"] > time.time(), "wrong recovery context")
    require(not runs(api,BUILD,sha), "new build during recovery")
    row, = runs(api,PROMOTE,sha)
    workflow(row,PROMOTE,sha)
    require(row["id"] not in (*HALTED_RUNS,RESUME_FAILED) and row["event"] == "workflow_dispatch"
            and row["actor"]["id"] == row["triggering_actor"]["id"] == BOT
            and (row["status"],row["conclusion"]) == (("completed","success") if completed else ("in_progress",None)),
            "wrong recovery receiver")
    match = re.fullmatch(r"Numa ([1-9][0-9]{0,19}) "+RESUME_INTENT,row["display_title"])
    require(match, "unbound recovery run")
    parent = api("runs/"+match[1])
    workflow(parent,PARENT,sha)
    require(str(parent["id"]) == match[1] and parent["id"] != row["id"]
            and parent["event"] == "workflow_dispatch"
            and parent["actor"]["id"] == parent["triggering_actor"]["id"] == OWNER
            and parent["display_title"] == f"Numa resume {RESUME_FAILED} {sha}"
            and (parent["status"],parent["conclusion"]) == ("completed","success"),
            "wrong recovery coordinator")
    page = api("runs/"+match[1]+"/artifacts")
    receipt, = page["artifacts"]
    require(page["total_count"] == 1 and receipt["expired"] is False
            and receipt["name"] == f'numa-dispatch-{row["id"]}-{RESUME_INTENT}',
            "recovery receipt missing")
    return row


def environment(get, i):
    env = get("/environments/"+ENV)
    rule, = [r for r in env["protection_rules"] if r["type"]=="required_reviewers"]
    require(env["id"]==i["environment_id"]==ENV_ID and env["name"]==ENV and env["can_admins_bypass"] is False
            and env["deployment_branch_policy"]=={"protected_branches":False,"custom_branch_policies":True}
            and rule["prevent_self_review"] is True
            and [(v["type"],v["reviewer"]["id"]) for v in rule["reviewers"]]==[("User",OWNER)],
            "unprotected environment")


def owner(api, run, i):
    review, = api(f'runs/{run}/approvals')
    env, = review["environments"]
    require(review["state"] == "approved" and review["user"]["id"] == OWNER
            and env["id"] == i["environment_id"] == ENV_ID and env["name"] == ENV, "missing owner approval")


def artifact(fields, previous, signed, payload):
    require(n.pull.HEX.fullmatch(signed) and n.pull.HEX.fullmatch(payload)
            and signed not in (fields["apk_sha256"], previous["signed_sha256"]), "invalid signed artifact")
    return dict(source=fields["source"], previous_sha256=previous["signed_sha256"],
                build=n.seal(fields), signed_sha256=signed, payload_sha256=payload,
                validation_scope=SCOPE, device_saf_sync="pending")


def policy(i, fields, rid, report=None):
    out = dict(validation_scope=SCOPE,app="numa",mode="numa-test-v1",allow_publication=False,versionCode=i["versionCode"],
               origin=ORIGIN,generation=generation(i),previous_generation=i["previous_generation"],
               versionName=i["versionName"],source=fields["source"],previous_sha256=n.seal(i["previous"]),
               run=rid,intent=n.seal(i),expires=i["expires"],build=n.seal(fields),environment_id=i["environment_id"])
    if report is not None:
        evidence = report["evidence"]
        require(set(report) == {"evidence","receipt_sha256","validation","signed_size"} and report["validation"] == n.seal(out)
                and type(report["signed_size"]) is int and 0 < report["signed_size"] <= 128*1024*1024
                and n.pull.HEX.fullmatch(report["receipt_sha256"])
                and evidence == artifact(fields, i["previous"], evidence["signed_sha256"],
                                         evidence["payload_sha256"]), "bad validation receipt")
        out.update(allow_publication=True,mode=DIRECT,notes=i["notes"],signed_size=report["signed_size"],
                   signed_sha256=evidence["signed_sha256"],receipt_sha256=report["receipt_sha256"],
                   evidence_sha256=n.seal(evidence))
    return out
