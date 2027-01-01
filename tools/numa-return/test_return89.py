"""Offline admission fixtures for the delivery of the already signed Numa 2000089."""
import base64
import json
import unittest
from unittest.mock import patch

import authorization as a


# Immutable public fixture, independent of the next issue of numa-next.json.
INTENT_89 = """{
  "base": "61dce04fe72d4278f8851885900b744baa262009",
  "mode": "numa-delegated-build-v1",
  "versionName": "2.0.3",
  "versionCode": "2000089",
  "environment_id": 32218457850,
  "previous": {
    "versionName": "2.0.2",
    "versionCode": "2000086",
    "package": "com.abicruz.numa",
    "signer_sha256": "043ecc64a4b8a71f60dab70392c8f49c236dc6a2f2111e0d26afc221e1c94a2e",
    "signed_sha256": "2fdc395eaf7a75a9b02d05f4d732912fe227737336d842b12b7d164aa044abfe"
  },
  "assetlinks_sha256": "741bbb5525dbd84e553ec371c2cc5cbc4eee1b557afef1335d28e8997b05dc44",
  "expires": 1798957459,
  "notes": "A tela inicial reúne busca, filtros e criação de notas e projetos. A pasta abre seus arquivos e a grade reúne as ferramentas. No editor, alterne entre Leitura, Edição e Fonte e use o menu radial para acessar atalhos da nota. A busca respeita o modo de leitura. Também corrigimos um toque que podia se perder ao sair da busca.",
  "return_cert_sha256": "253ad0f0dabf2e7d57c61a9b1ef1bb22935be65d82f89eb66c8b71b996112724",
  "transfer_certificate": "MIIEHjCCAoagAwIBAgIUe+rVOsXCuu+ddUmzooQVOGWg0hEwDQYJKoZIhvcNAQELBQAwGDEWMBQGA1UEAwwNTnVtYS10cmFuc2ZlcjAeFw0yNzAxMDEwNjIyNTBaFw0yNzAxMDgwNjIyNTBaMBgxFjAUBgNVBAMMDU51bWEtdHJhbnNmZXIwggGiMA0GCSqGSIb3DQEBAQUAA4IBjwAwggGKAoIBgQCuh7KLX/NSdeNvDQ0jPMNKztqX+se3tvCubYdNpi7MEXpY2cYAJ/mynVNDNZyoRbLtIZBqnk75LWP7Kspq0LlTTIkkTtiUY7Suhgvo/+eBo8EAXuODXHNI0hBe2mS+HG7Cs4NzLFCYU69WcF4z7dhdj4i4BlbzT7XI2NStjM5KEkY+HO0dCZG1aDetRzw1CdH1Sq93SjuTF07rrLH57FMwNEEQvQIT92NOUt2FPsNG2qo+3WO41ihWIDdyLYHvofXzkGYrkkqQaCyGEaXbyuHA3FnnL4gk4JjZWMxZrQzcOct7tgmEascFLnckm6oMsG5rZdZBaVUXcsqNbspzvgNwkc3cRch2pwHAS73U7WrJo0gObzcc60HE0o99oyvDLKx/Ej5Wmn3MboAWhSsUPrRKZHyBDS7+4n8qOZAGEuPxYp35xKahAmFxzQiIuD+Ai0rcajOFHMOdc7GNahzUj0H3kgYBg+jHzGMFeozSdjyPcBufPq4Pon/BgB/Er6ekfnsCAwEAAaNgMF4wHQYDVR0OBBYEFPHO73/298L3XW+sFtQKVjl+ZX28MB8GA1UdIwQYMBaAFPHO73/298L3XW+sFtQKVjl+ZX28MAwGA1UdEwEB/wQCMAAwDgYDVR0PAQH/BAQDAgUgMA0GCSqGSIb3DQEBCwUAA4IBgQAQHm7zVjok9VN2n8dyjv/IwrUlnVbtqQ8C8/LINbP5OKbQQqeDwzzNWrq0/eHfbOjVS5UTrkelns+JqFXCsCOmFfRsPS34RJT0dPXE1wlqm31E2Whk2crh8ujkCgCl66bxqwLO6CwwsDztPBz2hs+rGCzOnUyyhLs/CxhAQKS5oh7VDKapdjISmj2eQLw6+dKrISuhBlcCZlx8FHeSUqOKDeBFTreKJ8DdunNK0IO9UBule/8ZFYma9yALhp1csK987sRr+TDOOSj0xYFGHvCgdYZ9bCFeg+yRuCk5hfq1Pp1ml4dO4Dx+ACPEnJ0dBApDn486jvxS6MnHopnAjmcDy/cI9wlsQhabvQIYH9h/fc2fJ/Rew/hU1fRTzime2o27c7r/hHLtQerfatmwvirxP8LJoZ4Wxaf4OHK1C+mj4trHViGIqkPncAVyGuJFg9Y0FkhjgvSFbwGr4VpCZeRlipaoxa68F1KUXlXxV9CBo3btSTtRS0+InC/s1zBle3M=",
  "previous_generation": 1
}""".encode()


