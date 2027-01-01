"""Exercise the actual dispatcher and receiving gate. No network or signing key."""
import io
import json
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import test_single
from test_single import a, n, dispatch


class Chain(unittest.TestCase):
    def setUp(self):
        self.f = f = test_single.Flow()
        f.setUp()
        self.build = f.rows.pop(a.BUILD)
        self.promote = f.rows.pop(a.PROMOTE)
        self.calls = []
        self.tag = n.PREFIX+f.i["versionName"]
        self.releases = [dict(tag_name=n.PREFIX+f.previous["versionName"], draft=False,
                              assets=[dict(digest="sha256:"+f.previous["signed_sha256"])])]
        self.refs = []

    def response(self, request, timeout):
        path = request.full_url.removeprefix(n.pull.API+a.REPO)
        if request.get_method() == "POST":
            body = json.loads(request.data)
            self.assertEqual(body["ref"],"main")
            self.assertEqual(body["inputs"]["intent"],self.f.digest)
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
                    patch.object(Path,"read_bytes",return_value=a.canonical(f.i)):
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
        with self.assertRaises(ValueError):
            f.admit(proof)
        f.api["/actions/runs/8/approvals"]=[f.review]
        self.assertTrue(f.admit(proof)[2]["allow_publication"])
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
