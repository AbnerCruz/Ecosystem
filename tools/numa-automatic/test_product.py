"""Offline checks for the first-parent product selection used on GitHub and the host."""
import base64
from pathlib import Path
import sys
import unittest
from unittest.mock import patch
from urllib.error import HTTPError

HERE = Path(__file__).resolve().parent
sys.path[:0] = [str(HERE), str(HERE.parent/"numa-return")]
from authorization import eligible


SHA = "1"*40
BASE = "2"*40
HEAD = "3"*40
APP = "apps/urbe/csharp/src/Urbe.Client/Editor.cs"
PROJECT = "apps/urbe/csharp/src/Urbe.Android/Urbe.Android.csproj"
CTRL = "tools/numa-automatic/authorization.py"
BOT = 41898282
OWNER = 64279184
REPO = 1398477796
PATH = f"/commits/{SHA}?per_page=100&page="
XML = b"<Project><UrbeBetaVersion>2.0.0-beta.98</UrbeBetaVersion><UrbeBetaVersionCode>2000098</UrbeBetaVersionCode></Project>"


def changed(path):
    return dict(status="modified",filename=path)


def file_document(data):
    return dict(type="file", path=PROJECT, encoding="base64", size=len(data),
                content=base64.encodebytes(data).decode())


class Product(unittest.TestCase):
    def setUp(self):
        self.commit = dict(sha=SHA, parents=[dict(sha=BASE),dict(sha=HEAD)],
                           message=f"Integrar PR #17: ajustes\n\nIntegration-Criticality: routine []\n\n"
                                   f"Integration-Main: {BASE}\n\nIntegration-PR-Head: {HEAD}\n\nIntegration-Handoffs: []")
        self.data = dict(sha=SHA, parents=self.commit["parents"], author=dict(id=BOT),
                         committer=dict(id=BOT), files=[changed(APP)])
        self.pr = dict(number=17, user=dict(id=OWNER), state="closed", merged=True, draft=False,
                       head=dict(sha=HEAD, repo=dict(id=REPO)), base=dict(ref="main",repo=dict(id=REPO)),
                       merge_commit_sha=SHA)
        self.responses = {PATH+"1":self.data, "/pulls/17": self.pr}
        self.calls = []

    def get(self, path):
        self.calls.append(path)
        result = self.responses[path]
        if isinstance(result, Exception):
            raise result
        return result

    def decide(self):
        return eligible(self.get,SHA,self.commit)

    def test_no_ff_push_and_repeat(self):
        for merged in (SHA,HEAD):
            self.pr["merge_commit_sha"] = merged
            self.calls.clear()
            self.assertTrue(self.decide())
            self.assertTrue(self.decide())
            self.assertEqual(self.calls,[PATH+"1","/pulls/17"]*2)

    def test_deployed_inputs(self):
        for path in (APP, "apps/urbe/csharp/src/Urbe.Core/Model.cs",
                     "apps/urbe/csharp/src/Urbe.Android/Resources/drawable/icon.png",
                     "apps/urbe/csharp/src/Urbe.Readers.Assets/Readers/presentation.js",
                     "apps/urbe/csharp/adapters/NumaAccount.Notes.cs",
                     "apps/urbe/csharp/Directory.Build.props","apps/urbe/tutorial/main.md"):
            with self.subTest(path=path):
                self.data["files"] = [changed(path)]
                self.assertTrue(self.decide())

    def test_no_product_or_automation_only(self):
        self.data["files"] = []
        self.assertFalse(self.decide())
        self.data["files"] = list(map(changed, [CTRL, ".github/workflows/release-reconcile.yml",
            "docs/distribution/numa-next.json","apps/urbe/csharp/src/Urbe.Client/tests/Spec.cs",
            "apps/urbe/csharp/tests/Android/Smoke.cs","apps/urbe/csharp/src/Urbe.Windows/Editor.cs",
            "apps/urbe/csharp/src/Urbe.Core/README.md","apps/hub/VERSION"]))
        self.assertFalse(self.decide())
        self.assertNotIn("/pulls/17",self.calls)

    def test_beta_versus_actual_project_change(self):
        self.data["files"] = [changed(PROJECT),changed("apps/urbe/csharp/tests/Editor.cs")]
        self.responses["/contents/"+PROJECT+"?ref="+BASE] = file_document(XML)
        new = XML.replace(b"98",b"99")
        key = "/contents/"+PROJECT+"?ref="+SHA
        self.responses[key] = file_document(new)
        self.assertFalse(self.decide())
        self.responses[key] = file_document(new.replace(b"</Project>",b"<Build/></Project>"))
        self.assertTrue(self.decide())
        with patch.dict(self.responses[key],size=0), self.assertRaises(ValueError):
            self.decide()

    def test_mixed_automation_including_renames(self):
        for path in (CTRL, "tests/P11Numa/verify-apk.py", ".github/workflows/numa-account-unsigned.yml",
                     ".github/integrator/lifecycle.py", "docs/distribution/numa-next.json"):
            for change in (changed(path), dict(status="renamed",filename=APP,previous_filename=path)):
                self.data["files"] = [changed(APP), change]
                with self.subTest(change=change), self.assertRaises(ValueError):
                    self.decide()
        self.data["files"] = [dict(status="renamed",filename="outside.cs",previous_filename=APP)]
        self.assertTrue(self.decide())

    def test_untrusted_product_and_invalid_linkage(self):
        for change in (dict(user=dict(id=BOT)),dict(merged=False),dict(state="open"),dict(number=22),
                       dict(merge_commit_sha=BASE),dict(draft=True),
                       dict(head=dict(sha=HEAD,repo=dict(id=1))),dict(head=dict(sha=SHA,repo=dict(id=REPO))),
                       dict(base=dict(ref="other",repo=dict(id=REPO)))):
            with self.subTest(change=change), patch.dict(self.pr,change), self.assertRaises(ValueError):
                self.decide()
        for change in (dict(author=dict(id=1)),dict(committer=dict(id=OWNER)),dict(sha=BASE),
                       dict(parents=[dict(sha=HEAD),dict(sha=BASE)])):
            with self.subTest(change=change), patch.dict(self.data, change), self.assertRaises(ValueError):
                self.decide()
        for bad in (self.commit["message"]+f"\nIntegration-Main: {BASE}", self.commit["message"].replace(BASE,SHA),
                    "Integrar PR #17/../../actions: teste", "Integrar PR #17: sem vínculo"):
            with patch.dict(self.commit,message=bad),self.assertRaises(ValueError):
                self.decide()

    def test_pagination_and_no_retry_on_errors(self):
        self.data["files"] = [changed(f"docs/{x}.md") for x in range(100)]
        self.responses[PATH+"2"] = dict(sha=SHA,files=[changed(APP)])
        self.assertTrue(self.decide())
        self.assertEqual(self.calls,[PATH+"1",PATH+"2","/pulls/17"])
        self.responses[PATH+"2"]["files"].append(changed(CTRL))
        with self.assertRaises(ValueError):
            self.decide()
        self.responses[PATH+"2"] = HTTPError("https://api.github.com",403,"unavailable",{},None)
        self.calls.clear()
        with self.assertRaises(HTTPError):
            self.decide()
        self.assertEqual(self.calls,[PATH+"1",PATH+"2"])

    def test_truncated_diff_is_ineligible(self):
        self.data["files"] = [changed(f"docs/{x}.md") for x in range(100)]
        self.responses.update({PATH+str(i):self.data for i in range(2,31)})
        with self.assertRaises(ValueError):
            self.decide()
        self.assertEqual(len(self.calls),30)


if __name__ == "__main__":
    unittest.main()
