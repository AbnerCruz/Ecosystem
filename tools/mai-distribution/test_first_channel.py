"""In-memory candidate only. No user files, account, network, SDK or release."""
from hashlib import sha256
import json
from pathlib import Path
import unittest

from first_channel import Approval, compare, ROOT, PACKAGE, PREFIX, REPO


class FirstChannelTests(unittest.TestCase):
    def setUp(self):
        docs = Path(__file__).resolve().parents[2] / "docs"
        self.before = [(docs / p).read_bytes() for p in (
            "distribution/current.profile.json", "distribution/automatic-releases.json",
            "architecture/hub-android-products.json")]
        profile, releases, pins = map(json.loads, self.before)
        body = b"metadata fixture only"
        digest = sha256(body).hexdigest()
        signer = sha256(b"fixture").hexdigest()
        tag = PREFIX + "0.0.1"
        # A test double at the caller boundary, never an approval usable by the Hub.
        a = Approval("a"*40, "0.0.1", 1, signer, digest, len(body), "DEC-0000",
                     "fixture only", "institution-account-fixture.yml")
        self.inputs = dict(version=a.version, code="1", tag_commit=a.source, review=lambda: a,
                           downloaded_sha256=digest, release=dict(tag_name=tag, draft=False,
                           prerelease=False, assets=[dict(name="sample.apk", size=len(body),
                           state="uploaded", digest="sha256:"+digest, browser_download_url=
                           f"https://github.com/{REPO}/releases/download/{tag}/sample.apk")]))
        profile["decisions"].append(a.decision)
        profile["entries"].append(dict(component="institution", availability="bundled",
            visibility="public", distribution="external-channel", commercialModel="undecided",
            channels=[dict(id="institution-account-release", kind="github-release", role="primary",
                           locationFrom="ecosystem.repository", artifacts=["android-apk"], updateMechanism="none")]))
        releases["products"]["institution"] = dict(publication="manual", tagPrefix=PREFIX,
            format="text", versionFile=ROOT+"ACCOUNT_VERSION", versionCodeFile=ROOT+"ACCOUNT_CODE",
            workflow=a.workflow, minimumAssets=1)
        pins.append(dict(ProductId="institution", PackageId=PACKAGE, Repository=REPO,
            TagPrefix=PREFIX, CertificateSha256=signer.upper(), ApprovalDecision=a.decision,
            ApprovalOption=a.option, IdentitySource=ROOT+"MaiAccount.props", PublicDevelopmentKey=False))
        self.after = [profile, releases, pins]

    def check(self, **changes):
        return compare(self.before, list(map(json.dumps, self.after)), **(self.inputs | changes))

    def test_inactive_and_read_only(self):
        with self.assertRaisesRegex(ValueError, "inactive"):
            self.check(review=None)
        self.assertEqual(self.check(), self.check())
        with self.assertRaisesRegex(ValueError, "review changed"):
            self.check(review=iter((self.inputs["review"](), None)).__next__)

    def test_wrong_source_bytes_code_or_ambiguous_release(self):
        for change in (dict(tag_commit="b"*40), dict(code="2"), dict(downloaded_sha256="0"*64)):
            with self.assertRaises(ValueError):
                self.check(**change)
        self.inputs["release"]["assets"] *= 2
        with self.assertRaises(ValueError):
            self.check()

    def test_only_the_independent_manual_channel(self):
        p, r, pins = self.after
        for row, key, bad in ((p["entries"][0], "visibility", "private"),
                              (r["products"]["institution"], "publication", "automatic"),
                              (pins[-1], "PackageId", "io.ecosystem.institution"),
                              (pins[-1], "CertificateSha256", pins[0]["CertificateSha256"]),
                              (pins[-1], "ApprovalOption", "different")):
            old = row[key]
            row[key] = bad
            with self.assertRaisesRegex(ValueError, "additive"):
                self.check()
            row[key] = old
