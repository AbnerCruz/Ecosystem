import io,json,os,tempfile
"""DEC-0083/0084 contract. Synthetic metadata only. No APK, token, network or publication."""
import time
import unittest
from unittest.mock import patch
import base64
import sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"numa-return"))
sys.path.insert(0,str(Path(__file__).resolve().parent))
import dispatch
import transport
import single
from single import a,n


class Flow(unittest.TestCase):
    def setUp(self):
        self.sha="1"*40
        self.previous=dict(a.ANCHOR)
        self.catalog=dict(product="urbe",code=2000089,version="2.0.3",generation=2,
                          sha256=self.previous["signed_sha256"],package=n.PACKAGE,certificate=n.CERT,size=49666874)
        self.commit=dict(sha=self.sha,parents=[dict(sha="2"*40),dict(sha="3"*40)],
            committer=dict(date=time.strftime("%Y-%m-%dT%H:%M:%SZ",time.gmtime())),
            message="Integrar PR #1: Integrar Numa\nIntegration-Main: "+"2"*40+"\nIntegration-PR-Head: "+"3"*40)
        self.offer=dict(transfer_certificate="YWJj",return_cert_sha256="c"*64)
        self.i=a.derive(self.commit,self.previous,2,self.offer)
        self.digest=n.seal(self.i)
        self.env=dict(GITHUB_SHA=self.sha,GITHUB_RUN_ID="8",GITHUB_RUN_ATTEMPT="1",COORDINATOR="7",
                      EXPECTED_MAIN=self.sha,INTENT=self.digest,ENVIRONMENT_ID=str(a.ENV_ID),GITHUB_ACTOR_ID=str(a.BOT))
        self.protection=dict(type="required_reviewers",prevent_self_review=True,
                             reviewers=[dict(type="User",reviewer=dict(id=a.OWNER))])
        self.review=dict(state="approved",user=dict(id=a.OWNER),environments=[dict(name=a.ENV,id=a.ENV_ID)])
        self.api={"/git/ref/heads/main":{"object":{"sha":self.sha}},
            "/git/commits/"+self.sha:self.commit,
            "/commits/"+self.sha+"?per_page=100&page=1":dict(sha=self.sha,author=dict(id=a.BOT),committer=dict(id=a.BOT),
                parents=self.commit["parents"],files=[dict(status="modified",filename="apps/urbe/csharp/src/Urbe.Core/Test.cs")]),
            "/pulls/1":dict(number=1,state="closed",merged=True,user=dict(id=a.OWNER),draft=False,
                head=dict(repo=dict(id=n.pull.SOURCE_ID),sha="3"*40),base=dict(ref="main",repo=dict(id=n.pull.SOURCE_ID)),
                merge_commit_sha=self.sha),
            "/environments/"+a.ENV:dict(id=a.ENV_ID,name=a.ENV,can_admins_bypass=False,
                 deployment_branch_policy=dict(protected_branches=False,custom_branch_policies=True),
                 protection_rules=[self.protection]),"/actions/runs/8/approvals":[]}
        self.env["PROPOSAL"]=a.canonical(self.i).decode()
        self.jobs=[dict(id=171,run_id=8,head_sha=self.sha,name="review",status="completed",conclusion="success"),
                   dict(id=172,run_id=8,head_sha=self.sha,name="Publish "+"8"*64,status="in_progress",conclusion=None)]
        self.api["/actions/runs/8/attempts/1/jobs"]=dict(total_count=2,jobs=self.jobs)
        self.rows={}
        repo=dict(id=n.pull.SOURCE_ID)
        for rid,name in [(5,a.PARENT),(6,a.BUILD),(7,a.PARENT),(8,a.PROMOTE),(9,"consistency.yml"),(10,"integrate.yml")]:
            parent=name==a.PARENT
            row=dict(id=rid,head_sha=self.sha,path=".github/workflows/"+name,head_branch="main",
                run_attempt=1,repository=repo,head_repository=repo,event="schedule" if parent else "workflow_dispatch",
                actor=dict(id=a.BOT),triggering_actor=dict(id=a.BOT),status="completed" if rid!=8 else "in_progress",
                conclusion="success" if rid!=8 else None,display_title=f"Numa {rid-1} {self.digest}")
            self.api["/actions/runs/"+str(rid)]=row
            if parent:
                self.api[f"/actions/runs/{rid}/artifacts"]=dict(artifacts=[
                    dict(name=f"numa-dispatch-{rid+1}-{self.digest}",expired=False)])
            else:
                self.rows[name]=row
        self.api["/actions/runs/6/artifacts"]=dict(total_count=2,artifacts=[
            dict(name="numa-account-transfer-"+self.sha+"-1",id=44,digest="sha256:"+"a"*64,expired=False,size_in_bytes=32),
            dict(name="numa-hashes-"+"e"*64+"-"+"f"*64,expired=False)])

    def get(self,path):
        if path.startswith("/actions/workflows/"):
            name=path.split("/")[3]
            rows=[self.rows[name]] if name in self.rows else []
            return dict(total_count=len(rows),workflow_runs=rows)
        return self.api[path]

    def admit(self,report=None):
        with patch.object(n.pull,"api",lambda path,t:self.get(path.removeprefix(a.REPO))), \
             patch.object(single.promotion,"channel",return_value=True):
            return single.admitted(self.env,None,report)

