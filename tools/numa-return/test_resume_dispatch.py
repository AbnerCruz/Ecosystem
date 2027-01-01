"""Offline dispatch, receiver and deployment review. No GitHub writes, Android tools or keys."""
import io
import json
import os
from contextlib import redirect_stdout
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import dispatch
import single
import test_return89
from single import a, n


class Delivery(unittest.TestCase):
    def setUp(self):
        self.f = f = test_return89.Recovery()
        self.addCleanup(f.doCleanups)
        f.setUp()
        self.rule = dict(type="required_reviewers",prevent_self_review=True,
                         reviewers=[dict(type="User",reviewer=dict(id=a.OWNER))])
        f.public["/environments/"+a.ENV] = dict(id=a.ENV_ID,name=a.ENV,can_admins_bypass=False,
            deployment_branch_policy=dict(protected_branches=False,custom_branch_policies=True),
            protection_rules=[self.rule])
        f.public["/releases?per_page=100&page=1"] = []
        f.public["/git/matching-refs/tags/"+n.PREFIX] = []
        self.approval = dict(state="approved",user=dict(id=a.OWNER),environments=[dict(name=a.ENV,id=a.ENV_ID)])
        f.actions["runs/40/approvals"] = []
        self.tmp = Path(self.enterContext(tempfile.TemporaryDirectory()))
        self.output = self.tmp/"output"
        self.env = dict(GITHUB_SHA=f.sha, GITHUB_RUN_ATTEMPT="1", GITHUB_EVENT_NAME="workflow_dispatch",
                        ENVIRONMENT_ID=str(a.ENV_ID),DEFINITION="fixture",RESUME_SIGNED=a.RESUME_DIGEST,
                        RUNNER_TEMP=str(self.tmp),GITHUB_OUTPUT=str(self.output))
        self.receiver = dict(self.env,GITHUB_ACTOR_ID=str(a.BOT),GITHUB_RUN_ID="40",COORDINATOR="30",
                             EXPECTED_MAIN=f.sha,SOURCE_SHA=a.RESUME_SOURCE,INTENT=a.RESUME_INTENT)
        self.enterContext(patch.object(n.pull,"api",lambda path,token:f.get(path.removeprefix(a.REPO))))
        self.predecessor = self.enterContext(patch.object(single.promotion,"predecessor"))
        self.post = self.enterContext(patch.object(n.pull.CLIENT,"open"))
        self.post.return_value = io.BytesIO(b'{"workflow_run_id":40}')
        self.post.return_value.status = 200
        self.ordinary = self.enterContext(patch.object(dispatch,"plan",side_effect=AssertionError("ordinary plan")))

    def wake(self,**change):
        f = self.f
        env = dict(self.env,GITHUB_ACTOR_ID=str(a.OWNER),GITHUB_RUN_ID="30",GH_TOKEN="fixture",COMPLETED_RUN="")
        env.update(change)
        with patch.dict(os.environ,env),patch.object(n.sign,"digest",return_value="fixture"), \
             patch.object(Path,"read_bytes",return_value=a.canonical(f.i)):
            dispatch.main()

    def pending(self):
        self.f.history[(a.PROMOTE,self.f.sha)] = []
        self.f.parent.update(status="in_progress",conclusion=None)

    def test_exact_dispatch_and_no_replay(self):
        f = self.f
        self.pending()
        self.wake()
        self.predecessor.assert_called_once_with(f.i,True)
        self.post.assert_called_once()
        request, = self.post.call_args.args
        self.assertEqual(request.get_method(),"POST")
        self.assertEqual(request.full_url,n.pull.API+a.REPO+"/actions/workflows/"+a.PROMOTE+"/dispatches")
        self.assertEqual(json.loads(request.data),dict(ref="main",inputs=dict(main_sha=f.sha,coordinator="30",
                         intent=a.RESUME_INTENT,resume_signed=a.RESUME_DIGEST)))
        self.assertEqual(self.output.read_text(),"receipt="+f.receipt["name"]+"\n")
        self.assertEqual((self.tmp/"numa-dispatch.txt").read_text(),f.receipt["name"]+"\n")
        f.history[(a.PROMOTE,f.sha)] = [f.child]
        with self.assertRaises(ValueError):
            self.wake()
        self.post.assert_called_once()

    def test_bad_request_does_not_fall_back_or_dispatch(self):
        f = self.f
        self.pending()
        for change in (dict(RESUME_SIGNED=""),dict(RESUME_SIGNED="0"*64),dict(GITHUB_ACTOR_ID=str(a.BOT)),
                       dict(GITHUB_EVENT_NAME="schedule"),dict(GITHUB_RUN_ATTEMPT="2"),dict(COMPLETED_RUN="1"),
                       dict(ENVIRONMENT_ID="42"),dict(DEFINITION="other")):
            with self.subTest(change=change),self.assertRaises(ValueError):
                self.wake(**change)
        for target,change in ((self.rule,dict(prevent_self_review=False)),(f.parent,dict(status="completed")),
                              (f.parent,dict(display_title="release-reconcile")),(f.parent,dict(actor={"id":a.BOT})),
                              (f.parent,dict(triggering_actor={"id":a.BOT})),(f.parent,dict(run_attempt=2)),
                              (f.history,{(a.BUILD,f.sha):[f.pack]}),(f.i,dict(notes="changed"))):
            with patch.dict(target,change),self.assertRaises(ValueError):
                self.wake()
        self.predecessor.side_effect = lambda *_:f.history[(a.PROMOTE,f.sha)].append(f.child)
        with self.assertRaises(ValueError):
            self.wake()
        self.post.assert_not_called()
        self.ordinary.assert_not_called()
        self.assertFalse(self.output.exists())

    def admit(self,report=None):
        return single.admitted(self.receiver,"fixture",report)[2]

    def test_exact_review_and_matching_click(self):
        f = self.f
        read = self.admit()
        self.assertFalse(read["allow_publication"])
        self.assertEqual(read["source"],a.RESUME_SOURCE)
        proof = dict(signed_size=a.RESUME_SIZE,receipt_sha256=a.RESUME_RECEIPT,validation=n.seal(read),
                     evidence=a.artifact(f.fields,a.PREDECESSOR,a.RESUME_DIGEST,"8"*64))
        for rows in ([],[dict(self.approval,user={"id":a.BOT})],[dict(self.approval,state="rejected")],
                     [self.approval]*2,[dict(self.approval,environments=[dict(name=a.ENV,id=9)])]):
            with patch.dict(f.actions,{"runs/40/approvals":rows}),self.assertRaises(ValueError):
                self.admit(proof)
        f.actions["runs/40/approvals"] = [self.approval]
        self.assertTrue(self.admit(proof)["allow_publication"])
        for change in (dict(signed_size=1),dict(receipt_sha256="1"*64),dict(validation="2"*64),
                       dict(evidence=dict(proof["evidence"],signed_sha256="3"*64))):
            with self.assertRaises(ValueError):
                self.admit(dict(proof,**change))
        for change in (dict(SOURCE_SHA=f.sha),dict(EXPECTED_MAIN=a.RESUME_SOURCE),dict(RESUME_SIGNED="0"*64),
                       dict(GITHUB_ACTOR_ID=str(a.OWNER)),dict(GITHUB_RUN_ID=str(a.RESUME_FAILED))):
            with patch.dict(self.receiver,change),self.assertRaises(ValueError):
                self.admit(proof)

    def test_both_jobs_verify_the_original_bytes_and_receipt(self):
        f = self.f
        apk = self.tmp/"fixture"
        apk.write_bytes(b"offline test")
        receipt = dict(state="signed-private-not-published",input=f.fields,payload_sha256="9"*64,
                       signed_sha256=n.sign.digest(apk),signed_size=apk.stat().st_size)
        self.enterContext(patch.multiple(a,RESUME_SIZE=receipt["signed_size"],RESUME_DIGEST=receipt["signed_sha256"],
                                         RESUME_RECEIPT=n.seal(receipt)))
        self.enterContext(patch.object(single.job,"verified_tools",return_value={}))
        self.enterContext(patch.object(single.recipient,"resume"))
        self.enterContext(patch.object(single.job,"fetch",return_value=(apk,receipt)))
        self.enterContext(patch.object(n.sign,"inspect"))
        self.enterContext(patch.object(n.sign,"payload",return_value=receipt["payload_sha256"]))
        self.enterContext(patch.object(single.promotion,"verify_profiles"))
        static = self.enterContext(patch.object(n,"static"))
        self.addCleanup(os.umask,os.umask(0o077))
        self.receiver.update(RESUME_SIGNED=a.RESUME_DIGEST,GITHUB_STEP_SUMMARY=str(self.tmp/"summary"),
                             APPROVED_RETURN_HOST="fixture.invalid")
        def finish():
            with patch.dict(os.environ,GH_TOKEN="fixture"),redirect_stdout(io.StringIO()) as out:
                single.run("finish",self.receiver)
                return out.getvalue()
        for role in ("review","promote"):
            stage = self.tmp/role
            work = stage/"numa-delivery"
            work.mkdir(mode=0o700,parents=True)
            self.receiver.update(GITHUB_JOB=role,RUNNER_TEMP=str(stage))
            policy = self.admit(json.loads(self.receiver.get("REPORT","null")))
            ticket = dict(run=40,attempt=1,decision=n.seal(policy),expires=int(n.time.time())+120)
            n.record(work/"recipient.json",ticket)
            n.record(work/"session.json",dict(cap="fixture",binding=n.seal(ticket)))
            for change in (dict(signed_sha256="e"*64),dict(signed_size=2),dict(extra="other")):
                with patch.dict(receipt,change),self.assertRaises(ValueError):
                    finish()
            self.assertFalse((work/"report.json").exists())
            result = finish()
            if role == "review":
                self.receiver["REPORT"] = (work/"report.json").read_text()
                self.assertIn("signed="+a.RESUME_DIGEST,self.output.read_text())
                f.actions["runs/40/approvals"] = [self.approval]
            else:
                self.assertEqual(json.loads(result)["state"],"verified-awaiting-qnax")
        self.assertEqual(static.call_count,2)
        for call in static.call_args_list:
            self.assertEqual(call.args[2]["source"],a.RESUME_SOURCE)


if __name__ == "__main__":
    unittest.main()
