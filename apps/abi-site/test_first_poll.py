"""First poll after a manual release. The historical floor must never trigger transfer."""
from dataclasses import replace
import json
import shutil
import unittest
from unittest.mock import patch

import publish as p
from reconcile import reconcile
import test_approved_event as fixtures


class ManualReleaseTests(unittest.TestCase):
    def setUp(self):
        c = self.c = fixtures.ApprovedEventTests()
        self.addCleanup(c.doCleanups)
        c.setUp()
        c.setup_event()
        self.first = c.next_record(9)
        self.digest = self.first.sha256
        self.bench = c.works[self.digest] / 'public'
        shutil.copytree(self.bench, c.live, dirs_exist_ok=True)
        self.cursor = c.journal / 'cursor.json'
        self.inode = c.live.stat().st_ino
        self.urls = ['/' + p.APK, *p.PAGES]

    def poll(self, **options):
        c = self.c
        return reconcile(c.base, c.journal, tuple(c.records), c.records.get, c.locate,
                         options.get('get', c.get), after_version_code=9)

    def test_verify_in_place_once_then_publish_newer_without_lowering_floor(self):
        c = self.c
        with patch.object(p, '_exchange', side_effect=AssertionError('no swap at floor')):
            self.assertEqual(self.digest, self.poll())
            self.assertEqual(self.inode, c.live.stat().st_ino)
            cursor = json.loads(self.cursor.read_text())
            self.assertEqual((9, self.digest, 'verified'),
                             (cursor['version_code'], cursor['sha256'], cursor['phase']))
            self.assertIsNone(self.poll())
            self.assertEqual(self.urls, [r[0] for r in c.history])
        newer = c.next_record(10, upgrade_from=self.digest)
        self.assertEqual(newer.sha256, self.poll())
        p._checked(c.live, newer)

    def test_stale_public_response_never_records_adoption(self):
        c = self.c
        for stale in self.urls:
            def get(path, limit):
                return (200, b'stale') if path == stale else c.get(path, limit)
            with self.subTest(path=stale), self.assertRaises(p.Refused):
                self.poll(get=get)
            self.assertFalse(self.cursor.exists())
            self.assertEqual(self.inode, c.live.stat().st_ino)
        self.assertEqual(self.digest, self.poll())

    def test_cannot_adopt_without_matching_private_and_served_pages(self):
        c = self.c
        for site in (self.bench, c.live):
            page = site / 'index.html'
            original = page.read_bytes()
            page.write_bytes(original[:-1])
            with self.subTest(site=site), self.assertRaises(p.Refused):
                self.poll()
            self.assertFalse(self.cursor.exists())
            page.write_bytes(original)
        self.assertFalse(c.history)

    def test_approval_changed_during_public_read(self):
        c = self.c
        def changed(path, limit):
            if path == self.urls[-1]:
                c.records[self.digest] = replace(c.records[self.digest], reference='other')
            return c.get(path, limit)
        with self.assertRaises(p.Refused):
            self.poll(get=changed)
        self.assertFalse(self.cursor.exists())

    def test_conflict_at_floor_stops_before_readback(self):
        c = self.c
        other = c.next_record(11)
        c.records[other.sha256] = replace(c.records[other.sha256],
                                           evidence=replace(other, version_code=9))
        with self.assertRaises(p.Refused):
            self.poll()
        self.assertFalse(self.cursor.exists())
        self.assertFalse(c.history)

    def test_no_reissue_after_withdrawal_or_lost_channel(self):
        c = self.c
        def unavailable(*_):
            raise TimeoutError
        with self.assertRaises(TimeoutError):
            self.poll(get=unavailable)
        self.assertFalse(self.cursor.exists())
        c.records[self.digest] = None
        with self.assertRaisesRegex(p.Refused, 'Active approval withdrawn'):
            self.poll()
        self.assertEqual(c.blank, p._read(c.live))
        self.assertIsNone(self.poll())
        self.assertFalse(self.cursor.exists())

    def test_active_site_cannot_supply_its_own_bench(self):
        c = self.c
        link = c.live.with_name('public')
        link.symlink_to(c.live, target_is_directory=True)
        c.works[self.digest] = c.base
        with self.assertRaises(p.Refused):
            self.poll()
        self.assertFalse(self.cursor.exists())
        self.assertFalse(c.history)

    def test_site_change_during_readback_prevents_receipt(self):
        c = self.c
        def changed(path, limit):
            response = c.get(path, limit)
            if path == self.urls[-1]:
                (c.live / 'index.html').write_bytes(b'old')
            return response
        with self.assertRaises(p.Refused):
            self.poll(get=changed)
        self.assertFalse(self.cursor.exists())

    def test_pending_higher_version_is_never_overwritten(self):
        c = self.c
        newer = c.next_record(10, upgrade_from=self.digest)
        def reject(path, limit):
            return (200, b'stale') if (c.live / p.APK).read_bytes() != (
                self.bench / p.APK).read_bytes() else c.get(path, limit)
        with self.assertRaises(p.Refused):
            self.poll(get=reject)
        before = self.cursor.read_bytes()
        self.assertEqual('pending', json.loads(before)['phase'])
        c.records[newer.sha256] = None
        c.history.clear()
        self.assertIsNone(self.poll())
        self.assertFalse(c.history)
        self.assertEqual(before, self.cursor.read_bytes())
