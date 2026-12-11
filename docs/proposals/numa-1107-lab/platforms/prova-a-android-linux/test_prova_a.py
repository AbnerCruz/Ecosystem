"""Testes de pré-voo/oráculo do runner. Não são a jornada Android/Linux."""
from importlib.util import module_from_spec, spec_from_file_location
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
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

    def test_queued_prefix_after_reconnect_does_not_replace_baseline(self):
        prefix = dict(self.edit, revision="r-mid", body="base\nedi")
        self.assertEqual(("same", "r2"), self.observe([self.initial, prefix, self.edit], after=True))

    def test_same_queued_prefix_before_reconnect_rejects_wrong_isolation(self):
        prefix = dict(self.edit, revision="r-mid", body="base\nedi")
        with self.assertRaisesRegex(RuntimeError, "antes de reconectar"):
            runner.assert_records([self.initial, prefix], "base", "edited",
                                  after=False, original=("same", "r1"))

    def test_full_edit_must_still_be_current_and_preserve_note_identity(self):
        later = dict(self.edit, revision="r3", body="unexpected overwrite")
        swapped = dict(self.edit, recordId="another", revision="r-mid", body="base\nedi")
        for rows in [[self.initial, self.edit, later], [self.initial, swapped, self.edit]]:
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

class EvidenceTests(unittest.TestCase):
    def setUp(self):
        self.sha = "c" * 40
        self.hashes = {name: v * 64 for name, v in zip(runner.ARTIFACTS, "abc")}
        self.manifest = {"format": runner.MANIFEST_FORMAT, "source_sha": self.sha,
                         "artifacts_sha256": self.hashes}

    def test_self_report_cannot_upgrade_scope_and_human_check_is_not_automated(self):
        data = runner.evidence_index(self.sha, self.hashes)
        runner.record_ui_attestation(data, "android", "edited")
        runner.record_ui_attestation(data, "linux", "visible")
        self.assertEqual("operator_reported_only", data["origin"]["status"])
        runner.complete_notes_lab(data)
        self.assertEqual("passed_notes_lab_only", data["outcome"])
        self.assertEqual("partial_notes_lab_only", data["evidence_level"])
        self.assertIs(False, data["proof_a_integral"])
        self.assertEqual([], data["automated"])
        self.assertEqual("not_attempted", data["captures"]["linux"]["status"])
        self.assertEqual(["android", "linux"], [a["platform"] for a in data["ui_operator_attestations"]])
        self.assertTrue(all(a["method"] == "operator_enter_after_prompt_not_automated"
                            for a in data["ui_operator_attestations"]))

    def test_manifest_must_bind_sha_and_all_hashes_but_never_upgrades_scope(self):
        matches = runner.evidence_index(self.sha, self.hashes, self.manifest)
        self.assertEqual("matches_unsigned_local_build_manifest", matches["origin"]["status"])
        runner.complete_notes_lab(matches)
        self.assertIs(False, matches["proof_a_integral"])
        with self.assertRaises(ValueError):
            runner.evidence_index("d" * 40, self.hashes, self.manifest)
        for key in self.hashes:
            with self.subTest(key=key), self.assertRaises(ValueError):
                runner.evidence_index(self.sha, dict(self.hashes, **{key: "0" * 64}), self.manifest)

    def test_missing_linux_capture_is_explicit_and_creates_no_file(self):
        with tempfile.TemporaryDirectory() as temp, patch.object(runner, "cmd") as call:
            target = Path(temp) / "capture.png"
            result = runner.capture_linux_window(789, target, {})
            self.assertEqual({"status": "unavailable_x11_tools_or_display"}, result)
            self.assertFalse(target.exists())
            call.assert_not_called()

    def test_only_capture_single_window_bound_to_launched_pid(self):
        with tempfile.TemporaryDirectory() as temp, patch.object(runner.shutil, "which", return_value="/tools/available"), \
             patch.object(runner, "cmd", side_effect=[b"81\n", b"_NET_WM_PID(CARDINAL) = 789\n", runner.PNG]) as call:
            target = Path(temp) / "exact.png"
            result = runner.capture_linux_window(789, target, {"DISPLAY": ":42"})
            self.assertEqual("captured_app_window", result["status"])
            self.assertEqual(runner.sha256(target), result["sha256"])
            self.assertEqual(("import", "-window", "81", "png:-"), call.call_args.args)

    def test_wrong_linux_window_pid_is_never_captured(self):
        with tempfile.TemporaryDirectory() as temp, patch.object(runner.shutil, "which", return_value="/tools/available"), \
             patch.object(runner, "cmd", side_effect=[b"81\n", b"_NET_WM_PID(CARDINAL) = 34\n"]) as call:
            target = Path(temp) / "not-ours.png"
            result = runner.capture_linux_window(789, target, {"DISPLAY": ":42"})
            self.assertEqual("unavailable_unambiguous_app_window", result["status"])
            self.assertFalse(target.exists())
            self.assertEqual(2, call.call_count)

    def test_window_listing_fallback_needs_explicit_isolated_display(self):
        def which(tool):
            return "" if tool == "xdotool" else f"/tools/{tool}"
        with tempfile.TemporaryDirectory() as temp, patch.object(runner.shutil, "which", side_effect=which):
            target = Path(temp) / "fallback.png"
            with patch.object(runner, "cmd") as call:
                self.assertEqual("unavailable_x11_tools_or_display",
                                 runner.capture_linux_window(789, target, {"DISPLAY": ":42"})["status"])
                call.assert_not_called()
            with patch.object(runner, "cmd", side_effect=[b"  0x89 our window\n",
                                                          b"_NET_WM_PID(CARDINAL) = 789\n", runner.PNG]) as call:
                self.assertEqual("captured_app_window",
                                 runner.capture_linux_window(789, target, {"DISPLAY": ":42"}, isolated=True)["status"])
                self.assertEqual(("import", "-window", "0x89", "png:-"), call.call_args.args)


if __name__ == "__main__":
    unittest.main()
