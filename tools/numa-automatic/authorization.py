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
PROMOTE = "numa-account-attest.yml"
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


def integration(get,sha):
    require(re.fullmatch("[0-9a-f]{40}",sha) and get("/git/ref/heads/main")["object"]["sha"] == sha,
            "detached source")
    commit = get("/git/commits/"+sha)
    require(commit["sha"]==sha,"wrong revision")
    return commit


def deadline(commit):
    from datetime import datetime, timezone
    stamp = datetime.strptime(commit["committer"]["date"],"%Y-%m-%dT%H:%M:%SZ").replace(tzinfo=timezone.utc)
    issued=int(stamp.timestamp())
    require(issued <= time.time()+60, "future integration")
    return issued+6*3600


def derive(commit,prior,generation_number,offer):
    parents=commit["parents"]
    lines=commit["message"].splitlines()
    require(len(parents)==2 and parents[0]["sha"]!=parents[1]["sha"]
            and re.fullmatch("[a-f0-9]{40}",parents[1]["sha"])
            and re.match(r"Integrar PR #[1-9][0-9]*: ",lines[0])
            and [s for s in lines if s.startswith("Integration-Main:")] == ["Integration-Main: "+parents[0]["sha"]]
            and [s for s in lines if s.startswith("Integration-PR-Head:")] == ["Integration-PR-Head: "+parents[1]["sha"]],
            "missing integrated product revision")
    require(set(offer)=={"transfer_certificate","return_cert_sha256"}, "unexpected offer")
    major,minor,patch=n.version(prior["versionName"])
    i=dict(mode=MODE,base=parents[0]["sha"],previous=prior,previous_generation=generation_number,
           versionCode=successor(prior),versionName=f"{major}.{minor}.{patch+1}",environment_id=ENV_ID,
           assetlinks_sha256="741bbb5525dbd84e553ec371c2cc5cbc4eee1b557afef1335d28e8997b05dc44",
           notes="Atualização do Numa Conta Abi.",expires=deadline(commit),**offer)
    transfer=intent(i,prior)
    require({transfer,i["return_cert_sha256"]}.isdisjoint(OLD_CERTS | {
        "3d35945dd54b65bcac36c206332d2b49f0e63a64866d155e2817e0d3975c8805",
        "253ad0f0dabf2e7d57c61a9b1ef1bb22935be65d82f89eb66c8b71b996112724"}),"reused transport")
    lineage(i)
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
        official = [r for r in rows if r["event"] == "workflow_dispatch" and r["actor"]["id"] == BOT]
        require(official, "official checks")
        for row in official:
            workflow(row,name,sha)
            require(row["status"] == "completed" and row["triggering_actor"]["id"] == BOT,
                    "untrusted check completion")


def origin(api, parent, sha):
    # Only the pinned coordinator sets this title, from the GitHub event ID.
    # Resolve the upstream run again in both the receiver and custody.
    if parent["event"] == "schedule":
        return None
    wake = parent["event"] == "workflow_dispatch"
    actor = parent["actor"]["id"]
    require(actor == parent["triggering_actor"]["id"], "coordinator rerun")
    if wake:
        require(actor == BOT, "untrusted wake")
        prefix = "Numa wake "+sha+" "
        if parent["display_title"] == prefix+"checks":
            require(actor == BOT, "integration wake requires bot")
            return None
        match = re.fullmatch(prefix+r"([1-9][0-9]{0,19})", parent["display_title"])
    else:
        require(parent["event"] == "workflow_run" and actor == BOT, "wrong coordinator event")
        match = re.fullmatch(r"Numa after ([1-9][0-9]{0,19})", parent["display_title"])
    require(match, "missing upstream ID")
    r = api("runs/"+match[1])
    name = r["path"].split("/")[-1]
    require(name in ((BUILD,) if wake else (*CHECKS, BUILD)) and str(r["id"]) == match[1], "wrong upstream")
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
    if parent["event"] == "workflow_dispatch" and not upstream:
        require(name == BUILD, "checks wake cannot promote")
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

