"""Testes de pré-voo/oráculo do runner. Não são a jornada Android/Linux."""
from importlib.util import module_from_spec, spec_from_file_location
from pathlib import Path
import tempfile
import unittest
import zipfile

spec = spec_from_file_location("runner", Path(__file__).with_name("prova-a-android-linux.py"))
runner = module_from_spec(spec)
spec.loader.exec_module(runner)


class ProofOracleTests(unittest.TestCase):
    def setUp(self):
        self.initial = dict(recordId="same", revision="r1", author="android-lab", body="base")
        self.edit = dict(recordId="same", revision="r2", author="android-lab", body="base\nedited")

    def observe(self, rows, after):
        return runner.assert_records(rows, "base", "edited", after=after,
                                     original=("same", "r1") if after else None)

    def test_before_accepts_only_original(self):
        self.observe([self.initial], after=False)
        with self.assertRaisesRegex(RuntimeError, "antes da reconexão"):
            self.observe([self.initial, self.edit], after=False)

    def test_after_requires_edition_same_identity_and_android_author(self):
        self.assertEqual(("same", "r2"), self.observe([self.initial, self.edit], after=True))
        for rows in [[self.initial], [self.initial, self.edit, self.edit],
                     [self.initial, dict(self.edit, recordId="different")],
                     [self.initial, dict(self.edit, revision="r1")],
                     [self.initial, dict(self.edit, author="linux-lab")]]:
            with self.subTest(rows=rows), self.assertRaises(RuntimeError):
                self.observe(rows, after=True)

    def test_no_baseline_or_unattributed_baseline_is_incomplete(self):
        for rows in [[], [dict(self.initial, author=None)]]:
            with self.subTest(rows=rows), self.assertRaises(RuntimeError):
                self.observe(rows, after=False)

    def test_preflight_requires_x86_64_native_libraries(self):
        with tempfile.TemporaryDirectory() as temp:
            apk = Path(temp) / "test.apk"
            with zipfile.ZipFile(apk, "w") as z:
                z.writestr("lib/arm64-v8a/libmonodroid.so", b"not a genuine APK")
            with self.assertRaisesRegex(RuntimeError, "x86_64"):
                runner.verify_apk(apk)
            with zipfile.ZipFile(apk, "a") as z:
                z.writestr("lib/x86_64/libmonodroid.so", b"not a genuine APK")
            runner.verify_apk(apk)


if __name__ == "__main__":
    unittest.main()
