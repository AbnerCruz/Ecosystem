"""Focused fail-closed tests for verify-release-apk.sh; no Android SDK needed."""
from pathlib import Path
import os
import stat
import subprocess
import tempfile
import unittest
import zipfile
from xml.etree import ElementTree

SCRIPT = Path(__file__).with_name("verify-release-apk.sh")
PROJECT = Path(__file__).parents[1] / "src" / "Hub.Android" / "Hub.Android.csproj"
CERT = "71000BAC4BEFECDE53087225D6C604A9B15C066B3E70A1696AA14565F5D80C7A"


class ReleaseApkVerification(unittest.TestCase):
    def test_release_channel_uses_apksigner_for_v2_signature(self):
        root = ElementTree.parse(PROJECT).getroot()
        values = [node.text for node in root.iter("AndroidUseApkSigner")]
        self.assertEqual(["true"], values)

    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name)
        self.apk = self.root / "candidate.apk"
        with zipfile.ZipFile(self.apk, "w") as archive:
            archive.writestr("AndroidManifest.xml", b"fixture")
            archive.writestr("lib/arm64-v8a/libfixture.so", b"fixture")
        self.cert = self.root / "certificate.sha256"
        self.cert.write_text(CERT.lower() + "\n")
        self.aapt = self.command("aapt2", """#!/bin/sh
cat <<'EOF'
package: name='io.ecosystem.hub' versionCode='1000042' versionName='0.0.1-dev.42'
native-code: 'arm64-v8a'
EOF
""")
        self.analyzer = self.command("apkanalyzer", "#!/bin/sh\necho false\n")
        self.signer = self.command("apksigner", f"""#!/bin/sh
cat <<'EOF'
Verified using v2 scheme (APK Signature Scheme v2): true
Signer #1 certificate SHA-256 digest: {CERT.lower()}
EOF
""")

    def tearDown(self):
        self.temp.cleanup()

    def command(self, name, body):
        path = self.root / name
        path.write_text(body)
        path.chmod(path.stat().st_mode | stat.S_IXUSR)
        return path

    def invoke(self, *, aapt=None, analyzer=None, signer=None, code="1000042"):
        env = os.environ | {
            "AAPT2": str(aapt or self.aapt),
            "APKANALYZER": str(analyzer or self.analyzer),
            "APKSIGNER": str(signer or self.signer),
        }
        return subprocess.run(
            ["bash", str(SCRIPT), str(self.apk), "io.ecosystem.hub",
             "0.0.1-dev.42", code, str(self.cert), "arm64-v8a"],
            text=True, capture_output=True, env=env, timeout=10,
        )

    def test_accepts_exact_release_identity(self):
        result = self.invoke()
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertIn("candidate.apk", result.stdout)

    def test_rejects_identity_version_abi_debug_signature_and_certificate_drift(self):
        cases = {
            "package": self.command("aapt-package", "#!/bin/sh\necho \"package: name='wrong' versionCode='1000042' versionName='0.0.1-dev.42'\"; echo \"native-code: 'arm64-v8a'\"\n"),
            "version": self.command("aapt-version", "#!/bin/sh\necho \"package: name='io.ecosystem.hub' versionCode='1000042' versionName='wrong'\"; echo \"native-code: 'arm64-v8a'\"\n"),
            "abi": self.command("aapt-abi", "#!/bin/sh\necho \"package: name='io.ecosystem.hub' versionCode='1000042' versionName='0.0.1-dev.42'\"; echo \"native-code: 'x86_64'\"\n"),
        }
        for name, aapt in cases.items():
            with self.subTest(name=name):
                self.assertNotEqual(0, self.invoke(aapt=aapt).returncode)
        debug = self.command("debug", "#!/bin/sh\necho true\n")
        self.assertNotEqual(0, self.invoke(analyzer=debug).returncode)
        no_v2 = self.command("no-v2", f"#!/bin/sh\necho 'Verified using v2 scheme (APK Signature Scheme v2): false'; echo 'Signer #1 certificate SHA-256 digest: {CERT.lower()}'\n")
        self.assertNotEqual(0, self.invoke(signer=no_v2).returncode)
        wrong_cert = self.command("wrong-cert", "#!/bin/sh\necho 'Verified using v2 scheme (APK Signature Scheme v2): true'; echo 'Signer #1 certificate SHA-256 digest: 00'\n")
        self.assertNotEqual(0, self.invoke(signer=wrong_cert).returncode)
        multiple = self.command("multiple", f"#!/bin/sh\necho 'Verified using v2 scheme (APK Signature Scheme v2): true'; echo 'Signer #1 certificate SHA-256 digest: {CERT.lower()}'; echo 'Signer #2 certificate SHA-256 digest: {CERT.lower()}'\n")
        self.assertNotEqual(0, self.invoke(signer=multiple).returncode)

    def test_rejects_invalid_or_mismatched_version_code(self):
        self.assertNotEqual(0, self.invoke(code="0").returncode)
        self.assertNotEqual(0, self.invoke(code="1000043").returncode)


if __name__ == "__main__":
    unittest.main()
