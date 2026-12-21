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
Number of signers: 1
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

    def range_signer(self, *, normal=(CERT.lower(),), api27=(CERT,), v2="true",
                     normal_exit=0, api27_exit=0, normal_block=None, api27_block=None):
        def certs(digests):
            lines = [f"Number of signers: {len(digests)}"]
            lines.extend(f"Signer #{i} certificate SHA-256 digest: {digest}"
                         for i, digest in enumerate(digests, 1))
            return "\n".join(lines)

        return self.command("range-signer", f"""#!/bin/sh
apk=$(dirname "$0")/candidate.apk
case "$*" in
  version) echo 0.9 ;;
  "verify --verbose --print-certs $apk")
    cat <<'EOF'
Verified using v2 scheme (APK Signature Scheme v2): false
Verified using v3 scheme (APK Signature Scheme v3): true
{certs(normal) if normal_block is None else normal_block}
EOF
    exit {normal_exit} ;;
  "verify --verbose --print-certs --min-sdk-version 27 --max-sdk-version 27 $apk")
    cat <<'EOF'
Verified using v2 scheme (APK Signature Scheme v2): {v2}
{certs(api27) if api27_block is None else api27_block}
EOF
    exit {api27_exit} ;;
  *) exit 64 ;;
esac
""")

    def test_build_tools_37_single_signer(self):
        # Actual --verbose --print-certs labels on minSdk 29 with v2 + v3.
        normal = f"Number of signers: 1\nV3.0 Signer: certificate SHA-256 digest: {CERT.lower()}"
        api27 = f"Number of signers: 1\nV2 Signer: certificate SHA-256 digest: {CERT}"
        result = self.invoke(signer=self.range_signer(normal_block=normal, api27_block=api27))
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertIn("candidate.apk", result.stdout)

        for first, second in (
            (normal.replace("V3.0 Signer:", "Source Stamp Signer:"), api27),
            (normal.replace("V3.0 Signer:", "Other Signer:"), api27),
            (normal.replace("V3.0 Signer:", "V2 Signer:"), api27),
            (normal.splitlines()[1], api27),
            (normal.replace("signers: 1", "signers: 2"), api27),
            (normal + "\n" + api27.splitlines()[1], api27),
            (normal, api27.replace("signers: 1", "signers: 0")),
            (normal, normal),
            (normal, api27.replace(CERT, "0" * 64)),
        ):
            with self.subTest(first=first, second=second):
                signer = self.range_signer(normal_block=first, api27_block=second)
                result = self.invoke(signer=signer)
                self.assertEqual(5, result.returncode, result.stderr)
                self.assertEqual("", result.stdout)

    def test_accepts_v3_when_api27_independently_verifies_v2(self):
        result = self.invoke(signer=self.range_signer())
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertIn("candidate.apk", result.stdout)

    def test_requires_successful_normal_and_api27_verification(self):
        for options in (dict(v2="false"), dict(v2="true-ish"),
                        dict(normal_exit=1), dict(api27_exit=1)):
            with self.subTest(options=options):
                result = self.invoke(signer=self.range_signer(**options))
                self.assertNotEqual(0, result.returncode)
                self.assertEqual("", result.stdout)

    def test_requires_one_approved_signer_in_both_ranges(self):
        for scope in ("normal", "api27"):
            for digests in ((), (CERT, CERT), ("0" * 64,)):
                with self.subTest(scope=scope, digests=digests):
                    signer = self.range_signer(**{scope: digests})
                    result = self.invoke(signer=signer)
                    self.assertEqual(5, result.returncode, result.stderr)
                    self.assertEqual("", result.stdout)

    def test_signer_diagnostics_are_scoped_and_redacted(self):
        signer = self.command("labels", f"""#!/bin/sh
if [ "$1" = version ]; then echo 0.9; exit 0; fi
echo 'private verifier trace' >&2
cat <<'EOF'
Number of signers: 1
Signer #1 certificate DN: CN=private
Signer (minSdkVersion=33, maxSdkVersion=2147483647) certificate SHA-256 digest: {CERT}
Source Stamp Signer certificate SHA-256 digest: {CERT}
private label certificate SHA-256 digest: {CERT}
Signer #1 public key SHA-256 digest: {CERT}
EOF
""")
        result = self.invoke(signer=signer)
        self.assertEqual(5, result.returncode)
        self.assertEqual("", result.stdout)
        self.assertEqual([
            "Expected exactly one APK signer",
            "apksigner=0.9 pass=normal verify_rc=0",
            "Number of signers: 1",
            "certificate SHA-256: total=3 signer#1=0 other-numbered=0 sdk=1 stamp=1 other=1",
        ], result.stderr.splitlines())

        result = self.invoke(signer=self.range_signer(api27=(CERT, CERT)))
        self.assertEqual(5, result.returncode)
        self.assertEqual("", result.stdout)
        self.assertEqual([
            "Expected exactly one APK signer",
            "apksigner=0.9 pass=API27 verify_rc=0",
            "Number of signers: 2",
            "certificate SHA-256: total=2 signer#1=1 other-numbered=1 sdk=0 stamp=0 other=0",
        ], result.stderr.splitlines())

    def test_verifier_error_keeps_status_and_discards_unstructured_output(self):
        signer = self.command("error", """#!/bin/sh
if [ "$1" = version ]; then echo '0.9 /private'; exit 0; fi
echo 'Number of signers: 1 /private'
echo 'private verifier error' >&2
exit 17
""")
        result = self.invoke(signer=signer)
        self.assertEqual(17, result.returncode)
        self.assertEqual("", result.stdout)
        self.assertEqual([
            "apksigner=unavailable pass=normal verify_rc=17",
            "Number of signers: unavailable",
            "certificate SHA-256: total=0 signer#1=0 other-numbered=0 sdk=0 stamp=0 other=0",
        ], result.stderr.splitlines())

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
        no_v2 = self.command("no-v2", f"#!/bin/sh\necho 'Verified using v2 scheme (APK Signature Scheme v2): false'; echo 'Number of signers: 1'; echo 'Signer #1 certificate SHA-256 digest: {CERT.lower()}'\n")
        self.assertNotEqual(0, self.invoke(signer=no_v2).returncode)
        wrong_cert = self.command("wrong-cert", "#!/bin/sh\necho 'Verified using v2 scheme (APK Signature Scheme v2): true'; echo 'Number of signers: 1'; echo 'Signer #1 certificate SHA-256 digest: 00'\n")
        self.assertNotEqual(0, self.invoke(signer=wrong_cert).returncode)
        multiple = self.command("multiple", f"#!/bin/sh\necho 'Verified using v2 scheme (APK Signature Scheme v2): true'; echo 'Number of signers: 1'; echo 'Signer #1 certificate SHA-256 digest: {CERT.lower()}'; echo 'Signer #2 certificate SHA-256 digest: {CERT.lower()}'\n")
        self.assertNotEqual(0, self.invoke(signer=multiple).returncode)

    def test_rejects_invalid_or_mismatched_version_code(self):
        self.assertNotEqual(0, self.invoke(code="0").returncode)
        self.assertNotEqual(0, self.invoke(code="1000043").returncode)


if __name__ == "__main__":
    unittest.main()
