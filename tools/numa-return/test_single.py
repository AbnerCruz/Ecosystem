"""DEC-0083/0084 contract. Synthetic metadata only. No APK, token, network or publication."""
import time
import unittest
from unittest.mock import patch
import base64
import dispatch
import single
from single import a,n


class Flow(unittest.TestCase):
    def setUp(self):
        self.sha="1"*40
        self.previous=dict(package=n.PACKAGE,signer_sha256=n.CERT,signed_sha256="b"*64,
                           versionName="1.0.0",versionCode="1")
        self.i=dict(mode=a.MODE,previous_generation=1,base="2"*40,previous=self.previous,environment_id=a.ENV_ID,notes="Synthetic",
                    versionName="1.0.1",versionCode="2",expires=int(time.time())+400,
                    transfer_certificate="YWJj",return_cert_sha256="c"*64,assetlinks_sha256="d"*64)
        self.digest=n.seal(self.i)
        self.env=dict(GITHUB_SHA=self.sha,GITHUB_RUN_ID="8",GITHUB_RUN_ATTEMPT="1",COORDINATOR="7",
                      EXPECTED_MAIN=self.sha,INTENT=self.digest,ENVIRONMENT_ID=str(a.ENV_ID),GITHUB_ACTOR_ID=str(a.BOT))
        self.protection=dict(type="required_reviewers",prevent_self_review=True,
                             reviewers=[dict(type="User",reviewer=dict(id=a.OWNER))])
        self.review=dict(state="approved",user=dict(id=a.OWNER),environments=[dict(name=a.ENV,id=a.ENV_ID)])
        self.api={"/git/ref/heads/main":{"object":{"sha":self.sha}},
            "/git/commits/"+self.sha:dict(sha=self.sha,parents=[dict(sha=self.i["base"])],
                                           message="Integration-Main: "+self.i["base"]),
            "/contents/"+a.NEXT+"?ref="+self.sha:dict(path=a.NEXT,type="file",encoding="base64",
                size=900,content=base64.b64encode(a.canonical(self.i)).decode()),
            "/environments/"+a.ENV:dict(id=a.ENV_ID,name=a.ENV,can_admins_bypass=False,
                 deployment_branch_policy=dict(protected_branches=False,custom_branch_policies=True),
                 protection_rules=[self.protection]),"/actions/runs/8/approvals":[]}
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

    def test_only_one_dispatch_per_stage(self):
        for parent,expected in [(5,a.BUILD),(7,a.PROMOTE)]:
            self.api[f"/actions/runs/{parent}"].update(status="in_progress",conclusion=None)
            with patch.dict(self.rows):
                del self.rows[a.PROMOTE]
                if parent==5:
                    del self.rows[a.BUILD]
                name,inputs=dispatch.plan(self.get,self.sha,parent,self.digest,lambda *_:True,"")
                self.assertEqual((name,inputs["coordinator"]),(expected,str(parent)))
            self.assertIsNone(dispatch.plan(self.get,self.sha,parent,self.digest,lambda *_:True,""))
            self.api[f"/actions/runs/{parent}"].update(status="completed",conclusion="success")

    def test_exact_click(self):
        _,fields,read=self.admit()
        self.assertFalse(read["allow_publication"])
        report=dict(signed_size=123,receipt_sha256="7"*64,validation=n.seal(read),
             evidence=a.artifact(fields,self.previous,"8"*64,"a"*64))
        with self.assertRaises(ValueError):
            self.admit(report)
        key="/actions/runs/8/approvals"
        self.api[key]=[self.review]
        _,_,approved=self.admit(report)
        self.assertTrue(approved["allow_publication"])
        self.assertNotEqual(n.seal(read),n.seal(approved))
        self.assertEqual("pending",report["evidence"]["device_saf_sync"])
        for change in [dict(device_saf_sync="passed"),dict(upgrade="c"*64),
                       dict(previous_sha256="1"*64),dict(build="f"*64),dict(validation_scope="unknown"),
                       dict(signed_sha256=fields["apk_sha256"]),dict(signed_sha256=self.previous["signed_sha256"])]:
            with self.assertRaises(ValueError):
                self.admit(dict(report,evidence=dict(report["evidence"],**change)))
        for reviews in [[dict(self.review,state="rejected")],[self.review]*2,[dict(self.review,user={"id":a.BOT})],
                        [dict(self.review,environments=[dict(name=a.ENV,id=31)])]]:
            self.api[key]=reviews
            with self.assertRaises(ValueError):
                self.admit(report)
        self.api[key]=[self.review]
        with self.assertRaises(ValueError):
            self.admit(dict(report,validation="1"*64))
        self.api["/actions/runs/6/artifacts"]["artifacts"][0]["digest"]="sha256:"+"8"*64
        with self.assertRaises(ValueError):
            self.admit(report)

    def test_reject_drift_and_replay(self):
        for target,change in [(self.rows[a.PROMOTE],dict(actor=dict(id=a.OWNER))),
                (self.rows[a.BUILD],dict(event="pull_request")),(self.rows[a.PROMOTE],dict(run_attempt=2)),
                (self.api["/actions/runs/5"],dict(event="workflow_dispatch")),
                (self.api["/actions/runs/5/artifacts"],dict(artifacts=[])),
                (self.protection,dict(prevent_self_review=False)),
                (self.api["/environments/"+a.ENV],dict(can_admins_bypass=True)),
                (self.api["/git/ref/heads/main"],dict(object=dict(sha="8"*40)))]:
            with patch.dict(target,change),self.assertRaises(ValueError):
                self.admit()
        for change in [dict(environment_id=32),dict(versionCode="1"),dict(versionCode="3"),dict(expires=1)]:
            with self.assertRaises(ValueError):
                a.intent(dict(self.i,**change),self.previous)

    def test_receipt_requires_the_same_bytes_and_static_checks(self):
        from pathlib import Path
        import tempfile
        import zipfile
        _,fields,_=self.admit()
        with tempfile.TemporaryDirectory() as folder:
            apk=Path(folder)/"fixture.zip"
            with zipfile.ZipFile(apk,"w") as z:
                z.writestr("AndroidManifest.xml",b"fixture")
                profiles=Path(__file__).resolve().parents[2]/"docs/architecture/numa-account-candidate"
                for name in ("NumaAndroid.profile","NumaSync.profile"):
                    z.write(profiles/name,"assets/numa/"+name)
            r=dict(input=fields,state="signed-private-not-published",signed_size=apk.stat().st_size,
                   signed_sha256=n.sign.digest(apk),payload_sha256=n.sign.payload(apk))
            with patch.object(n.sign,"inspect") as inspect,patch.object(n,"static") as static:
                proof=single.verify_artifact({},apk,r,fields,self.previous)
                self.assertEqual(r["signed_sha256"],proof["signed_sha256"])
                inspect.assert_called_once_with({},apk,n.CERT)
                static.assert_called_once_with({},apk,fields)
                for change in [dict(state="unknown"),dict(input=dict(fields,package="other")),
                               dict(signed_size=1),dict(signed_sha256="0"*64),dict(payload_sha256="0"*64)]:
                    with self.assertRaises(ValueError):
                        single.verify_artifact({},apk,dict(r,**change),fields,self.previous)
                static.side_effect=ValueError("profile")
                with self.assertRaises(ValueError):
                    single.verify_artifact({},apk,r,fields,self.previous)
