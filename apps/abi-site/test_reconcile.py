"""Automatic discovery, real site swap, synthetic approvals and loopback HTTP."""
import unittest
from dataclasses import replace
import test_approved_event as fixtures
import test_publish as publication
import publish as p
from test_build import DIGEST
from reconcile import reconcile


class ReconcileTests(unittest.TestCase):
    def setUp(self):
        c = self.c = fixtures.ApprovedEventTests()
        self.addCleanup(c.doCleanups)
        c.setUp()
        c.setup_event()

    def poll(self, lookup=None):
        c = self.c
        return reconcile(c.base, c.journal, tuple(c.records), lookup or c.records.get,
                         c.locate, c.get, after_version_code=6)

    def test_known_v6_precedes_registry_and_damaged_cursor(self):
        c = self.c
        publication.PublicationTests.old_site(c)
        prior = p._read(c.live)
        cursor = c.journal / 'cursor.json'
        cursor.write_text('{')
        c.history.clear()
        self.assertIsNone(self.poll(lambda _: self.fail('v6 cannot need approval')))
        self.assertEqual('{', cursor.read_text())
        self.assertEqual(c.blank, p._read(c.live))
        archive, = c.base.glob('.abi-withdrawn-*/site')
        self.assertEqual(prior, p._read(archive))
        self.assertEqual({'/' + p.APK, *p.PAGES}, {row[0] for row in c.history})

    def test_interrupted_v6_without_candidates_repaired_once(self):
        c = self.c
        prior = publication.PublicationTests.interrupted_v6_withdrawal(c)
        c.records.clear()
        self.assertIsNone(self.poll())
        self.assertEqual(c.blank, p._read(c.live))
        archive, = c.base.glob('.abi-withdrawn-*/site')
        self.assertEqual(prior, p._read(archive))
        self.assertEqual({'/' + p.APK, *p.PAGES}, {row[0] for row in c.history})
        c.history.clear()
        self.assertIsNone(self.poll())
        self.assertFalse(c.history)

    def test_v6_notes_alone_cannot_replace_unknown_pages(self):
        c = self.c
        publication.PublicationTests.interrupted_v6_withdrawal(c)
        (c.live / 'index.html').write_bytes(b'custom')
        prior = p._read(c.live)
        c.records.clear()
        with self.assertRaisesRegex(p.Refused, 'Not the affected v6'):
            self.poll()
        self.assertEqual(prior, p._read(c.live))
        self.assertFalse(list(c.base.glob('.abi-withdrawn-*')))

    def test_v6_failed_external_withdrawal_halts_promotion(self):
        c = self.c
        publication.PublicationTests.interrupted_v6_withdrawal(c)
        c.get = lambda *_: (200, b'stale APK')
        with self.assertRaisesRegex(p.Refused, 'External APK withdrawal unconfirmed'):
            self.poll()
        self.assertEqual(c.blank, p._read(c.live))
        self.assertFalse((c.journal / 'cursor.json').exists())

    def test_newest_then_new_release_without_duplicate_download(self):
        c = self.c
        self.assertEqual(DIGEST, self.poll())
        c.history.clear()
        self.assertIsNone(self.poll())
        self.assertFalse(c.history)
        c.next_record(8, upgrade_from=DIGEST)
        newest = c.next_record(9, upgrade_from=DIGEST)
        self.assertEqual(newest.sha256, self.poll())
        self.assertEqual(newest.sha256, p._sha((c.live / p.APK).read_bytes()))
        p._checked(c.live, newest)
        for url, name in p.PAGES.items():
            body = (c.live / name).read_bytes()
            self.assertEqual((200, body), c.get(url, len(body)))
            self.assertIn(f'Versão {newest.version_name} · compilação 9'.encode(), body)
            self.assertNotIn('compilação 7'.encode(), body)

    def test_fresh_approval_cannot_mislabel_the_frozen_download(self):
        c = self.c
        for change in ({'version_name': 'other'}, {'version_code': 11}):
            with self.subTest(change=change), self.assertRaises(p.Refused):
                p._checked(c.work / 'public', replace(c.records[DIGEST].evidence, **change))

    def test_old_public_label_rolls_back_then_retries_the_entire_release(self):
        c = self.c
        self.poll()
        prior = p._read(c.live)
        newest = c.next_record(8, upgrade_from=DIGEST)
        get = c.get
        def stale_version(path, limit):
            status, data = get(path, limit)
            if path == '/docs/abihub/':
                data = data.replace('compilação 8'.encode(), 'compilação 7'.encode())
            return status, data
        c.get = stale_version
        with self.assertRaisesRegex(p.Refused, 'External site differs'):
            self.poll()
        self.assertEqual(prior, p._read(c.live))
        c.get = get
        self.assertEqual(newest.sha256, self.poll())
        p._checked(c.live, newest)

    def test_revocation_cannot_replace_a_manually_edited_version_page(self):
        c = self.c
        self.poll()
        page = c.live / 'index.html'
        page.write_text(page.read_text().replace('compilação 7', 'compilação 8'))
        custom = p._read(c.live)
        c.records[DIGEST] = None
        with self.assertRaisesRegex(p.Refused, 'Unrecognized site'):
            self.poll()
        self.assertEqual(custom, p._read(c.live))

    def test_same_code_conflict_stops_before_switch(self):
        c = self.c
        other = c.next_record(8)
        record = c.records[other.sha256]
        c.records[other.sha256] = replace(record, evidence=replace(other, version_code=7))
        with self.assertRaises(p.Refused):
            self.poll()
        self.assertEqual(c.blank, p._read(c.live))

    def test_outage_preserves_live_explicit_revocation_withdraws(self):
        c = self.c
        self.poll()
        def unavailable(_):
            raise OSError('unavailable')
        with self.assertRaises(OSError):
            self.poll(unavailable)
        self.assertTrue((c.live / p.APK).exists())
        c.records[DIGEST] = None
        with self.assertRaises(p.Refused):
            self.poll()
        self.assertEqual(c.blank, p._read(c.live))

    def test_interrupted_readback_retried(self):
        c = self.c
        original = c.get
        def stale(path, limit):
            status, data = original(path, limit)
            return (200, b'bad') if path == '/' + p.APK and status == 200 else (status, data)
        c.get = stale
        with self.assertRaises(p.Refused):
            self.poll()
        c.get = original
        self.assertEqual(DIGEST, self.poll())

    def test_changed_evidence_for_live_digest_is_not_an_idle_tick(self):
        c = self.c
        self.poll()
        record = c.records[DIGEST]
        c.records[DIGEST] = replace(record, evidence=replace(record.evidence, version_code=10))
        with self.assertRaises(p.Refused):
            self.poll()

    def test_registry_tick_reads_only_complete_decisions_and_retries_after_partial(self):
        import json
        import os
        from dataclasses import asdict
        from unittest.mock import patch
        import approval_registry
        from reconcile import poll_registry

        c = self.c
        parent = c.journal.with_name('authority')
        decisions = parent / 'decisions'
        parent.mkdir(mode=0o700)
        decisions.mkdir(mode=0o700)
        fd = os.open(parent, os.O_RDONLY | os.O_DIRECTORY)
        self.addCleanup(os.close, fd)
        owner = os.geteuid()
        proxy = self.enterContext(patch.object(approval_registry, 'os', wraps=os))
        proxy.geteuid.return_value = owner + 1
        for key in ('O_DIRECTORY', 'O_RDONLY', 'O_NOFOLLOW', 'O_NONBLOCK'):
            setattr(proxy, key, getattr(os, key))

        def tick():
            return poll_registry(fd, 'decisions', owner, c.base, c.journal, c.locate,
                                 c.get, after_version_code=6)

        temp = decisions / 'incoming.tmp'
        temp.write_text('{')
        temp.chmod(0o640)
        self.assertIsNone(tick())
        decision = decisions / (DIGEST + '.json')
        temp.rename(decision)
        with self.assertRaises(p.Refused):
            tick()
        self.assertEqual(c.blank, p._read(c.live))
        decision.write_text(json.dumps(dict(status='approved', **asdict(c.records[DIGEST]))))
        self.assertEqual(DIGEST, tick())
        self.assertIsNone(tick())

    def assert_revocation_first(self):
        c = self.c
        c.records[DIGEST] = None
        c.history.clear()
        with self.assertRaisesRegex(p.Refused, 'Active approval withdrawn'):
            self.poll()
        self.assertEqual(c.blank, p._read(c.live))
        self.assertEqual({'/' + p.APK, *p.PAGES}, {row[0] for row in c.history})

    def test_revocation_precedes_malformed_unrelated_record(self):
        self.poll()
        self.c.records['a' * 64] = object()
        self.assert_revocation_first()

    def test_revocation_precedes_conflicting_candidates(self):
        self.poll()
        self.c.next_record(8)
        other = self.c.next_record(9)
        self.c.records[other.sha256] = replace(self.c.records[other.sha256],
                                               evidence=replace(other, version_code=8))
        self.assert_revocation_first()

    def test_revocation_precedes_corrupt_cursor_without_resetting_it(self):
        self.poll()
        cursor = self.c.journal / 'cursor.json'
        cursor.write_text('{')
        self.assert_revocation_first()
        self.assertEqual('{', cursor.read_text())

    def test_registry_listing_failure_does_not_prevent_revocation(self):
        self.poll()
        def broken():
            raise OSError('listing unavailable')
        c = self.c
        c.records[DIGEST] = None
        with self.assertRaisesRegex(p.Refused, 'Active approval withdrawn'):
            reconcile(c.base, c.journal, iter(broken, None), c.records.get, c.locate, c.get,
                      after_version_code=6)
        self.assertEqual(c.blank, p._read(c.live))
