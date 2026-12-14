"""Focused packaging regression; run: python3 tests/desktop-packaging/test-package-linux.py.

Credit: Mai, commit b18e202b57bf13c90144003162fb249980c8cdc0. The fixture
places the script in tests/desktop-packaging/ and the publish tree at
apps/urbe/csharp, matching the relocated paths. A fake dotnet checks the
publish contract; it does not build or launch Urbe.
"""
import hashlib
import os
from pathlib import Path
import shutil
import subprocess
import tarfile
import tempfile
import unittest


SCRIPT = Path(__file__).with_name("package-linux.sh")
ASSET = "Numa-Linux-x64.tar.gz"
GIT_ENV = {
    "GIT_AUTHOR_NAME": "P60 test",
    "GIT_AUTHOR_EMAIL": "p60@example.invalid",
    "GIT_COMMITTER_NAME": "P60 test",
    "GIT_COMMITTER_EMAIL": "p60@example.invalid",
    "GIT_AUTHOR_DATE": "2026-12-12T12:00:00Z",
    "GIT_COMMITTER_DATE": "2026-12-12T12:00:00Z",
}
FAKE_DOTNET = """#!/usr/bin/env bash
set -euo pipefail
if [[ $1 == --version ]]; then echo 10.0.100; exit; fi
[[ $1 == publish && " $* " == *" -r linux-x64 "* && " $* " == *" --self-contained true "* ]]
execname=Urbe
[[ ${P60_OMIT_APPHOST:-0} != 1 ]] || execname=missing-Urbe
while [[ $1 != --output ]]; do shift; done
out=$2
mkdir -p "$out"
if [[ ${P60_REVERSE_ORDER:-0} == 1 ]]; then
    printf 'runtime fixture' > "$out/libcoreclr.so"
    printf 'apphost fixture' > "$out/$execname"
else
    printf 'apphost fixture' > "$out/$execname"
    printf 'runtime fixture' > "$out/libcoreclr.so"
fi
chmod 755 "$out/$execname"
touch -t "${P60_FILE_TIME:-202601010000}" "$out/$execname" "$out/libcoreclr.so"
"""


class PackageLinuxTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.base = Path(self.tmp.name)
        self.repo = self.base / "checkout with spaces"
        self.packaging = self.repo / "tests" / "desktop-packaging"
        self.packaging.mkdir(parents=True)
        (self.repo / "apps" / "urbe" / "csharp").mkdir(parents=True)
        self.script = self.packaging / SCRIPT.name
        shutil.copy2(SCRIPT, self.script)
        self.bin = self.base / "bin"
        self.bin.mkdir()
        dotnet = self.bin / "dotnet"
        dotnet.write_text(FAKE_DOTNET)
        dotnet.chmod(0o755)
        self.env = {**os.environ, "PATH": str(self.bin) + ":" + os.environ["PATH"]}
        self.git("init", "-q")
        self.git("add", ".")
        self.git("-c", "commit.gpgSign=false", "commit", "-qm", "test fixture")

    def git(self, *args):
        return subprocess.check_output(
            ["git", *args], cwd=self.repo, env={**os.environ, **GIT_ENV}, text=True
        ).strip()

    def package(self, out, **extra):
        return subprocess.run(
            ["bash", str(self.script), str(out)],
            cwd=self.base, env={**self.env, **extra}, capture_output=True, text=True
        )

    def test_archive_is_stable_and_contains_runnable_layout_and_provenance(self):
        self.assertEqual(self.package("one").returncode, 0)
        self.assertEqual(self.package(
            "two", P60_REVERSE_ORDER="1", P60_FILE_TIME="202612120000"
        ).returncode, 0)
        first = (self.base / "one" / ASSET).read_bytes()
        self.assertEqual(first, (self.base / "two" / ASSET).read_bytes())
        self.assertEqual(
            (self.base / "one" / "SHA256SUMS.txt").read_text(),
            f"{hashlib.sha256(first).hexdigest()}  {ASSET}\n",
        )
        with tarfile.open(self.base / "one" / ASSET) as archive:
            self.assertEqual(archive.getmember("Numa/Urbe").mode, 0o755)
            self.assertEqual(archive.getmember("Numa/libcoreclr.so").mode, 0o644)
            self.assertTrue(all(m.uid == m.gid == 0 for m in archive.getmembers()))
            self.assertTrue(all(m.mtime == int(self.git("show", "-s", "--format=%ct"))
                                for m in archive.getmembers()))
            self.assertEqual(
                archive.extractfile("Numa/BUILD-INFO.txt").read().decode(),
                f"source={self.git('rev-parse', 'HEAD')}\nsdk=10.0.100\n"
                "rid=linux-x64\nchannel=local-unsigned\n",
            )

    def test_dirty_checkout_does_not_produce_an_artifact(self):
        (self.repo / "untracked").touch()
        result = self.package("one")
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("checkout", result.stderr)
        self.assertFalse((self.base / "one").exists())

    def test_incomplete_publish_does_not_produce_an_artifact(self):
        result = self.package("one", P60_OMIT_APPHOST="1")
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("publish", result.stderr)
        self.assertFalse((self.base / "one").exists())

    def test_existing_output_is_not_replaced(self):
        out = self.base / "one"
        out.mkdir()
        (out / ASSET).write_bytes(b"previous package")
        self.assertNotEqual(self.package("one").returncode, 0)
        self.assertEqual((out / ASSET).read_bytes(), b"previous package")


if __name__ == "__main__":
    unittest.main()