# The first automatic decision must extend the actual, owner-approved GET.
# All other predecessors are also reconstructed locally from the chained journal.
ANCHOR = dict(package=n.PACKAGE, signer_sha256=n.CERT, versionCode="2000089",
              versionName="2.0.3", signed_sha256="6360bca70228368ffe089c0dab99b056f6e421091308ab5eb7768e83683fd4c8")


def autonomous(i):
    code=i["versionCode"]
    require(type(code) is str and re.fullmatch("[1-9][0-9]{0,9}",code), "invalid version code")
    return int(code)>=2000090


def lineage(i):
    prior=i["previous"]
    code=int(i["versionCode"])
    require(autonomous(i) and i["versionCode"]==successor(prior)
            and generation(i)==code-2000087 and prior["package"]==n.PACKAGE
            and prior["signer_sha256"]==n.CERT
            and ((code==2000090 and prior==ANCHOR) or
                 (code>2000090 and n.version(prior["versionName"])>(2,0,3)
                  and prior["signed_sha256"]!=ANCHOR["signed_sha256"])),
            "unconfirmed automatic lineage")


def automatic(api,run,i,sha,signed_sha256,complete):
    """An attestation is evidence, never a GitHub environment approval."""
    lineage(i)
    intent(i,i["previous"])
    require(type(complete) is bool and type(run) is int and run>0
            and n.pull.HEX.fullmatch(signed_sha256) and signed_sha256!="0"*64
            and signed_sha256!=i["previous"]["signed_sha256"],"invalid automatic evidence")
    r=api("runs/"+str(run))
    workflow(r,PROMOTE,sha)
    status=("completed","success") if complete else ("in_progress",None)
    require(r["id"]==run and r["actor"]["id"]==r["triggering_actor"]["id"]==BOT
            and r["event"]=="workflow_dispatch" and (r["status"],r["conclusion"])==status
            and re.fullmatch("Numa [1-9][0-9]* "+n.seal(i),r["display_title"])
            and api(f"runs/{run}/approvals")==[], "unexpected approval or actor")
    page=api(f"runs/{run}/attempts/1/jobs")
    jobs=page["jobs"]
    require(page["total_count"]==len(jobs)==2
            and all(j["run_id"]==run and j["head_sha"]==sha for j in jobs)
            and len({j["id"] for j in jobs})==2
            and [(j["name"],j["status"],j["conclusion"]) for j in jobs]==[
                ("review","completed","success"),("Publish "+signed_sha256,*status)],
            "missing independent attestation")


# Account-channel source admission. The actual no-ff merge includes changes made by
# the integrator (notably beta numbers), so a PR's file list is not its final tree.


def _product_check(condition):
    if not condition:
        raise ValueError("unverified Numa product integration")


def _product_files(get, sha):
    # The caller limits each response to 4 MiB. Each page is requested once.
    # GitHub caps this endpoint at 3,000 files; never certify a truncated diff.
    names = set()
    for page in range(1, 31):
        data = get(f"/commits/{sha}?per_page=100&page={page}")
        _product_check(data["sha"] == sha)
        if page == 1:
            first = data
        files = data["files"]
        _product_check(type(files) is list and len(files) <= 100)
        for row in files:
            status = row["status"]
            _product_check(status in {"added", "removed", "modified", "renamed", "changed", "copied"})
            for name in (("filename", "previous_filename") if status == "renamed" else ("filename",)):
                path = row[name]
                _product_check(type(path) is str and path and not any(ord(c) < 32 for c in path)
                               and not {"", ".", ".."}.intersection(path.split("/")))
                names.add(path)
        if len(files) < 100:
            return first, names
    raise ValueError("Numa product diff exceeds verifiable limit")


