"""Offline CLI tests. Android tools are stubs, the input is not an APK."""
import copy
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest

HUB = Path(__file__).resolve().parents[1]
VERIFIER = HUB / "tools/verify_pilot_apk.py"
DEV_RECORD = VERIFIER.with_name("hub-dev.keystore.sha256")
PACKAGE = "io.ecosystem.hub.pilot"
HOST = "fixture.invalid.ts.net"
PIN = "1a" * 32
OTHER = "2b" * 32
DAL_PIN = ":".join(["1A"] * 32)
RELATION = "delegate_permission/common.handle_all_urls"


class PilotArtifactTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.apk = self.root / "dummy.input"
        self.apk.write_bytes(b"not an APK")
        self.verifier = VERIFIER
        self.manifest = f"""<manifest xmlns:android="http://schemas.android.com/apk/res/android"
                package="{PACKAGE}">
            <application android:debuggable="false">
                <activity android:name="{PACKAGE}.AccountReturnActivity" android:exported="true">
                    <intent-filter android:autoVerify="true">
                        <action android:name="android.intent.action.VIEW"/>
                        <category android:name="android.intent.category.DEFAULT"/>
                        <category android:name="android.intent.category.BROWSABLE"/>
                        <data android:scheme="https" android:host="{HOST}"
                              android:path="/hub/account/callback"/>
                    </intent-filter>
                </activity>
            </application>
        </manifest>"""
        self.signer = f"Number of signers: 1\nSigner #1 certificate SHA-256 digest: {PIN}\n"
        self.statement = {"relation": [RELATION], "target": {
            "namespace": "android_app", "package_name": PACKAGE,
            "sha256_cert_fingerprints": [DAL_PIN]}}

    def check(self, reason, *, manifest=None, signer=None, package=PACKAGE, pin=PIN,
              statements=None, tool_failure=False, origin=HOST):
        path = self.root / origin / ".well-known/assetlinks.json"
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(json.dumps(statements if statements is not None else [self.statement]))
        for name, responses in {
                "apksigner": {"verify --verbose --print-certs": signer or self.signer},
                "apkanalyzer": {"manifest print": manifest or self.manifest,
                                "manifest application-id": package}}.items():
            stub = self.root / name
            stub.write_text(
                f"#!{sys.executable}\nimport sys\n"
                f"assert sys.argv[-1] == {str(self.apk)!r}\n"
                f"print({responses!r}[' '.join(sys.argv[1:-1])])\n"
                f"if {tool_failure and name == 'apksigner'}: sys.exit(1)\n")
            stub.chmod(0o700)
        run = subprocess.run(
            [sys.executable, "-B", str(self.verifier), str(self.apk),
             "--host", HOST, "--cert-sha256", pin, "--assetlinks-root", str(self.root)],
            env={"PATH": str(self.root)}, capture_output=True, text=True)
        ok = reason is None
        self.assertEqual(run.returncode, 0 if ok else 1, run.stderr)
        self.assertEqual(run.stderr, "")
        self.assertNotIn(HOST, run.stdout)
        result = json.loads(run.stdout)
        self.assertEqual(result["static_match"], ok)
        self.assertEqual(result["device_verification"], "not_checked")
        self.assertEqual(result.get("reason"), reason)
        if ok:
            self.assertEqual(result["package"], PACKAGE)
            self.assertEqual(result["certificate_sha256"], PIN.upper())
            self.assertEqual(result["apk_sha256"], hashlib.sha256(self.apk.read_bytes()).hexdigest())

    def test_matches_only_static_evidence(self):
        self.check(None)

    def test_certificate_requires_success_and_one_approved_signer(self):
        self.check("apksigner_failed", tool_failure=True)
        self.check("signer_certificate", signer=self.signer.replace(PIN, OTHER))
        self.check("signer_count", signer=self.signer + f"Signer #2 certificate SHA-256 digest: {OTHER}\n")
        self.check("signer_count", signer=self.signer.replace("signers: 1", "signers: 2"))
        self.check("signer_count", signer="Not a digest\n")

    def test_rejects_the_versioned_public_development_fingerprint(self):
        fingerprint = DEV_RECORD.read_text(encoding="ascii").rstrip("\r\n")
        self.statement["target"]["sha256_cert_fingerprints"] = [fingerprint]
        dev_pin = fingerprint.replace(":", "")
        self.check("development_certificate", pin=dev_pin,
                   signer=self.signer.replace(PIN, dev_pin))

    def test_missing_invalid_or_changed_public_record(self):
        # Exercise a disposable sibling file, without changing the repository or adding an override.
        self.verifier = self.root / VERIFIER.name
        shutil.copyfile(VERIFIER, self.verifier)
        record = self.root / DEV_RECORD.name
        self.check("development_record")
        for value in ("", "invalid", DAL_PIN[:-1], DAL_PIN + "\n" + DAL_PIN):
            with self.subTest(length=len(value)):
                record.write_text(value, encoding="ascii")
                self.check("development_record")
        record.write_text(DAL_PIN.lower() + "\n", encoding="ascii")
        self.check("development_certificate")

    def test_package_and_return_filter(self):
        self.check("application_id", package="io.ecosystem.hub")
        for original, changed, reason in [
            (f'package="{PACKAGE}"', 'package="io.ecosystem.hub"', "manifest_package"),
            ("AccountReturnActivity", "AnotherActivity", "return_activity"),
            ('exported="true"', 'exported="false"', "return_visibility"),
            ('autoVerify="true"', 'autoVerify="false"', "auto_verify"),
            ("BROWSABLE", "OTHER", "categories"),
            ("action.VIEW", "action.SEND", "view_action"),
            ('scheme="https"', 'scheme="http"', "return_uri"),
            (HOST, "other.invalid.ts.net", "return_uri"),
            ("/hub/account/callback", "/wrong", "return_uri"),
            ("android:path=", "android:pathPrefix=", "return_uri"),
            ('debuggable="false"', 'debuggable="true"', "application"),
            ("</intent-filter>", '<data android:scheme="http"/></intent-filter>', "return_uri")]:
            with self.subTest(change=changed):
                self.assertIn(original, self.manifest)
                self.check(reason, manifest=self.manifest.replace(original, changed))

    def test_relation_package_and_certificate_must_match_together(self):
        for field, value in [("namespace", "web"), ("package_name", "io.ecosystem.hub"),
                             ("sha256_cert_fingerprints", [":".join(["2B"] * 32)]),
                             ("sha256_cert_fingerprints", DAL_PIN)]:
            wrong = copy.deepcopy(self.statement)
            wrong["target"][field] = value
            reason = "assetlinks_certificate" if field.startswith("sha256") else "assetlinks_relation"
            self.check(reason, statements=[wrong, dict(self.statement, relation=["unrelated"])])
        self.check("assetlinks_format", statements=[dict(self.statement, relation=RELATION)])
        self.check("assetlinks_relation", statements=[])

    def test_dynamic_rules_cannot_be_certified_by_static_match(self):
        rules = {"dynamic_app_link_components": [{"/": "/hub/account/callback", "exclude": True}]}
        self.statement["relation_extensions"] = {RELATION: rules}
        self.check("unsupported_relation_rules")

    def test_other_host_copy_does_not_count(self):
        self.check("missing_assetlinks", origin="another.invalid.ts.net")


if __name__ == "__main__":
    unittest.main()
