"""Packaging fixture tests; execute without macOS and without a real runtime."""
import gzip
import importlib.util
import os
from pathlib import Path
import plistlib
import struct
import tarfile
import tempfile
import unittest


spec = importlib.util.spec_from_file_location(
    "package_macos", Path(__file__).with_name("package-macos.py")
)
package = importlib.util.module_from_spec(spec)
spec.loader.exec_module(package)
EPOCH = 1797093818


def make_macho(path, cpu, file_type=2, signature=True):
    commands = struct.pack("<IIQQ", 0x80000028, 24, 0, 0)
    if signature:
        commands += struct.pack("<IIII", 0x1D, 16, 0, 0)
    path.write_bytes(
        struct.pack("<8I", 0xFEEDFACF, cpu, 0, file_type, 1 + int(signature),
                    len(commands), 0, 0) + commands
    )


class MacPackageTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.publish = self.root / "publish"
        self.publish.mkdir()

    def test_accepts_expected_thin_macho_and_rejects_other_arch_or_library(self):
        binary = self.publish / "Urbe"
        make_macho(binary, 0x0100000C)
        self.assertTrue(package.check_apphost(binary, "arm64"))
        with self.assertRaisesRegex(ValueError, "Mach-O x64"):
            package.check_apphost(binary, "x64")
        make_macho(binary, 0x01000007, signature=False)
        self.assertFalse(package.check_apphost(binary, "x64"))
        make_macho(binary, 0x01000007, file_type=6)
        with self.assertRaisesRegex(ValueError, "Mach-O x64"):
            package.check_apphost(binary, "x64")

    def test_creates_bundle_layout_with_local_identity_and_report(self):
        binary = self.publish / "Urbe"
        make_macho(binary, 0x0100000C)
        (self.publish / "Urbe.pdb").write_bytes(b"symbols")
        notice = self.publish / "Readers/Ocr/LICENSE"
        notice.parent.mkdir(parents=True)
        notice.write_bytes(b"reader license preserved")
        third_party = self.publish / "ThirdPartyNotices/Avalonia-MIT.txt"
        third_party.parent.mkdir(parents=True)
        third_party.write_bytes(b"Avalonia license preserved")
        loader = self.publish / "runtimes/win-arm64/native/WebView2Loader.dll"
        loader.parent.mkdir(parents=True)
        loader.write_bytes(b"Windows-only loader absent from macOS bundle")
        bundle = self.root / package.BUNDLE
        package.create_bundle(self.publish, bundle, "arm64", "0123456", "10.0.405")
        contents = bundle / "Contents"
        info = plistlib.loads((contents / "Info.plist").read_bytes())
        self.assertEqual(info["CFBundleExecutable"], "Urbe")
        self.assertEqual(info["CFBundlePackageType"], "APPL")
        self.assertEqual(info["CFBundleIdentifier"], "org.example.numa.lab")
        self.assertEqual(info["CFBundleVersion"], "1")
        self.assertEqual((contents / "MacOS" / info["CFBundleExecutable"]).read_bytes(),
                         binary.read_bytes())
        report = (contents / "Resources/BUILD-INFO.txt").read_text()
        self.assertIn("sdk_apphost_code_signature_command=present", report)
        self.assertIn("distribution_signature=none", report)
        self.assertFalse((contents / "_CodeSignature").exists())
        self.assertFalse(any(bundle.rglob("*.pdb")))
        self.assertFalse(any(bundle.rglob("WebView2Loader.dll")))
        self.assertEqual((contents / "Resources/Readers/Ocr/LICENSE").read_bytes(),
                         notice.read_bytes())
        self.assertEqual((contents / "Resources/ThirdPartyNotices/Avalonia-MIT.txt").read_bytes(),
                         third_party.read_bytes())

    def test_does_not_make_a_bundle_that_drops_unexpected_runtime_sidecars(self):
        make_macho(self.publish / "Urbe", 0x0100000C)
        (self.publish / "runtime.dylib").write_bytes(b"unexpected")
        bundle = self.root / package.BUNDLE
        with self.assertRaisesRegex(ValueError, "runtime.dylib"):
            package.create_bundle(self.publish, bundle, "arm64", "0123456", "10.0.405")
        self.assertFalse(bundle.exists())

    def test_packaging_never_chooses_a_checkout_implicitly(self):
        output = self.root / "new-output"
        with self.assertRaisesRegex(ValueError, "checkout explícito"):
            package.package("arm64", output)
        self.assertFalse(output.exists())

    def test_archive_is_stable_and_preserves_executable_mode(self):
        make_macho(self.publish / "Urbe", 0x01000007)
        bundle = self.root / package.BUNDLE
        package.create_bundle(self.publish, bundle, "x64", "0123456", "10.0.405")
        one, two = self.root / "one.tar.gz", self.root / "two.tar.gz"
        package.deterministic_tar(bundle, one, EPOCH)
        os.utime(bundle / "Contents/MacOS/Urbe", (EPOCH - 7200,) * 2)
        package.deterministic_tar(bundle, two, EPOCH)
        self.assertEqual(one.read_bytes(), two.read_bytes())
        with gzip.open(one) as compressed, tarfile.open(fileobj=compressed) as archive:
            exe = archive.getmember(f"{package.BUNDLE}/Contents/MacOS/Urbe")
            self.assertEqual(exe.mode, 0o755)
            self.assertEqual(exe.mtime, EPOCH)
            self.assertEqual(exe.uid, 0)
            self.assertEqual(exe.gid, 0)


if __name__ == "__main__":
    unittest.main()
