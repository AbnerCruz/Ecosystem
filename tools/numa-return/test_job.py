"""Exercise the protected job with synthetic bytes and a release double. No network or device."""
import hashlib
import io
import json
import os
from pathlib import Path
import tempfile
import time
import unittest
from unittest.mock import patch
import zipfile
import job
import numa as n
import promotion as p


class Release:
    def __init__(self):
        self.draft = self.target = None
        self.calls = []

    def lookup(self, tag, previous):
        return self.draft, self.target

    def create(self, spec):
        self.calls.append("draft")
        self.draft = dict(spec,id=1,assets=[])

    def upload(self, rid, apk):
        self.calls.append("upload")
        self.sha = n.sign.digest(apk)
        self.draft["assets"] = [dict(name=p.NAME,id=2,state="uploaded",content_type=p.MEDIA,
                                     size=apk.stat().st_size,digest="sha256:"+self.sha)]

    def publish(self, rid):
        self.calls.append("publish")
        self.target = self.draft["target_commitish"]
        self.draft["draft"] = False

    def download(self, tag, size):
        self.calls.append("get")
        return self.sha


class Promotion(unittest.TestCase):
    def test_reviewed_inputs_receipt_and_same_job_only(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        root = Path(temp.name)
        work = root/"numa-delivery"
        work.mkdir(mode=0o700)
        apk = work/p.NAME
        with zipfile.ZipFile(apk,"w") as z:
            z.writestr("AndroidManifest.xml",b"fixture")
            for name in ("NumaAndroid","NumaSync"):
                z.writestr("assets/numa/"+name+".profile",name.encode())
        source = "2"*40
        sha = n.sign.digest(apk)
        identity,sync = [hashlib.sha256(x.encode()).hexdigest() for x in ("NumaAndroid","NumaSync")]
        previous=dict(versionName="1.0.0",versionCode="1",package=n.PACKAGE,
                      signer_sha256=n.CERT,signed_sha256="0"*64)
        evidence=dict(clean_install="a"*64,upgrade="b"*64,app_link_verified="c"*64,
                      offline_restart_two_clients="d"*64,source=source,
                      previous_sha256=previous["signed_sha256"],signed_sha256=sha)
        inputs=dict(previous=previous,evidence=evidence,assetlinks_sha256="1"*64)
        fields=dict(source=source,versionName="1.0.1",versionCode="2",package=n.PACKAGE,
                    signer_sha256=n.CERT,apk_sha256="3"*64,identityProfileSha256=identity,syncProfileSha256=sync)
        receipt=dict(state="signed-private-not-published",input=fields,signed_sha256=sha,
                     signed_size=apk.stat().st_size,payload_sha256=n.sign.payload(apk))
        policy=dict(mode="numa-promote-v1",app="numa",source=source,versionName="1.0.1",versionCode="2",
                    signed_sha256=sha,previous_sha256=n.seal(previous),receipt_sha256=n.seal(receipt),
                    evidence_sha256=n.seal(evidence),notes="fixture",expires=int(time.time())+300,
                    allow_publication=True)
        raw=json.dumps(policy).encode()
        digest=hashlib.sha256(raw).hexdigest()
        ticket=dict(run=42,attempt=1,decision=digest,expires=policy["expires"])
        n.record(work/"recipient.json",ticket)
        n.record(work/"session.json",dict(cap="fixture",binding=n.seal(ticket)))
        release=Release()
        head="4"*40
        env=dict(RUNNER_TEMP=temp.name,GITHUB_RUN_ID="42",VERSION_CODE="2",APPROVAL_HEAD=head,
                 APPROVAL_PR="12",DECISION_SHA256=digest,APPROVED_RETURN_HOST="fixture.invalid")
        def read(repo,rid,pr,code,token,directory,owners):
            return dict(record=inputs if directory.endswith("proofs") else policy,
                        approval_head=head,manifest_sha256=digest)
        def advance(**changes):
            old=os.umask(0o077)
            try:
                with patch.dict(os.environ,GH_TOKEN="disposable"), patch.object(job,"review",return_value=raw), \
                     patch.object(n.approval,"reviewed_file",side_effect=read), \
                     patch.object(job,"verified_tools",return_value={}),patch.object(job,"fetch",return_value=(apk,receipt)), \
                     patch.object(n,"IDENTITY",identity),patch.object(n,"SYNC",sync), \
                     patch.object(n.sign,"inspect"),patch.object(n,"static"),patch.object(p,"GitHub",return_value=release), \
                     patch("sys.stdout",new_callable=io.StringIO) as out:
                    job.run("promote",env|changes)
                    return json.loads(out.getvalue())
            finally:
                os.umask(old)
        with self.assertRaises(ValueError): advance(APPROVAL_HEAD="5"*40)
        with self.assertRaises(ValueError): advance(GITHUB_RUN_ID="43")
        with patch.dict(evidence,upgrade="f"*64),self.assertRaises(ValueError): advance()
        with patch.dict(receipt,signed_sha256="f"*64),self.assertRaises(ValueError): advance()
        self.assertEqual(release.calls,[])
        self.assertEqual(advance()["signed_sha256"],sha)
        self.assertEqual(advance()["state"],"public-download-verified-awaiting-abihub")
        self.assertEqual(release.calls,["draft","upload","publish","get","get"])
