"""Regression tests for the atomic native Numa/Urbe release gate."""
import hashlib
import importlib.util
import json
from pathlib import Path
import struct
import tempfile
import tarfile
import unittest
import zipfile


ROOT = Path(__file__).resolve().parents[2]
TOOL = ROOT / "apps/urbe/csharp/tools/verify-native-release.py"
WORKFLOW = ROOT / ".github/workflows/urbe-csharp-mobile-release.yml"
spec = importlib.util.spec_from_file_location("verify_native_release", TOOL)
release = importlib.util.module_from_spec(spec)
spec.loader.exec_module(release)

VERSION = "2.0.0-beta.80"
TAG = "urbe-csharp-v" + VERSION
SOURCE = "a" * 40
CERTIFICATE = "B" * 64


def write_zip(path, entries):
    with zipfile.ZipFile(path, "w") as archive:
        for name, payload in entries.items():
            archive.writestr(name, payload)


def pe_x64():
    image = bytearray(0x5A)
    image[:2] = b"MZ"
    struct.pack_into("<I", image, 0x3C, 0x40)
    struct.pack_into("<4sHHIIIHHH", image, 0x40, b"PE\x00\x00", 0x8664,
                     1, 0, 0, 0, 0xF0, 0x22, 0x20B)
    return bytes(image)


class NativeReleaseTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.directory = Path(self.tmp.name)
        self.apk = self.directory / f"Urbe-CSharp-{VERSION}-Android.apk"
        self.windows = self.directory / f"Urbe-CSharp-{VERSION}-Windows-x64.zip"
        self.linux = self.directory / f"Urbe-CSharp-{VERSION}-Linux-x64.tar.gz"
        write_zip(self.apk, {"lib/arm64-v8a/libSkiaSharp.so": b"skia"})
        write_zip(self.windows, {"Urbe.exe": pe_x64(), "Nativo.dll": b"dll"})
        self._checksum(self.apk, "SHA256SUMS.txt")
        self._checksum(self.windows, "SHA256SUMS-Windows.txt")
        self._linux()
        self._checksum(self.linux, "SHA256SUMS-Linux.txt")
        release.write_manifest(
            self.directory, VERSION, TAG, SOURCE, CERTIFICATE.lower()
        )

    def _checksum(self, artifact, checksum):
        digest = hashlib.sha256(artifact.read_bytes()).hexdigest()
        (self.directory / checksum).write_text(
            f"{digest}  {artifact.name}\n", encoding="ascii"
        )

    def _linux(self):
        root = self.directory / "linux"
        root.mkdir()
        executable = root / "Urbe"
        executable.write_bytes(b"#!/bin/sh\nexit 0\n")
        executable.chmod(0o755)
        digest = hashlib.sha256(executable.read_bytes()).hexdigest()
        (root / "MANIFEST.SHA256").write_text(
            f"{digest}  ./Urbe\n", encoding="ascii"
        )
        with tarfile.open(self.linux, "w:gz") as archive:
            archive.add(executable, arcname="./Urbe")
            archive.add(root / "MANIFEST.SHA256", arcname="./MANIFEST.SHA256")

    def metadata(self, *, draft=True, target=SOURCE, extra=()):
        assets = [
            {"name": path.name, "size": path.stat().st_size}
            for path in sorted(self.directory.iterdir()) if path.is_file()
        ]
        assets.extend({"name": name, "size": 1} for name in extra)
        return {
            "tagName": TAG,
            "targetCommitish": target,
            "isDraft": draft,
            "isPrerelease": True,
            "assets": assets,
        }

    def test_complete_candidate_binds_source_hashes_certificate_and_layout(self):
        manifest = release.verify_candidate(self.directory, VERSION, TAG, SOURCE)
        self.assertEqual(manifest["source_commit"], SOURCE)
        self.assertEqual(
            manifest["artifacts"][0]["signing_certificate_sha256"],
            CERTIFICATE.lower(),
        )
        release.verify_remote(
            self.directory, self.metadata(), VERSION, TAG,
            expected_source=SOURCE, expected_draft=True,
        )

    def test_tampered_bytes_wrong_source_and_extra_asset_fail_closed(self):
        self.apk.write_bytes(self.apk.read_bytes() + b"tamper")
        with self.assertRaisesRegex(ValueError, "SHA-256"):
            release.verify_candidate(self.directory, VERSION, TAG, SOURCE)
        self.setUp()
        with self.assertRaisesRegex(ValueError, "commit"):
            release.verify_remote(
                self.directory, self.metadata(target="b" * 40), VERSION, TAG,
                expected_source=SOURCE, expected_draft=True,
            )
        with self.assertRaisesRegex(ValueError, "assets"):
            release.verify_remote(
                self.directory, self.metadata(extra=("unexpected.bin",)), VERSION, TAG,
                expected_source=SOURCE, expected_draft=True,
            )

    def test_malformed_checksum_and_unsafe_archive_fail_closed(self):
        (self.directory / "SHA256SUMS.txt").write_text(
            f"{'0' * 64} *{self.apk.name}\n", encoding="ascii"
        )
        with self.assertRaisesRegex(ValueError, "checksum"):
            release.verify_candidate(self.directory, VERSION, TAG, SOURCE)
        self.setUp()
        self.apk.unlink()
        write_zip(self.apk, {"../escape": b"bad", "libSkiaSharp.so": b"skia"})
        self._checksum(self.apk, "SHA256SUMS.txt")
        with self.assertRaisesRegex(ValueError, "inseguro"):
            release.write_manifest(
                self.directory, VERSION, TAG, SOURCE, CERTIFICATE.lower()
            )

    def test_linux_internal_manifest_and_executable_are_required(self):
        self.linux.unlink()
        root = self.directory / "bad-linux"
        root.mkdir()
        (root / "Urbe").write_bytes(b"not executable")
        (root / "MANIFEST.SHA256").write_text(
            f"{'0' * 64}  ./Urbe\n", encoding="ascii"
        )
        with tarfile.open(self.linux, "w:gz") as archive:
            archive.add(root / "Urbe", arcname="./Urbe")
            archive.add(root / "MANIFEST.SHA256", arcname="./MANIFEST.SHA256")
        self._checksum(self.linux, "SHA256SUMS-Linux.txt")
        with self.assertRaisesRegex(ValueError, "layout obrigatório"):
            release.verify_candidate(self.directory, VERSION, TAG, SOURCE)

    def test_linux_internal_manifest_rejects_tampered_payload(self):
        self.linux.unlink()
        root = self.directory / "tampered-linux"
        root.mkdir()
        executable = root / "Urbe"
        executable.write_bytes(b"#!/bin/sh\nexit 1\n")
        executable.chmod(0o755)
        (root / "MANIFEST.SHA256").write_text(
            f"{'0' * 64}  ./Urbe\n", encoding="ascii"
        )
        with tarfile.open(self.linux, "w:gz") as archive:
            archive.add(executable, arcname="./Urbe")
            archive.add(root / "MANIFEST.SHA256", arcname="./MANIFEST.SHA256")
        self._checksum(self.linux, "SHA256SUMS-Linux.txt")
        with self.assertRaisesRegex(ValueError, "SHA-256 interno"):
            release.verify_candidate(self.directory, VERSION, TAG, SOURCE)

    def test_published_legacy_release_is_verified_but_never_rewritten(self):
        (self.directory / f"Urbe-CSharp-{VERSION}-manifest.json").unlink()
        self.linux.unlink()
        (self.directory / "SHA256SUMS-Linux.txt").unlink()
        metadata = self.metadata(draft=False, target="c" * 40)
        release.verify_legacy_published(self.directory, metadata, VERSION, TAG)
        metadata["isDraft"] = True
        with self.assertRaisesRegex(ValueError, "publicada"):
            release.verify_legacy_published(self.directory, metadata, VERSION, TAG)

    def test_windows_asset_must_contain_a_real_x64_executable(self):
        self.windows.unlink()
        write_zip(self.windows, {"Urbe.exe": b"MZ is not enough"})
        self._checksum(self.windows, "SHA256SUMS-Windows.txt")
        with self.assertRaisesRegex(ValueError, "PE x64"):
            release.write_manifest(
                self.directory, VERSION, TAG, SOURCE, CERTIFICATE.lower()
            )

    def test_workflow_publishes_only_after_all_platform_jobs_and_verification(self):
        workflow = WORKFLOW.read_text(encoding="utf-8")
        android = workflow.split("\n  windows:", 1)[0]
        windows, rest = workflow.split("\n  windows:", 1)[1].split("\n  linux:", 1)
        linux, publish = rest.split("\n  publish:", 1)
        self.assertNotIn("gh release create", android)
        self.assertNotIn("gh release upload", windows)
        self.assertNotIn("gh release create", linux)
        self.assertNotIn("gh release upload", linux)
        self.assertIn("needs: [android, windows, linux]", publish)
        self.assertNotRegex(workflow, r"(?m)^  push:")
        self.assertIn('git push origin "refs/tags/$TAG"', publish)
        self.assertIn('git rev-parse "$TAG^{commit}"', publish)
        self.assertLess(publish.index('git rev-parse "$TAG^{commit}"'),
                        publish.index("gh release create"))
        self.assertIn("--draft", publish)
        self.assertIn("verify-native-release.py", publish)
        self.assertLess(publish.index("verify-native-release.py remote"),
                        publish.index("--draft=false"))
        self.assertNotIn("--clobber", publish)


if __name__ == "__main__":
    unittest.main()