def _product_android(get, path, sha):
    doc = get("/contents/"+path+"?ref="+sha)
    _product_check(doc["type"] == "file" and doc["path"] == path and doc["encoding"] == "base64"
                   and type(doc["size"]) is int and 0 < doc["size"] <= 256*1024)
    xml = base64.b64decode("".join(doc["content"].split()), validate=True)
    _product_check(len(xml) == doc["size"])
    # Ignore only the two numeric beta declarations rewritten by lifecycle.prepare.
    for tag, pattern in ((b"UrbeBetaVersion", rb"[0-9]+[.][0-9]+[.][0-9]+-beta[.][0-9]+"),
                         (b"UrbeBetaVersionCode", rb"[0-9]+")):
        expr = b"<"+tag+b">"+pattern+b"</"+tag+b">"
        xml, count = re.subn(expr, b"<"+tag+b"/>", xml)
        _product_check(count == 1)
    return xml


def _product_input(path):
    src = "apps/urbe/csharp/"
    if path.startswith("apps/urbe/tutorial/"):
        return True
    if path in (src+"Directory.Build.props", src+"Directory.Build.targets", src+"Directory.Packages.props"):
        return True
    if re.fullmatch(r"apps/urbe/csharp/adapters/Numa[A-Za-z0-9.]+[.]cs", path):
        return True
    return (path.startswith(tuple(src+"src/Urbe."+name+"/" for name in
                                  ("Android", "Client", "Core", "Readers.Assets")))
            and not path.lower().endswith((".md", ".rst"))
            and not {"docs", "test", "tests", "samples", ".github"}.intersection(path.lower().split("/")))


def eligible(get, sha, commit):
    """True only for an official, merged owner PR changing the deployed Android product.

    get uses repository-relative read-only endpoints. No supplied URL, branch name,
    title, patch, environment or PR text is executed or used for request routing.
    """
    _product_check(re.fullmatch(r"[0-9a-f]{40}", sha) and commit["sha"] == sha)
    data, names = _product_files(get, sha)
    project = "apps/urbe/csharp/src/Urbe.Android/Urbe.Android.csproj"
    if not any(_product_input(p) for p in names - {project}):
        if project not in names:
            return False
        parent = commit["parents"][0]["sha"]
        _product_check(re.fullmatch(r"[0-9a-f]{40}", parent))
        if _product_android(get, project, parent) == _product_android(get, project, sha):
            return False
    controls = (".github/", "tools/", "tests/P11Numa/", "tests/consistency/",
                "docs/distribution/", "docs/architecture/numa-account-candidate/",
                "platform/eco-sync/tools/", "apps/urbe/tools/", "apps/urbe/.github/")
    _product_check(not any(p.startswith(controls) or p in {".gitattributes", ".gitmodules",
                       "docs/governance/integration-policy.json"} for p in names))
    parents = [p["sha"] for p in commit["parents"]]
    _product_check(len(parents) == 2 and len({sha, *parents}) == 3
                   and all(re.fullmatch(r"[0-9a-f]{40}", p) for p in parents)
                   and [p["sha"] for p in data["parents"]] == parents
                   and data["author"]["id"] == data["committer"]["id"] == 41898282)
    base, head = parents
    lines = commit["message"].splitlines()
    title = re.fullmatch(r"Integrar PR #([1-9][0-9]{0,9}): .+", lines[0]) if lines else None
    _product_check(title and [s for s in lines if s.startswith("Integration-Main:")] == ["Integration-Main: "+base]
                   and [s for s in lines if s.startswith("Integration-PR-Head:")] == ["Integration-PR-Head: "+head])
    number = int(title[1])
    pr = get(f"/pulls/{number}")
    # The PR head is the SECOND parent, not the combined revision. Indirect
    # closure from a git push may report the head as its merge commit.
    _product_check(pr["number"] == number and pr["user"]["id"] == 64279184
                   and pr["state"] == "closed" and pr["merged"] is True and pr["draft"] is False
                   and pr["head"]["repo"]["id"] == pr["base"]["repo"]["id"] == 1398477796
                   and pr["base"]["ref"] == "main" and pr["head"]["sha"] == head
                   and pr["merge_commit_sha"] in (sha, head))
    return True
