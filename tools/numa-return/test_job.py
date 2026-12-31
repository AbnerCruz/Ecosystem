"""Exercise both validation jobs with synthetic bytes, isolated GETs and no operational authority."""
from contextlib import redirect_stdout
from email.message import Message
import io
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import time
import unittest
from unittest.mock import patch
import zipfile

import job
import promotion as p
import single
import test_reissue
from single import n, a

ROOT = Path(__file__).resolve().parents[2]


class Response(io.BytesIO):
    status = 200

    def __init__(self,url,data):
        super().__init__(data)
        self.url = url
        self.headers = Message()
        self.headers["Content-Length"] = str(len(data))
        self.headers["Cache-Control"] = "no-store"
        self.headers["Content-Type"] = "application/json" if url.endswith(".json") else p.MEDIA

    def geturl(self):
        return self.url


class Origin(unittest.TestCase):
    def setUp(self):
        self.data = b"previous public bytes"
        self.digest = n.hashlib.sha256(self.data).hexdigest()
        prev = dict(a.PREDECESSOR,versionName="2.0.3",versionCode="2000089",signed_sha256=self.digest)
        self.intent = dict(previous=prev,previous_generation=2,versionName="2.0.4")
        self.catalog = dict(product="urbe",package=n.PACKAGE,certificate=n.CERT,generation=2,
                            code=2000089,version="2.0.3",size=len(self.data),sha256=self.digest)
        self.index = a.ORIGIN+"catalog.json"
        self.apk = a.ORIGIN+self.digest+".apk"
        self.urls = []
        self.releases = []
        self.refs = []
        self.mutate = lambda r:None
        self.enterContext(patch.object(p.PUBLIC,"open",self.reply))

    def reply(self,request,timeout):
        self.assertEqual(request.get_method(),"GET")
        self.assertEqual(dict(request.header_items()),{"Accept-encoding":"identity","Cache-control":"no-store"})
        url = request.full_url
        self.urls.append(url)
        data = {self.index:a.canonical(self.catalog),self.apk:self.data}[url]
        response = Response(url,data)
        self.mutate(response)
        return response

    def api(self,path):
        return {"/releases?per_page=100&page=1":self.releases,"/git/matching-refs/tags/"+n.PREFIX:self.refs}[path]

    def check(self):
        return p.channel(self.api,self.intent,True)

    def test_origin_is_sufficient_without_github_asset(self):
        self.assertTrue(self.check())
        self.assertEqual(self.urls,[self.index,self.apk,self.index])
        self.urls.clear()
        self.assertTrue(p.channel(self.api,self.intent))
        self.assertEqual(self.urls,[self.index])

    def test_wrong_previous_or_generation(self):
        for change in (dict(generation=3),dict(size=True),dict(product="institution"),dict(package="other"),
                       dict(code=2000088),dict(code=2000087),dict(version="2.0.2"),dict(certificate="a"*64),
                       dict(sha256="a"*64),dict(url=self.apk)):
            self.urls.clear()
            with self.subTest(change=change),patch.dict(self.catalog,change),self.assertRaises(ValueError):
                self.check()
            self.assertEqual(self.urls,[self.index])
        with patch.dict(self.intent["previous"],versionCode="2000088"),self.assertRaises(ValueError):
            self.check()
        self.assertEqual(self.urls,[self.index])

    def test_wrong_bytes_or_change_during_download(self):
        self.data = b"X"+self.data[1:]
        with self.assertRaises(ValueError): self.check()
        self.data = b"previous public bytes"
        def change(response):
            if response.url==self.apk:
                self.catalog["generation"] += 1
        self.mutate = change
        with self.assertRaises(ValueError): self.check()

    def test_absent_and_competing_legacy_channel(self):
        self.releases.append(dict(tag_name=n.PREFIX+"2.0.2",draft=False))
        self.assertTrue(self.check())
        self.urls.clear()
        for tag in ("2.0.3","2.0.4","4.0.0"):
            self.refs.append(dict(ref="refs/tags/"+n.PREFIX+tag))
            with self.assertRaises(ValueError): self.check()
            self.refs.clear()
            for draft in (True,False):
                self.releases.append(dict(tag_name=n.PREFIX+tag,draft=draft))
                with self.assertRaises(ValueError): self.check()
                self.releases.pop()
        self.assertFalse(self.urls)

    def test_incomplete_or_untrusted_http(self):
        for asset in (self.index,self.apk):
            for key,value in (("Content-Length",None),("Content-Length","1000000000"),("Content-Encoding","gzip"),
                              ("Cache-Control","public"),("Content-Type","text/plain"),("Transfer-Encoding","chunked"),
                              ("Location",asset),("Content-Range","bytes 0-9/20"),("status",302),("url",self.apk+"?x")):
                def mutate(r):
                    if r.url != asset: return
                    if key in ("status","url"):
                        setattr(r,key,value)
                    else:
                        del r.headers[key]
                        if value is not None: r.headers[key]=value
                self.mutate=mutate
                with self.subTest(asset=asset,key=key),self.assertRaises(ValueError): self.check()