class Chain(unittest.TestCase):
    def setUp(self):
        self.f = f = Flow()
        f.setUp()
        self.build = f.rows.pop(a.BUILD)
        self.promote = f.rows.pop(a.PROMOTE)
        self.calls = []
        self.tag = n.PREFIX+f.i["versionName"]
        self.releases = [dict(tag_name=n.PREFIX+"2.0.2", draft=False,
                              assets=[dict(digest="sha256:"+f.previous["signed_sha256"])])]
        self.refs = []

    def response(self, request, timeout):
        path = request.full_url.removeprefix(n.pull.API+a.REPO)
        if request.get_method() == "POST":
            body = json.loads(request.data)
            self.assertEqual(body["ref"],"main")
            self.assertEqual(body["inputs"]["intent"],self.f.digest)
            if path.endswith(a.PROMOTE+"/dispatches"):
                self.assertEqual(json.loads(body["inputs"]["proposal"]),self.f.i)
            self.calls.append(path)
            rid = int(body["inputs"]["coordinator"])+1
            value = {"workflow_run_id":rid}
        elif path == "/releases?per_page=100&page=1":
            value = self.releases
        elif path == "/git/matching-refs/tags/"+n.PREFIX:
            value = self.refs
        else:
            value = self.f.get(path)
        resp = io.BytesIO(a.canonical(value))
        resp.status = 200
        return resp

    def run_once(self, parent, origin, event_id=None, wake=False):
        f = self.f
        row = f.api["/actions/runs/"+str(parent)]
        row.update(status="in_progress",conclusion=None,event="workflow_run" if origin else "schedule",
                   display_title=f"Numa after {origin}" if origin else "release-reconcile")
        if wake:
            row.update(event="workflow_dispatch",display_title=f"Numa wake {f.sha} {origin or 'checks'}")
        with tempfile.TemporaryDirectory() as tmp:
            out = Path(tmp,"output")
            env = dict(GH_TOKEN="fixture", GITHUB_SHA=f.sha, GITHUB_RUN_ID=str(parent),
                       GITHUB_EVENT_NAME=row["event"], NUMA_SOURCE=f.sha if wake else "",
                       COMPLETED_RUN=str(origin or "") if event_id is None else event_id,
                       DEFINITION="fixture", ENVIRONMENT_ID=str(a.ENV_ID), RUNNER_TEMP=tmp, GITHUB_OUTPUT=str(out))
            with patch.dict(os.environ,env), patch.object(n.pull.CLIENT,"open",self.response), \
                    patch.object(n.sign,"digest",return_value="fixture"), \
                    patch.object(dispatch.promotion,"predecessor"), \
                    patch.object(dispatch.promotion,"_read",return_value=[a.canonical(f.catalog)]), \
                    patch.object(transport,"fetch",return_value=f.offer):
                dispatch.main()
            if out.exists():
                receipt = f.api[f"/actions/runs/{parent}/artifacts"]["artifacts"][0]["name"]+"\n"
                follow = f"build={parent+1}\n" if self.calls[-1].endswith(a.BUILD+"/dispatches") else ""
                self.assertEqual(out.read_text(),"receipt="+receipt+follow)
                self.assertEqual(Path(tmp,"numa-dispatch.txt").read_text(),receipt)
            row.update(status="completed",conclusion="success")

    def test_lost_notifications_and_late_duplicates(self):
        self.run_once(5,None,wake=True)
        self.f.rows[a.BUILD] = self.build
        self.run_once(7,6,wake=True)
        self.f.rows[a.PROMOTE] = self.promote
        self.assertFalse(self.f.admit()[2]["allow_publication"])
        for origin,wake in ((6,True),(None,False),(6,False)):
            with patch.dict(self.f.api["/actions/runs/7"]):
                self.run_once(7,origin,wake=wake)
        self.assertEqual(self.calls,["/actions/workflows/"+w+"/dispatches" for w in (a.BUILD,a.PROMOTE)])

    def test_immediate_chain_and_recovery_do_not_duplicate(self):
        f = self.f
        with patch.dict(f.rows[a.CHECKS[1]],status="in_progress",conclusion=None):
            self.run_once(5,9)
        self.assertFalse(self.calls)
        self.run_once(5,10)
        f.rows[a.BUILD] = self.build
        self.run_once(7,9)  # late check, never a promotion trigger
        with patch.dict(self.build,status="in_progress",conclusion=None):
            self.run_once(7,None)
        self.run_once(7,6)
        f.rows[a.PROMOTE] = self.promote
        _,fields,read = f.admit()
        self.assertFalse(read["allow_publication"])
        proof = dict(signed_size=123,receipt_sha256="7"*64,validation=n.seal(read),
                     evidence=a.artifact(fields,f.previous,"8"*64,"a"*64))
        self.assertTrue(f.admit(proof)[2]["allow_publication"])
        with patch.dict(f.api,{"/actions/runs/8/approvals":[f.review]}), self.assertRaises(ValueError):
            f.admit(proof)
        for item,change in [(f.jobs[0],dict(conclusion="failure")),(f.jobs[1],dict(name="Publish "+"9"*64)),
                            (f.jobs[1],dict(run_id=88)),(f.jobs[1],dict(id=171)),
                            (f.env,dict(PROPOSAL=a.canonical(dict(f.i,notes="changed")).decode())),
                            (f.protection,dict(prevent_self_review=False))]:
            with patch.dict(item,change), self.assertRaises(ValueError):
                f.admit(proof)
        with patch.dict(f.api["/actions/runs/7"],display_title="Numa after 9"), self.assertRaises(ValueError):
            f.admit()
        for origin in (6,None):
            with patch.dict(f.api["/actions/runs/7"]):
                self.run_once(7,origin)
        self.assertEqual(self.calls,["/actions/workflows/"+w+"/dispatches" for w in (a.BUILD,a.PROMOTE)])

    def test_published_or_conflicting_channel(self):
        self.refs.append(dict(ref="refs/tags/"+self.tag,object=dict(type="commit",sha=self.f.sha)))
        with self.assertRaises(ValueError):
            self.run_once(5,9)
        self.releases.append(dict(tag_name=self.tag,draft=True))
        with self.assertRaises(ValueError):
            self.run_once(5,9)
        self.releases[-1]["draft"]=False
        self.refs.clear()
        for origin in (9,None):
            with self.assertRaises(ValueError):
                self.run_once(5,origin)
        self.assertFalse(self.calls)

    def test_reject_wrong_event_or_failed_build(self):
        self.f.rows[a.BUILD] = self.build
        with self.assertRaises(ValueError):
            self.run_once(7,6,"9")
        for delta in (dict(event="pull_request"),dict(run_attempt=2),dict(head_repository={"id":1}),
                      dict(actor={"id":a.OWNER}),dict(triggering_actor={"id":a.OWNER}),
                      dict(head_sha="0"*40),dict(head_branch="other"),dict(conclusion="failure"),
                      dict(path=".github/workflows/other.yml")):
            with self.subTest(delta=delta), patch.dict(self.build,delta), self.assertRaises(ValueError):
                self.run_once(7,6)
        with patch.dict(self.build,conclusion="failure"), self.assertRaises(ValueError):
            self.run_once(7,None)
        self.assertFalse(self.calls)

    def test_wrong_receipt_or_artifact(self):
        f = self.f
        f.rows[a.BUILD] = self.build
        for rid,change in ((5,dict(name="forged")),(6,dict(expired=True)),(6,dict(name="other")),
                           (6,dict(digest="md5:"+"a"*32))):
            row = f.api[f"/actions/runs/{rid}/artifacts"]["artifacts"][0]
            with patch.dict(row,change), self.assertRaises(ValueError):
                self.run_once(7,6)
        with patch.dict(f.rows,{a.BUILD:dict(self.build,id=66)}),self.assertRaises(ValueError):
            self.run_once(7,6)
        self.assertFalse(self.calls)

    def test_fork_old_source_or_changed_predecessor_cannot_dispatch(self):
        f=self.f
        self.assertEqual((f.i["versionName"],f.i["versionCode"],a.generation(f.i)),("2.0.4","2000090",3))
        for row,delta in [(f.api["/pulls/1"],dict(user=dict(id=0))),(f.catalog,dict(generation=1)),
                          (f.catalog,dict(sha256="1"*64)),(f.offer,dict(return_cert_sha256=n.CERT)),
                          (f.commit,dict(parents=[dict(sha=f.sha)]))]:
            with patch.dict(row,delta), self.assertRaises(ValueError):
                self.run_once(5,9)
        for row,delta in [(f.commit["committer"],dict(date="2000-01-01T00:00:00Z")),
                          (f.api["/commits/"+f.sha+"?per_page=100&page=1"],dict(files=[]))]:
            with patch.dict(row,delta):
                self.run_once(5,9)
        self.assertEqual(self.calls,[])
