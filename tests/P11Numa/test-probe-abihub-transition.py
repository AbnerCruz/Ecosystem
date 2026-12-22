"""Pure parsing and decision tests. No adb executable is called."""
from pathlib import Path
import runpy
import unittest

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


if __name__ == "__main__":
    unittest.main()