class Promotion(unittest.TestCase):
    def setUp(self):
        case=test_reissue.Reissue()
        case.setUp()
        self.f=f=case.f
        self.i,self.fields,self.review=f.admit()
        f.api["/releases?per_page=100&page=1"]=[]
        f.api["/git/matching-refs/tags/"+n.PREFIX]=[]
        self.enterContext(patch.object(n.pull,"api",lambda path,token:f.get(path.removeprefix(a.REPO))))
        self.enterContext(patch.object(p,"predecessor"))
        self.enterContext(patch.object(job,"verified_tools",return_value={}))
        self.inspect=self.enterContext(patch.object(n.sign,"inspect"))
        self.static=self.enterContext(patch.object(n,"static"))
        self.root=Path(self.enterContext(tempfile.TemporaryDirectory()))
        self.work=self.root/"numa-delivery"
        self.work.mkdir(mode=0o700)
        self.apk=self.work/"fixture.apk"
        with zipfile.ZipFile(self.apk,"w") as z:
            z.writestr("AndroidManifest.xml",b"fixture")
            for name in ("NumaAndroid.profile","NumaSync.profile"):
                z.write(ROOT/"docs/architecture/numa-account-candidate"/name,"assets/numa/"+name)
        self.receipt=dict(state="signed-private-not-published",input=self.fields,signed_size=self.apk.stat().st_size,
                          signed_sha256=n.sign.digest(self.apk),payload_sha256=n.sign.payload(self.apk),cipher_sha256="a"*64)
        self.fetch=self.enterContext(patch.object(job,"fetch",return_value=(self.apk,self.receipt)))
        self.output=self.root/"output"
        self.summary=self.root/"summary"
        self.env=dict(f.env,RUNNER_TEMP=str(self.root),GITHUB_OUTPUT=str(self.output),GITHUB_STEP_SUMMARY=str(self.summary),
                      APPROVED_RETURN_HOST="fixture.invalid",DEFINITION="1"*64)
        self.role("review",self.review)
        self.finish()
        self.report=json.loads((self.work/"report.json").read_bytes())
        self.policy=a.policy(self.i,self.fields,8,self.report)
        f.api["/actions/runs/8/approvals"]=[f.review]
        self.role("promote",self.policy)
        self.env["REPORT"]=a.canonical(self.report).decode()

    def role(self,name,decision):
        self.env["GITHUB_JOB"]=name
        self.ticket=dict(run=8,attempt=1,decision=n.seal(decision),expires=int(time.time())+180,
                         certificate="synthetic",commitment="e"*64)
        for path,data in (("recipient.json",self.ticket),("session.json",dict(binding=n.seal(self.ticket),cap="fixture"))):
            (self.work/path).write_bytes(a.canonical(data))
        self.output.unlink(missing_ok=True)

    def finish(self):
        old=os.umask(0o077)
        try:
            with patch.dict(os.environ,GH_TOKEN="fixture"),redirect_stdout(io.StringIO()) as out:
                single.run("finish",self.env)
            return out.getvalue()
        finally:
            os.umask(old)

    def test_seal_binds_same_bytes_and_second_ticket_without_publication(self):
        actual=json.loads(self.finish())
        expected=dict(state="verified-awaiting-qnax",ticket_sha256=n.seal(self.ticket),
                      decision=n.seal(self.policy),proof=n.seal(self.report))
        self.assertEqual(actual,expected)
        self.assertEqual(self.output.read_text(),"seal="+n.seal(expected)+"\n")
        self.assertIn(a.ORIGIN,self.summary.read_text())
        self.assertEqual(self.policy["signed_size"],self.apk.stat().st_size)
        self.assertEqual(self.inspect.call_count,2)
        self.assertEqual(self.static.call_count,2)

    def test_reject_drift_before_second_verification(self):
        for delta in (dict(GITHUB_RUN_ID="43"),dict(GITHUB_RUN_ATTEMPT="2"),
                      dict(REPORT=a.canonical(dict(self.report,signed_size=1)).decode())):
            with patch.dict(self.env,delta),self.assertRaises(ValueError): self.finish()
        with patch.dict(self.receipt,signed_sha256="f"*64),self.assertRaises(ValueError): self.finish()
        with patch.dict(self.receipt,cipher_sha256="f"*64),self.assertRaises(ValueError): self.finish()
        self.assertFalse(self.output.exists())

    def test_old_or_different_policy_never_opens_session(self):
        for change in (dict(mode="numa-promote-v1"),dict(origin="https://example.invalid/"),dict(generation=3)):
            policy=dict(self.policy,**change)
            with self.assertRaises(ValueError):
                single.recipient.approval_for(n.seal(policy),a.canonical(policy))

    def test_revalidate_after_verification(self):
        self.static.side_effect=lambda *unused:self.f.api["/actions/runs/8/approvals"].clear()
        with self.assertRaises(ValueError): self.finish()
        self.assertFalse(self.output.exists())

    def test_no_write_or_old_dispatch(self):
        yaml=(ROOT/".github/workflows/numa-account-promote.yml").read_text()
        self.assertEqual(yaml.count("contents: read"),2)
        self.assertNotIn(": write",yaml)
        self.assertEqual(yaml.count("actions/upload-artifact@"),3)
        self.assertIn("Seal Qnax ${{ steps.finish.outputs.seal }}",yaml)
        for path in (line.strip() for line in yaml.splitlines() if "path: ${{ runner.temp }}" in line):
            self.assertTrue(path.endswith(("/recipient.json","/report.json")))
        refused=subprocess.run([sys.executable,"-ISB",str(Path(job.__file__)),"promote"],capture_output=True)
        self.assertNotEqual(refused.returncode,0)
        self.assertIn(b"Standalone promotion is disabled",refused.stderr)

if __name__=="__main__":
    unittest.main()
