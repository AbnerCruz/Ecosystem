"""Packaging regressions with local fixtures; no Windows runtime required."""
import importlib.util
import os
from pathlib import Path
import struct
import shutil
import tempfile
import time
import unittest
import zipfile


spec = importlib.util.spec_from_file_location(
    "package_windows", Path(__file__).with_name("package-windows.py")
)
package = importlib.util.module_from_spec(spec)
spec.loader.exec_module(package)
EPOCH = 1797093818


def create_pe(path, machine=0x8664, characteristics=0x22):
    # Minimal format fixture, not an executable used by the runtime.
    image = bytearray(0x5A)
    image[:2] = b"MZ"
    struct.pack_into("<I", image, 0x3C, 0x40)
    struct.pack_into("<4sHHIIIHHH", image, 0x40, b"PE\x00\x00", machine,
                     1, 0, 0, 0, 0xF0, characteristics, 0x20B)
    path.write_bytes(image)


class WindowsPackageTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name)

    def test_same_payload_in_different_order_and_times_yields_same_zip(self):
        for i, paths in enumerate([
            ("z-res/Nativo.dll", "Urbe.exe", "BUILD-INFO.txt"),
            ("BUILD-INFO.txt", "z-res/Nativo.dll", "Urbe.exe"),
        ]):
            layout = self.root / f"layout {i}"
            for name in paths:
                path = layout / name
                path.parent.mkdir(parents=True, exist_ok=True)
                if name == "Urbe.exe":
                    create_pe(path)
                else:
                    path.write_bytes(name.encode("utf-8"))
                os.utime(path, (EPOCH - i * 3600,) * 2)
            package.require_x64_executable(layout / "Urbe.exe")
            package.deterministic_zip(layout, self.root / f"{i}.zip", EPOCH)
        first, second = (self.root / "0.zip"), (self.root / "1.zip")
        self.assertEqual(first.read_bytes(), second.read_bytes())
        with zipfile.ZipFile(first) as archive:
            self.assertEqual(archive.namelist(),
                             ["BUILD-INFO.txt", "Urbe.exe", "z-res/Nativo.dll"])
            self.assertEqual(archive.getinfo("Urbe.exe").date_time,
                             time.gmtime(EPOCH)[:6])
            self.assertIsNone(archive.testzip())

    def test_wrong_machine_dll_and_non_pe_are_rejected(self):
        executable = self.root / "Urbe.exe"
        for machine, characteristics in [(0xAA64, 0x22), (0x8664, 0x2022)]:
            create_pe(executable, machine, characteristics)
            with self.assertRaisesRegex(ValueError, "PE x64"):
                package.require_x64_executable(executable)
        executable.write_bytes(b"not a PE")
        with self.assertRaisesRegex(ValueError, "PE x64"):
            package.require_x64_executable(executable)

    def test_existing_package_destination_is_not_replaced(self):
        output = self.root / "existing"
        output.mkdir()
        sentinel = output / package.ASSET
        sentinel.write_bytes(b"existing data")
        with self.assertRaisesRegex(ValueError, "já existe"):
            package.package(output)
        self.assertEqual(sentinel.read_bytes(), b"existing data")

    def test_packaging_never_chooses_a_checkout_implicitly(self):
        with self.assertRaisesRegex(ValueError, "checkout explícito"):
            package.package(self.root / "new-output")
        self.assertFalse((self.root / "new-output").exists())

    def test_canonical_build_root_is_explicit_external_new_and_reusable(self):
        repo = self.root / "checkout"
        repo.mkdir()
        with self.assertRaisesRegex(ValueError, "fora do checkout"):
            package.reserve_build_root(repo / "artifacts", repo)
        existing = self.root / "existing-build"
        existing.mkdir()
        with self.assertRaisesRegex(ValueError, "já existe"):
            package.reserve_build_root(existing, repo)
        canonical = self.root / "canonical-build"
        self.assertEqual(package.reserve_build_root(canonical, repo), canonical)
        self.assertTrue(canonical.is_dir())
        shutil.rmtree(canonical)
        self.assertEqual(package.reserve_build_root(canonical, repo), canonical)

    @unittest.skipIf(os.name == "nt", "symlink creation can need local privilege")
    def test_publish_tree_symlink_is_not_archived(self):
        source = self.root / "source"
        source.mkdir()
        (source / "unexpected").symlink_to(self.root / "outside")
        output = self.root / "bad.zip"
        with self.assertRaisesRegex(ValueError, "link simbólico"):
            package.deterministic_zip(source, output, EPOCH)
        self.assertFalse(output.exists())


if __name__ == "__main__":
    unittest.main()
