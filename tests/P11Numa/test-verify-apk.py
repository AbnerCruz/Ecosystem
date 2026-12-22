"""Static preflight controls using deterministic output from Android CLI substitutes."""
import hashlib
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

VERIFIER = Path(__file__).with_name("verify-apk.py").resolve()
PACKAGE = "org.example.numa"
CERTIFICATE = "A1" * 32
HOST = "account.example"
CALLBACK = "/numa/account/callback"
MANIFEST = f"""<manifest xmlns:android="http://schemas.android.com/apk/res/android">
  <uses-permission android:name="android.permission.ACCESS_NETWORK_STATE"/>
  <application><activity android:name="urbe.androidhost.NumaReturnActivity" android:exported="true">
    <intent-filter android:autoVerify="true">
      <action android:name="android.intent.action.VIEW"/>
      <category android:name="android.intent.category.DEFAULT"/>
      <category android:name="android.intent.category.BROWSABLE"/>
      <data android:scheme="https" android:host="{HOST}" android:path="{CALLBACK}"/>
    </intent-filter>
  </activity></application>
</manifest>"""
BADGING = f"package: name='{PACKAGE}' versionCode='9' versionName='1.2.3-pilot'"
SIGNING = f"Number of signers: 1\nSigner #1 certificate SHA-256 digest: {CERTIFICATE.lower()}"
CLI = """#!/usr/bin/env python3
from pathlib import Path
import sys
tool = Path(sys.argv[0])
arguments = {
    "aapt2": ["dump", "badging"],
    "apksigner": ["verify", "--verbose", "--print-certs"],
    "apkanalyzer": ["manifest", sys.argv[2]],
}[tool.name]
assert sys.argv[1:-1] == arguments
apk = Path(sys.argv[-1])
assert apk.name == "fixture.apk" and apk.read_bytes() == b"opaque apk fixture"
output = sys.argv[2] if tool.name == "apkanalyzer" else tool.name
print(tool.with_name(output + ".out").read_text())
"""


class VerifyApk(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.apk = self.root / "fixture.apk"
        self.apk.write_bytes(b"opaque apk fixture")
        self.profile = self.root / "NumaAndroid.profile"
        self.profile.write_text(
            f"{PACKAGE}|{CERTIFICATE}|https://{HOST}/realms/eco|example-numa|example-sync|{HOST}|{CALLBACK}\n"
        )
        self.dal = self.root / "assetlinks.json"
        self.write_dal(CERTIFICATE)
        for tool in ("aapt2", "apkanalyzer", "apksigner"):
            path = self.root / tool
            path.write_text(CLI)
            path.chmod(0o700)
        for name, content in (("aapt2", BADGING), ("apksigner", SIGNING),
                              ("print", MANIFEST), ("debuggable", "false")):
            self.fixture_output(name, content)

    def fixture_output(self, name, content):
        (self.root / f"{name}.out").write_text(content)

    def write_dal(self, cert):
        formatted = ":".join(cert[index:index+2] for index in range(0, len(cert), 2))
        self.dal.write_text(json.dumps([{
            "relation": ["delegate_permission/common.handle_all_urls"],
            "target": {"namespace": "android_app", "package_name": PACKAGE,
                       "sha256_cert_fingerprints": [formatted]},
        }]))

    def verify(self, origin=f"https://{HOST}", dal_sha=None):
        return subprocess.run(
            [sys.executable, str(VERIFIER), str(self.profile), str(self.apk),
             "--profile-sha256", hashlib.sha256(self.profile.read_bytes()).hexdigest(),
             "--version-name", "1.2.3-pilot", "--version-code", "9",
             "--assetlinks", str(self.dal), "--assetlinks-origin", origin,
             "--assetlinks-sha256", dal_sha or hashlib.sha256(self.dal.read_bytes()).hexdigest(),
             "--aapt2", str(self.root / "aapt2"), "--apksigner", str(self.root / "apksigner"),
             "--apkanalyzer", str(self.root / "apkanalyzer")],
            text=True, capture_output=True, timeout=10,
        )

    def test_accepts_only_matching_metadata_and_prints_artifact_hash(self):
        result = self.verify()
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertIn(hashlib.sha256(self.apk.read_bytes()).hexdigest(), result.stdout)

    def test_accepts_the_exact_v3_signer_label_observed_in_build_tools_37(self):
        self.fixture_output("apksigner", SIGNING.replace("Signer #1 certificate", "V3.0 Signer: certificate"))
        result = self.verify()
        self.assertEqual(0, result.returncode, result.stderr)

    def test_rejects_package_version_debug_and_signing_mismatches(self):
        for name, approved, altered in (
            ("aapt2", BADGING, BADGING.replace(PACKAGE, "org.example.other")),
            ("aapt2", BADGING, BADGING.replace("versionCode='9'", "versionCode='8'")),
            ("aapt2", BADGING, BADGING.replace("1.2.3-pilot", "1.2.2-pilot")),
            ("debuggable", "false", "true"),
            ("apksigner", SIGNING, SIGNING.replace(CERTIFICATE.lower(), "b2" * 32)),
            ("apksigner", SIGNING, SIGNING.replace("signers: 1", "signers: 2")),
            ("apksigner", SIGNING, SIGNING.replace("Signer #1", "Source Stamp Signer")),
        ):
            with self.subTest(name=name, altered=altered):
                self.fixture_output(name, altered)
                self.assertNotEqual(0, self.verify().returncode)
                self.fixture_output(name, approved)

    def test_rejects_missing_or_version_limited_network_observation(self):
        permission = '<uses-permission android:name="android.permission.ACCESS_NETWORK_STATE"/>'
        for altered in (MANIFEST.replace(permission, ""),
                        MANIFEST.replace(permission, permission.replace("/>", ' android:maxSdkVersion="32"/>'))):
            with self.subTest(manifest=altered):
                self.fixture_output("print", altered)
                self.assertIn("ACCESS_NETWORK_STATE", self.verify().stderr)

    def test_rejects_wrong_callback_and_dal_receipt(self):
        for altered in (MANIFEST.replace(HOST, "other.example"),
                        MANIFEST.replace('android:path=', 'android:pathPrefix='),
                        MANIFEST.replace('android:autoVerify="true"', 'android:autoVerify="false"')):
            self.fixture_output("print", altered)
            self.assertIn("Manifest", self.verify().stderr)
        self.fixture_output("print", MANIFEST)
        self.assertIn("origin", self.verify(origin="https://other.example").stderr)
        self.assertIn("bytes", self.verify(dal_sha="0" * 64).stderr)
        self.write_dal("B2" * 32)
        self.assertIn("certificate", self.verify().stderr)


if __name__ == "__main__":
    unittest.main()
