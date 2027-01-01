"""Offline catalog fixtures only. No APK, service access or actual authority."""
from dataclasses import replace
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
        fields = ["institution", PACKAGE, REPO, PREFIX, signer.upper(), "DEC-9000",
                  ROOT+"MaiAccount.props", "private"]
        fingerprint = sha256(json.dumps(fields, separators=(",", ":")).encode()).hexdigest().upper()
        option = (f"A — Aprovar institution, {PACKAGE}, {REPO}, {PREFIX}, certificado {signer.upper()}"
                  f" (chave privada); configuração SHA-256 {fingerprint}")
        self.a = a = Approval("a"*40, "0.0.1", 1, signer, digest, len(body), "DEC-9000", option,
                              "institution-account-unsigned.yml")
        origin = "https://abicruz.com.br/abi/"
        base = origin+"institution/current/"
        self.catalog = json.dumps(dict(certificate=signer, code=1, generation=1, package=PACKAGE,
                                       product="institution", sha256=digest, size=len(body), version=a.version),
                                  sort_keys=True, separators=(",", ":")).encode()
        enrollment = sha256(self.catalog).hexdigest()
        self.calls = []

        def observed(url, size):
            self.calls.append(url)
            content = {base+"catalog.json":self.catalog, base+digest+".apk":body}[url]
            self.assertEqual(len(content), size)
            return content

        self.base, self.body = base, body
        self.decision = dict(id=a.decision, status="decided", record="docs/governance/responses/DEC-9000.md",
                             decision=f"Alternativa A — {option} (escolhida pelo proprietário pelo portal; Issue fixture).")
        self.inputs = dict(version=a.version, code="1", source=a.source, review=lambda: a,
                           origin=origin, decisions=lambda:[self.decision], observe=observed,
                           inspect=lambda data,expected:data == body and expected == a)
        profile["decisions"].append(a.decision)
        profile["entries"].append(dict(component="institution", availability="bundled",
            visibility="public", distribution="first-party", commercialModel="undecided",
            channels=[dict(id="institution-abi-android", kind="abi-android-https", role="primary",
                           locationFrom="ecosystem.abiAndroidOrigin", artifacts=["android-apk"],
                           updateMechanism="abi-catalog", enrollmentSha256=enrollment)]))
        releases["products"]["institution"] = dict(publication="manual", tagPrefix=PREFIX,
            format="text", versionFile=ROOT+"ACCOUNT_VERSION", versionCodeFile=ROOT+"ACCOUNT_CODE",
            workflow=a.workflow, minimumAssets=1)
        pins.append(dict(ProductId="institution", PackageId=PACKAGE, Repository=REPO,
            TagPrefix=PREFIX, CertificateSha256=signer.upper(), ApprovalDecision=a.decision,
            ApprovalOption=a.option, IdentitySource=ROOT+"MaiAccount.props", PublicDevelopmentKey=False))
        self.after = [profile, releases, pins]

    def check(self, **changes):
        return compare(self.before, list(map(json.dumps, self.after)), **(self.inputs | changes))

    def test_vps_only_and_read_only(self):
        expected = self.check()
        self.assertEqual(self.calls, [self.base+"catalog.json", self.base+self.a.signed_sha256+".apk",
                                      self.base+"catalog.json"])
        self.assertEqual(expected, self.check())
        self.assertRegex(expected, r"^[a-f0-9]{64}$")

    def test_no_observation_with_invalid_approval(self):
        for change in (dict(review=None), dict(observe=None), dict(inspect=None), dict(decisions=None),
                       dict(source="b"*40), dict(code="2"), dict(version="0.0.2"), dict(decisions=lambda:[]),
                       dict(decisions=lambda:[self.decision]*2), dict(origin="https://github.com/"),
                       dict(review=lambda:replace(self.a, workflow="institution-account-legacy.yml")),
                       dict(review=lambda:replace(self.a, option="other"))):
            with self.assertRaises(ValueError):
                self.check(**change)
        self.assertFalse(self.calls)

    def test_no_stale_approval(self):
        with self.assertRaises(ValueError):
            self.check(review=iter((self.a, None)).__next__)
        with self.assertRaises(ValueError):
            self.check(decisions=iter(([self.decision], [])).__next__)

    def test_reject_catalog_byte_drift_bad_package_or_different_apk(self):
        for values in ((self.catalog+b" ", self.body, self.catalog),
                       (self.catalog, b"bad", self.catalog),
                       (self.catalog, self.body, self.catalog+b" ")):
            seq = iter(values)
            with self.assertRaises(ValueError):
                self.check(observe=lambda url,n:next(seq))
        with self.assertRaises(ValueError):
            self.check(inspect=lambda data,a:False)

    def test_only_the_independent_manual_channel(self):
        p, r, pins = self.after
        channel = p["entries"][-1]["channels"][0]
        for row, key, bad in ((p["entries"][0], "visibility", "private"),
                              (channel, "kind", "github-release"), (channel, "enrollmentSha256", "a"*64),
                              (r["products"]["institution"], "publication", "automatic"),
                              (pins[-1], "PackageId", "io.ecosystem.institution"),
                              (pins[-1], "CertificateSha256", pins[0]["CertificateSha256"]),
                              (pins[-1], "ApprovalOption", "different")):
            old = row[key]
            row[key] = bad
            with self.assertRaisesRegex(ValueError, "additive"):
                self.check()
            row[key] = old
        self.assertFalse(self.calls)
