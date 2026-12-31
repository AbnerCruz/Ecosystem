"""Local file fixtures for probe rotation. No server, Android process or actual approval."""
from dataclasses import replace
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import publish as p


class ProbeRotationTests(unittest.TestCase):
    def setUp(self):
        root = Path(self.enterContext(tempfile.TemporaryDirectory()))
        self.base = root / 'operator'
        self.base.mkdir()
        p._build(self.base)
        self.blank = p._read(self.base / 'public')
        self.live = self.base / 'abi-public'
        self.incoming = root / 'incoming'
        self.prior = self.site(10, self.live, p._sha(b'earlier test APK'))
        self.previous = p._read(self.live)
        self.next = self.site(11, self.incoming, self.prior.evidence.sha256)
        self.records = {a.evidence.sha256: a for a in (self.prior, self.next)}
        self.reads = []

    def site(self, code, folder, source):
        body = f'test pilot {code}'.encode()
        digest = p._sha(body)
        ref = f'fixture-only-{code}'
        version = '1.0.0'
        old = p.download_markup()
        new = p.download_markup(digest, label=p.release_label(version, code))
        files = dict(self.blank, **{p.APK: body})
        for filename in p.PAGES.values():
            i = int(filename == p.PAGES['/atualizacoes/'])
            files[filename] = files[filename].replace(old[i].encode(), new[i].encode())
        for name, data in files.items():
            target = folder / name
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(data)
        return p.Approval(ref, p.Evidence(
            p.PACKAGE, code, version, p.CERT, digest, p.launches(digest),
            p._sha(p.PROBE.read_bytes()), p._site_hash(files), source, ref))

    def get(self, path, limit):
        target = self.live / (p.APK if path == '/' + p.APK else p.PAGES[path])
        self.reads.append(path)
        if not target.is_file():
            return 404, b''
        return 200, target.read_bytes()[:limit + 1]

    def fail_new_get(self, path, limit):
        status, data = self.get(path, limit)
        if path == '/' + p.APK and p._sha(data) == self.next.evidence.sha256:
            return 200, b'truncated'
        return status, data

    def activate(self, get):
        return p.activate(self.base, self.incoming, self.next, self.records.get, get)

    def rotate_prior(self):
        digest = self.prior.evidence.sha256
        self.records[digest] = replace(self.prior, evidence=replace(
            self.prior.evidence, probe_sha256=p._sha(b'previous test probe')))

    def test_stale_restore_probe_prevents_even_a_successful_exchange(self):
        self.rotate_prior()
        with patch.object(p, '_exchange', wraps=p._exchange) as swap:
            with self.assertRaisesRegex(p.Refused, 'Different Android launch probe'):
                self.activate(self.get)
            swap.assert_not_called()
        self.assertEqual(self.previous, p._read(self.live))
        self.assertEqual([], self.reads)

    def test_stale_restore_probe_does_not_let_a_failed_update_remove_the_apk(self):
        self.rotate_prior()
        with self.assertRaises(p.Refused):
            self.activate(self.fail_new_get)
        self.assertEqual(self.previous, p._read(self.live))

    def test_valid_rollback_rechecks_previous_apk_and_three_pages(self):
        with self.assertRaisesRegex(p.Refused, 'External APK differs'):
            self.activate(self.fail_new_get)
        self.assertEqual(self.previous, p._read(self.live))
        self.assertEqual(['/' + p.APK, *p.PAGES], self.reads[-4:])

    def test_revocation_during_rollback_readback_keeps_clean_site(self):
        def reader(path, limit):
            value = self.fail_new_get(path, limit)
            if path == '/atualizacoes/':
                self.records.pop(self.prior.evidence.sha256, None)
            return value
        with self.assertRaisesRegex(p.Refused, 'External APK differs'):
            self.activate(reader)
        self.assertEqual(self.blank, p._read(self.live))

    def test_probe_change_during_attempt_cannot_authorize_restore(self):
        def reader(path, limit):
            value = self.fail_new_get(path, limit)
            if value[1] == b'truncated':
                self.rotate_prior()
            return value
        with self.assertRaisesRegex(p.Refused, 'External APK differs'):
            self.activate(reader)
        self.assertEqual(self.blank, p._read(self.live))

    def test_candidate_approval_always_requires_current_probe(self):
        self.next = replace(self.next, evidence=replace(
            self.next.evidence, probe_sha256=p._sha(b'other test probe')))
        self.records[self.next.evidence.sha256] = self.next
        with self.assertRaisesRegex(p.Refused, 'Different Android launch probe'):
            self.activate(self.get)
        self.assertEqual(self.previous, p._read(self.live))

    def test_approved_candidate_can_still_replace_compatible_predecessor(self):
        self.assertEqual(self.next.evidence.sha256, self.activate(self.get))
        self.assertEqual(p._read(self.incoming), p._read(self.live))

    def test_explicit_revocation_still_withdraws_predecessor(self):
        del self.records[self.prior.evidence.sha256]
        with self.assertRaisesRegex(p.Refused, 'Active approval withdrawn'):
            self.activate(self.get)
        self.assertEqual(self.blank, p._read(self.live))
