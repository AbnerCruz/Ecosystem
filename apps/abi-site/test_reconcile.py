"""Automatic discovery, real site swap, synthetic approvals and loopback HTTP."""
import unittest
from dataclasses import replace
import test_approved_event as fixtures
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

    def test_newest_then_new_release_without_duplicate_download(self):
        c = self.c
        self.assertEqual(DIGEST, self.poll())
        c.history.clear()
        self.assertIsNone(self.poll())
        self.assertFalse(c.history)
        c.next_record(8)
        newest = c.next_record(9)
        self.assertEqual(newest.sha256, self.poll())
        self.assertEqual(newest.sha256, p._sha((c.live / p.APK).read_bytes()))
        p._checked(c.live, newest)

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