def run(name,sha,rid,title,actor=a.BOT,event="workflow_dispatch",**extra):
    return dict(dict(id=rid,path=".github/workflows/"+name,head_sha=sha,head_branch="main",
                     repository={"id":a.n.pull.SOURCE_ID},head_repository={"id":a.n.pull.SOURCE_ID},
                     status="completed",conclusion="success",run_attempt=1,display_title=title,
                     actor={"id":actor},triggering_actor={"id":actor},event=event),**extra)


def listing(key,*rows):
    return {"total_count":len(rows),key:list(rows)}


class Recovery(unittest.TestCase):
    def setUp(self):
        raw = INTENT_89
        self.i = json.loads(raw)
        clock = patch.object(a.time,"time",return_value=1798826400)
        clock.start()
        self.addCleanup(clock.stop)
        self.sha = r = "a"*40
        s = a.RESUME_SOURCE
        self.head = {"object":{"sha":r}}
        self.files = [dict(filename=p,status="modified") for p in sorted(a.RESUME_FILES)]
        self.merge = dict(sha=r,parents=[dict(sha=s),dict(sha="b"*40)],files=self.files,
                          commit={"message":"Integration-Main: "+s+"\n\nIntegration-PR-Head: "+"b"*40})
        self.source = dict(sha=s,parents=[dict(sha=self.i["base"])],
                           message="Integration-Main: "+self.i["base"])
        self.document = dict(type="file",path=a.NEXT,encoding="base64",size=len(raw),
                             content=base64.b64encode(raw).decode())
        self.public = {"/git/ref/heads/main":self.head,"/commits/"+r:self.merge,
                       "/git/commits/"+s:self.source,"/contents/"+a.NEXT+"?ref="+s:self.document}
        self.parent = run(a.PARENT,r,30,"Numa resume 53172801344 "+r,actor=a.OWNER)
        self.child = run(a.PROMOTE,r,40,"Numa 30 "+a.RESUME_INTENT,status="in_progress",conclusion=None)
        self.original = run(a.PROMOTE,s,53172801344,"Numa 53172773460 "+a.RESUME_INTENT,conclusion="failure")
        self.pack = run(a.BUILD,s,53112145076,"Numa 53112110705 "+a.RESUME_INTENT)
        self.history = {}
        for sha in (r,s):
            for name in a.CHECKS:
                self.history[(name,sha)] = [run(name,sha,11,name)]
        self.history[(a.PROMOTE,r)] = [self.child]
        self.history[(a.PROMOTE,s)] = [self.original]
        self.history[(a.BUILD,r)] = []
        self.history[(a.BUILD,s)] = [self.pack]
        self.receipt = dict(name="numa-dispatch-40-"+a.RESUME_INTENT,expired=False)
        self.ticket = dict(id=18414323725,name="numa-review-53172801344-1",expired=False,
                           digest="sha256:5fbbe08ca17a8696de9efa3d51e91d85f32d54e37c12e4752850b96d02546339")
        self.review = dict(name="review",status="completed",conclusion="failure",steps=[
            dict(name="Receive and verify signed bytes in this job",conclusion="failure")])
        self.publish = dict(name="Publish ",status="completed",conclusion="skipped")
        self.transfer = dict(name="numa-account-transfer-"+s+"-1",expired=False,size_in_bytes=50000000,
                             id=18390786948,digest="sha256:b51bbe3029cf182c445c566877708a788b39aeb454e48a9c99cf0dd573cf87f7")
        hashes = dict(expired=False,name="numa-hashes-113c53579ad35867b75b2fdccb56020d1328ff6912155025b76d224cb0f98510"
                      "-7f3c971d48c9152a94abd36ce7026f10813214d0c55de749c0e39d3a07a3b83d")
        self.actions = {
            "runs/30":self.parent,"runs/40":self.child,
            "runs/30/artifacts":listing("artifacts",self.receipt),
            "runs/53112110705":run(a.PARENT,s,53112110705,"release-reconcile",event="schedule"),
            "runs/53112110705/artifacts":listing("artifacts",dict(
                name="numa-dispatch-53112145076-"+a.RESUME_INTENT,expired=False)),
            "runs/53112145076/artifacts":listing("artifacts",self.transfer,hashes),
            "runs/53172801344/artifacts":listing("artifacts",self.ticket),
            "runs/53172801344/attempts/1/jobs":listing("jobs",self.review,self.publish),
            "runs/53172801344/approvals":[],
        }
        self.fields = a.build(self.api,s,self.i,a.PREDECESSOR)

    def get(self,path):
        if path.startswith("/actions/"):
            return self.api(path[9:])
        return self.public[path]

    def api(self,path):
        for (name,sha),rows in self.history.items():
            if path == f"workflows/{name}/runs?head_sha={sha}&branch=main&per_page=100":
                return listing("workflow_runs",*rows)
        return self.actions[path]

    def test_separate_build_and_recovery_revisions(self):
        i,fields = a.resume(self.get,self.sha)
        self.assertEqual((i,fields),(self.i,self.fields))
        self.assertEqual(fields["source"],a.RESUME_SOURCE)
        self.assertEqual(fields["run_id"],53112145076)
        self.assertEqual(a.n.seal(fields),a.RESUME_FIELDS)
        self.assertEqual(a.resume_child(self.api,self.sha,i,False),self.child)
        policy = a.policy(i,fields,40)
        self.assertFalse(policy["allow_publication"])
        self.assertEqual(policy["generation"],2)
        self.assertEqual(policy["source"],a.RESUME_SOURCE)
        self.assertNotEqual(policy["run"],a.RESUME_FAILED)
        self.assertEqual(a.RESUME_SIZE,49666874)
        self.assertEqual(len(a.RESUME_RECEIPT),64)
        self.assertEqual(len(a.RESUME_DIGEST),64)
        self.child.update(status="completed",conclusion="success")
        self.assertEqual(a.resume_child(self.api,self.sha,i,True),self.child)
        with self.assertRaises(ValueError):
            a.resume_child(self.api,self.sha,i,False)

    def test_wrong_revisions_intent_and_scope(self):
        other = "d"*40
        for target,change in (
                (self.head["object"],dict(sha=other)),(self.merge,dict(sha=other)),
                (self.merge["parents"][0],dict(sha=other)),(self.merge["parents"][1],dict(sha=other)),
                (self.merge["commit"],dict(message="Integration-Main: "+a.RESUME_SOURCE)),
                (self.merge["commit"],dict(message=self.merge["commit"]["message"]+"\nIntegration-Main: "+other)),
                (self.source,dict(message="wrong")), (self.source["parents"][0],dict(sha=other)),
                (self.merge,dict(files=self.files+[dict(filename="other",status="added")])),
                (self.merge,dict(files=self.files[:-1])),
                (self.files[0],dict(filename=a.NEXT)),(self.files[0],dict(status="removed")),
                (self.files[0],dict(previous_filename="unrelated")),
                (self.document,dict(content=base64.b64encode(a.canonical(dict(self.i,notes="changed"))).decode()))):
            with self.subTest(change=str(change)[:60]),patch.dict(target,change),self.assertRaises(ValueError):
                a.resume(self.get,self.sha)
        for revision in (a.RESUME_SOURCE,other,"bad ref"):
            with self.assertRaises(ValueError):
                a.resume(self.get,revision)
        with patch.object(a.time,"time",return_value=self.i["expires"]),self.assertRaises(ValueError):
            a.resume(self.get,self.sha)
        def revoked(path):
            if path.endswith("/approvals"):
                self.head["object"]["sha"] = other
            return self.get(path)
        with self.assertRaises(ValueError):
            a.resume(revoked,self.sha)

    def test_original_review_and_build_must_be_unique(self):
        for target,change in (
                (self.original,dict(id=42)),(self.original,dict(run_attempt=2)),
                (self.original,dict(conclusion="success")),(self.original,dict(triggering_actor={"id":a.OWNER})),
                (self.pack,dict(id=12)),(self.pack,dict(head_sha=self.sha)),(self.transfer,dict(id=12)),
                (self.transfer,dict(digest="sha256:"+"0"*64)),(self.transfer,dict(expired=True)),
                (self.ticket,dict(id=33)),(self.ticket,dict(digest="sha256:"+"1"*64)),
                (self.review,dict(conclusion="success")),(self.review["steps"][0],dict(name="other")),
                (self.publish,dict(conclusion="failure")),
                (self.actions,{"runs/53172801344/approvals":[{"state":"approved"}]}),
                (self.actions["runs/53172801344/artifacts"],dict(total_count=2))):
            with self.subTest(change=change),patch.dict(target,change),self.assertRaises(ValueError):
                a.resume(self.get,self.sha)
        for name in (a.PROMOTE,a.BUILD):
            key = (name,a.RESUME_SOURCE)
            with patch.dict(self.history,{key:self.history[key]*2}),self.assertRaises(ValueError):
                a.resume(self.get,self.sha)

    def test_check_provenance_on_both_revisions(self):
        for sha in (self.sha,a.RESUME_SOURCE):
            for name in a.CHECKS:
                check = self.history[(name,sha)][0]
                for change in (dict(status="in_progress"),dict(conclusion="failure"),dict(run_attempt=2),
                               dict(actor={"id":a.OWNER}),dict(triggering_actor={"id":a.OWNER}),
                               dict(head_repository={"id":1}),dict(event="schedule")):
                    with self.subTest(sha=sha,name=name,change=change),patch.dict(check,change),self.assertRaises(ValueError):
                        a.resume(self.get,self.sha)

    def test_receiver_and_receipt(self):
        for row,change in (
                (self.parent,dict(actor={"id":a.BOT})),(self.parent,dict(triggering_actor={"id":a.BOT})),
                (self.parent,dict(event="schedule")),(self.parent,dict(display_title="Numa resume 1 "+self.sha)),
                (self.parent,dict(conclusion="failure")),(self.parent,dict(head_sha=a.RESUME_SOURCE)),
                (self.parent,dict(run_attempt=2)),(self.child,dict(run_attempt=2)),
                (self.child,dict(actor={"id":a.OWNER})),(self.child,dict(triggering_actor={"id":a.OWNER})),
                (self.child,dict(id=a.RESUME_FAILED)),(self.child,dict(display_title="Numa 30 "+"1"*64)),
                (self.child,dict(head_repository={"id":1})),(self.child,dict(event="push")),
                (self.child,dict(head_sha=a.RESUME_SOURCE)),(self.receipt,dict(expired=True)),
                (self.receipt,dict(name="numa-dispatch-11-"+a.RESUME_INTENT)),
                (self.actions["runs/30/artifacts"],dict(total_count=2)),(self.i,dict(versionCode="2000090"))):
            with self.subTest(change=change),patch.dict(row,change),self.assertRaises(ValueError):
                a.resume_child(self.api,self.sha,self.i,False)
        with patch.dict(self.history,{(a.BUILD,self.sha):[self.pack]}),self.assertRaises(ValueError):
            a.resume_child(self.api,self.sha,self.i,False)
        self.history[(a.PROMOTE,self.sha)].append(self.child)
        with self.assertRaises(ValueError):
            a.resume_child(self.api,self.sha,self.i,False)


if __name__ == "__main__":
    unittest.main()
