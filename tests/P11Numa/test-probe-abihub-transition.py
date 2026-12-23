"""Pure parsing and decision tests. No adb executable is called."""
from argparse import Namespace
import hashlib
from pathlib import Path
import runpy
import unittest
import zipfile

PROBE = runpy.run_path(str(Path(__file__).with_name("probe-abihub-transition.py")))
Refused = PROBE["Refused"]
BETA = PROBE["BETA"]
PATH = f"/data/app/~~fixture==/{BETA}-local==/base.apk"
HASH = "1" * 64


class TransitionProbe(unittest.TestCase):
    def test_same_family_increasing_code(self):
        release = f"package: name='{BETA}' versionCode='2000081' versionName='2.0.0-beta.81'"
        verify = PROBE["verify_update_version"]
        self.assertEqual(("2000081", "2.0.0-beta.81"), verify(release, 2000079))
        with self.assertRaises(Refused):
            verify(release, 2000081)
        for bad in (release.replace(BETA, "org.example.other"), release.replace("-beta.81", ""),
                    release + "\napplication-debuggable"):
            with self.subTest(bad=bad), self.assertRaises(Refused):
                verify(bad, 2000079)

    def test_reads_single_fixed_package_and_refuses_bad_digest(self):
        def check(paths, checksum):
            calls = []

            def shell(*command):
                calls.append(command)
                return next(paths) if command == ("pm", "path", BETA) else checksum

            PROBE["check_installed"](shell, BETA, HASH)
            return calls

        package = f"package:{PATH}\r\n"
        self.assertEqual([("pm", "path", BETA), ("sha256sum", PATH), ("pm", "path", BETA)],
                         check(iter([package, package]), f"{HASH}  {PATH}\n"))
        for paths, checksum in (
            ([package], f"{'0' * 64}  {PATH}"),
            ([package + package], f"{HASH}  {PATH}"),
            ([package, package.replace("fixture", "replaced")], f"{HASH}  {PATH}"),
            ([package.replace("/~~fixture==/", "/../")], f"{HASH}  {PATH}"),
            ([package.replace(BETA, "org.example.other")], f"{HASH}  {PATH}"),
        ):
            with self.subTest(paths=paths), self.assertRaises(Refused):
                check(iter(paths), checksum)


class AccountUpdate(unittest.TestCase):
    def setUp(self):
        verifier = runpy.run_path(str(Path(__file__).with_name("test-verify-apk.py")))
        fixture = verifier["VerifyApk"]()
        fixture.setUp()
        self.addCleanup(fixture.doCleanups)
        self.fixture = fixture
        self.signing = verifier["SIGNING"]
        self.package = verifier["PACKAGE"]
        newer = fixture.root / "next.apk"
        newer.write_bytes(b"opaque next fixture")
        for tool in ("aapt2", "apkanalyzer", "apksigner"):
            path = fixture.root / tool
            script = path.read_text().replace(
                'assert apk.name == "fixture.apk" and apk.read_bytes() == b"opaque apk fixture"',
                'assert apk.name in ("fixture.apk", "next.apk")',
            ).replace('output + ".out"', '("next-" if apk.name == "next.apk" else "") + output + ".out"')
            path.write_text(script)
        for name in ("aapt2", "apksigner", "print", "debuggable"):
            result = (fixture.root / f"{name}.out").read_text()
            if name == "aapt2":
                result = result.replace("versionCode='9'", "versionCode='10'").replace("1.2.3-pilot", "1.2.4-pilot")
            fixture.fixture_output("next-" + name, result)

        def sha(path):
            return hashlib.sha256(path.read_bytes()).hexdigest()

        self.args = Namespace(profile=fixture.profile, apk=newer, numa_sha256=sha(newer), version_code="10",
                              version_name="1.2.4-pilot", previous_apk=fixture.apk,
                              previous_sha256=sha(fixture.apk), previous_version_code="9",
                              previous_version_name="1.2.3-pilot", beta_sha256=HASH,
                              profile_sha256=sha(fixture.profile), assetlinks=str(fixture.dal),
                              assetlinks_origin=f"https://{verifier['HOST']}", assetlinks_sha256=sha(fixture.dal),
                              **{name: str(fixture.root / name) for name in ("aapt2", "apksigner", "apkanalyzer")})

    def test_account_install_requires_the_two_signed_profiles_and_android_verification(self):
        args = self.args
        sync = b"https://sync.example/|test-instance\n"
        args.sync_sha256 = hashlib.sha256(sync).hexdigest()
        with zipfile.ZipFile(args.apk, "w") as apk:
            apk.write(args.profile, "assets/numa/NumaAndroid.profile")
            apk.writestr("assets/numa/NumaSync.profile", sync)
        args.numa_sha256 = hashlib.sha256(args.apk.read_bytes()).hexdigest()
        package_path = f"/data/app/~~fixture==/{self.package}-local==/base.apk"
        host = args.assetlinks_origin.split("//")[1]
        states = f"  {host}: verified\n"

        def shell(*command):
            return {("pm", "path", self.package): f"package:{package_path}\n",
                    ("pm", "get-app-links", self.package): states,
                    ("sha256sum", package_path): f"{args.numa_sha256}  {package_path}\n"}[command]

        check = PROBE["installed_record"]
        evidence = check(args, shell)
        self.assertEqual((args.numa_sha256, args.sync_sha256, host),
                         (evidence["apk"], evidence["NumaSync.profile"], evidence["verified"]))
        for states in (f"{host}: selected", "other.example: verified", f"{host}: verified\n{host}: none"):
            with self.subTest(state=states), self.assertRaisesRegex(Refused, "App Link"):
                check(args, shell)
        args.sync_sha256 = "f" * 64
        with self.assertRaisesRegex(Refused, "NumaSync.profile"):
            check(args, self.fail)

    def test_verifies_both_artifacts_and_installed_before_and_after(self):
        current = self.args.previous_sha256
        checked = []

        def shell(*command):
            path = f"/data/app/~~fixture==/{self.package if command[-1] == self.package else BETA}-local==/base.apk"
            if command[:2] == ("pm", "path"):
                return f"package:{path}\n"
            self.assertEqual("sha256sum", command[0])
            digest = current if self.package in command[1] else HASH
            checked.append(digest)
            return f"{digest}  {command[1]}\n"

        def confirm():
            nonlocal current
            self.assertEqual([HASH, self.args.previous_sha256], checked)
            current = self.args.numa_sha256
            return True

        PROBE["check_account_update"](self.args, shell, confirm)
        self.assertEqual([HASH, self.args.previous_sha256, HASH, self.args.numa_sha256], checked)

    def test_refuses_downgrade_identical_hash_and_wrong_signer_before_touching_adb(self):
        def unexpected(*_):
            self.fail("Refused candidates must not invoke a device or prompt")

        for candidate in (Namespace(**(vars(self.args) | {"version_code": "8"})),
                          Namespace(**(vars(self.args) | {"numa_sha256": self.args.previous_sha256}))):
            with self.subTest(code=candidate.version_code, sha=candidate.numa_sha256), self.assertRaises(Refused):
                PROBE["check_account_update"](candidate, unexpected, unexpected)
        self.fixture.fixture_output("next-apksigner", self.signing.replace("a1" * 32, "b2" * 32))
        with self.assertRaisesRegex(Refused, "static verification"):
            PROBE["check_account_update"](self.args, unexpected, unexpected)


if __name__ == "__main__":
    unittest.main()
