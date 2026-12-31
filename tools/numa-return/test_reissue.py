"""DEC-0087 and DEC-0088. Admission only. Synthetic Actions metadata, no APK or delivery."""
import base64
import unittest
from unittest.mock import patch
import test_single
from test_single import a, n, dispatch


class Reissue(unittest.TestCase):
    def setUp(self):
        self.f = f = test_single.Flow()
        f.setUp()
        f.previous = a.PREDECESSOR
        f.i.update(previous=f.previous, versionCode="2000089", versionName="2.0.3")
        f.digest = f.env["INTENT"] = n.seal(f.i)
        f.api["/contents/"+a.NEXT+"?ref="+f.sha]["content"] = base64.b64encode(a.canonical(f.i)).decode()
        for rid, upstream in ((5,9),(7,6)):
            f.api[f"/actions/runs/{rid}"].update(event="workflow_run",display_title=f"Numa after {upstream}")
            f.api[f"/actions/runs/{rid}/artifacts"]["artifacts"][0]["name"]=f"numa-dispatch-{rid+1}-{f.digest}"
            f.api[f"/actions/runs/{rid+1}"]["display_title"]=f"Numa {rid} {f.digest}"

    def test_new_chain_bound_to_final_approval(self):
        f=self.f
        parent=f.api["/actions/runs/5"]
        with patch.dict(parent,status="in_progress",conclusion=None), patch.dict(f.rows):
            del f.rows[a.BUILD], f.rows[a.PROMOTE]
            name,args=dispatch.plan(f.get,f.sha,5,f.digest,lambda *_:True,"9")
            self.assertEqual((name,args["version_code"]),(a.BUILD,"2000089"))
        _,fields,read=f.admit()
        self.assertFalse(read["allow_publication"])
        report=dict(signed_size=123,receipt_sha256="7"*64,validation=n.seal(read),
                    evidence=a.artifact(fields,f.previous,"8"*64,"a"*64))
        with self.assertRaises(ValueError):
            f.admit(report)
        f.api["/actions/runs/8/approvals"]=[f.review]
        policy=f.admit(report)[2]
        self.assertTrue(policy["allow_publication"])
        self.assertEqual((policy["mode"],policy["origin"],policy["previous_generation"],
                          policy["generation"],policy["signed_size"]),
                         ("numa-direct-v1","https://abicruz.com.br/abi/urbe/current/",1,2,123))
        for bad in (True,0,128*1024*1024+1):
            with self.assertRaises(ValueError): f.admit(dict(report,signed_size=bad))
        with patch.dict(report,validation="0"*64), self.assertRaises(ValueError):
            f.admit(report)

    def test_no_other_gap_or_replay(self):
        f=self.f
        for delta in (dict(previous_generation=True),dict(previous_generation=0),dict(previous_generation=2),
                      dict(versionCode="2000087"),dict(versionCode="2000088"),dict(versionCode="2000090"),
                      dict(base=a.LAST_SOURCE),
                      dict(base=a.OLD_SOURCE),dict(versionName="2.0.4"),
                      dict(previous=dict(f.previous,signed_sha256="0"*64)),
                      dict(return_cert_sha256=next(iter(a.OLD_CERTS)))):
            req=dict(f.i,**delta)
            with self.subTest(keys=list(delta)),self.assertRaises(ValueError):
                a.intent(req,req["previous"])
        with self.assertRaises(ValueError):
            a.successor(dict(versionCode="2000087"))
        with self.assertRaises(ValueError):
            a.successor(dict(versionCode="2000088"))
        self.assertEqual(a.successor(dict(versionCode="2000089")),"2000090")
        with patch.object(a, "SECOND_PIN", None), self.assertRaises(ValueError):
            a.successor(f.previous)
        artifacts=f.api["/actions/runs/6/artifacts"]["artifacts"]
        for row,delta in ((artifacts[0],dict(id=18216089410)),
                          (artifacts[0],dict(id=18074265926)),
                          (f.rows[a.PROMOTE],dict(id=52777367492)),
                          (artifacts[1],dict(name="numa-hashes-"+"359afe690952c8582cf56aa4cb3f6098cf058877538d5f507fa89cab7ce405d3"+"-"+"b"*64)),
                          (artifacts[1],dict(name="numa-hashes-68778a514f3e9f0cb159cf6538fc509f75b5026bd2176211a33ba83fe301de5f-"+"b"*64)),
                          (f.rows[a.PROMOTE],dict(id=52428737121))):
            with patch.dict(row,delta), self.assertRaises(ValueError):
                f.admit()
