"""Exercise the site builder in temporary folders. No signing, device or upload."""
from contextlib import chdir, redirect_stdout
import hashlib
import io
from pathlib import Path
import re
import runpy
import subprocess
import tempfile
import unittest
from unittest.mock import patch


BUILD = Path(__file__).resolve().with_name('build.py')
CHECK = BUILD.with_name('check-pilot-launch.sh')
PIN = re.search(r'^cert=([a-f0-9]{64})$', CHECK.read_text(), re.M)[1]
PAYLOAD = b'synthetic signed input'
DIGEST = hashlib.sha256(PAYLOAD).hexdigest()


def launches(digest=DIGEST, cert=PIN):
    return ''.join(f'PASS launch {n} package=io.ecosystem.hub.pilot sha256={digest} cert={cert} api=33\n'
                   for n in (1, 2))


class SiteBuildTests(unittest.TestCase):
    def setUp(self):
        self.enterContext(chdir(self.enterContext(tempfile.TemporaryDirectory())))
        self.apk = Path('Abihub.apk')
        self.apk.write_bytes(PAYLOAD)
        self.site = Path('public')

    def build(self, proof, signer=PIN, replace_input=False, version="0.0.1-alpha.1", code="9"):
        def tool(cmd, *, text):
            self.assertTrue(text)
            if cmd[0] == 'apksigner':
                self.assertEqual(['verify', '--verbose', '--print-certs'], cmd[1:-1])
                self.assertEqual(PAYLOAD, Path(cmd[-1]).read_bytes())
                return f'Verifies\nNumber of signers: 1\nSigner #1 certificate SHA-256 digest: {signer}\n'
            if cmd[0] == 'apkanalyzer':
                if cmd[1:3] == ['manifest', 'version-code']:
                    self.assertEqual(PAYLOAD, Path(cmd[-1]).read_bytes())
                    return code + '\n'
                self.assertEqual(['manifest', 'version-name'], cmd[1:3])
                self.assertEqual(PAYLOAD, Path(cmd[-1]).read_bytes())
                return version + '\n'
            self.assertEqual(['bash', str(CHECK)], cmd[:2])
            self.assertEqual(DIGEST, cmd[-1])
            self.assertEqual(PAYLOAD, Path(cmd[-2]).read_bytes())
            if isinstance(proof, Exception):
                raise proof
            if replace_input:
                self.apk.write_bytes(b'changed during verification')
            return proof

        with patch('subprocess.check_output', side_effect=tool), redirect_stdout(io.StringIO()) as output:
            runpy.run_path(str(BUILD))
        return output.getvalue()

    def test_missing_incomplete_or_foreign_receipt_leaves_no_site(self):
        cases = {
            'missing': 'Status: ok\n',
            'unbound': 'PASS launch 1\nPASS launch 2\n',
            'one start': launches().splitlines()[0],
            'one start twice': (launches().splitlines()[0] + '\n') * 2,
            'other APK': launches(hashlib.sha256(b'other APK').hexdigest()),
            'other certificate': launches(cert='0' * 64),
            'wrong package': launches().replace('hub.pilot', 'hub'),
            'other Android version': launches().replace('api=33', 'api=34'),
            'failed probe': subprocess.CalledProcessError(1, 'check-pilot-launch'),
            'probe unavailable': FileNotFoundError(),
        }
        for case, receipt in cases.items():
            with self.subTest(case=case):
                self.apk.write_bytes(PAYLOAD)
                error = 'check failed' if isinstance(receipt, Exception) else 'launch receipts'
                with self.assertRaisesRegex(SystemExit, error):
                    self.build(receipt)
                self.assertFalse(self.site.exists())

    def test_direct_build_rejects_development_apk_even_with_valid_receipts(self):
        with self.assertRaisesRegex(SystemExit, 'version'):
            self.build(launches(), version='0.0.1-dev.21')
        self.assertFalse(self.site.exists())

    def test_wrong_signer_is_rejected_even_with_matching_receipt(self):
        with self.assertRaisesRegex(SystemExit, 'Unexpected signer'):
            self.build(launches(), signer='0' * 64)
        self.assertFalse(self.site.exists())

    def test_site_shows_the_verified_version_on_every_download_page(self):
        self.build(launches(), version='0.0.1-alpha.1', code='9')
        for page in ('index.html', 'docs/abihub/index.html', 'atualizacoes/index.html'):
            body = (self.site / page).read_text()
            self.assertEqual(1, body.count('Versão 0.0.1-alpha.1 · compilação 9'))
            self.assertEqual(1, body.count('href="/Abihub.apk"'))

    def test_unusable_manifest_labels_and_old_codes_stop_before_generation(self):
        for version, code in [('0.0.1-alpha.1', '6'), ('1.0', '07'), ('1.0', '8.0'),
                              ('1.0<script>', '9'), ('1.0\nextra', '9')]:
            with self.subTest(version=version, code=code), tempfile.TemporaryDirectory() as folder, chdir(folder):
                self.apk.write_bytes(PAYLOAD)
                with self.assertRaisesRegex(SystemExit, 'version'):
                    self.build(launches(), version=version, code=code)
                self.assertFalse(self.site.exists())

    def test_only_the_checked_bytes_are_in_the_output(self):
        self.assertEqual(launches(), self.build(launches(), replace_input=True))
        self.assertNotEqual(PAYLOAD, self.apk.read_bytes())
        self.assertEqual(PAYLOAD, (self.site / self.apk.name).read_bytes())
        self.assertIn(DIGEST, (self.site / 'atualizacoes/index.html').read_text())

    def test_existing_output_is_never_reused(self):
        self.site.mkdir()
        previous = self.site / self.apk.name
        previous.write_bytes(b'old')
        with self.assertRaisesRegex(SystemExit, 'clean build directory'):
            self.build(launches())
        self.assertEqual(b'old', previous.read_bytes())

    def test_site_without_apk_never_calls_android_tools(self):
        self.apk.unlink()
        with patch('subprocess.check_output', side_effect=AssertionError):
            runpy.run_path(str(BUILD))
        self.assertTrue((self.site / 'index.html').is_file())
        self.assertFalse((self.site / self.apk.name).exists())
        for page in self.site.rglob('*.html'):
            self.assertNotIn('/Abihub.apk', page.read_text())
