"""Same-host staging with loopback HTTP and synthetic Android results."""
import unittest
from unittest.mock import patch

import local_delivery as delivery
import publish as p
import test_approved_event as fixtures
from test_build import DIGEST


class LocalDeliveryTests(unittest.TestCase):
    def setUp(self):
        self.case = fixtures.ApprovedEventTests()
        self.addCleanup(self.case.doCleanups)
        self.case.setUp()
        self.case.setup_event()

    def deliver(self, get=None):
        c = self.case
        return delivery.deliver_local(c.base, c.journal, c.notice(), c.records.get, c.locate,
                                      get or c.get, after_version_code=6)

    def test_verified_bytes_and_pages_then_duplicate(self):
        c = self.case
        activate = p.activate
        def audit(base, incoming, approval, lookup, get):
            self.assertEqual(base.resolve(), incoming.parent.resolve())
            self.assertEqual(0o700, incoming.stat().st_mode & 0o777)
            self.assertEqual(p._read(c.work / 'public'), p._read(incoming))
            self.assertFalse((c.live / p.APK).exists())
            return activate(base, incoming, approval, lookup, get)
        with patch.object(p, 'activate', side_effect=audit) as receiver:
            self.assertEqual(DIGEST, self.deliver())
            c.history.clear()
            self.assertEqual(DIGEST, self.deliver())
            self.assertEqual(1, receiver.call_count)
        self.assertFalse(list(c.base.glob('.abi-incoming-*')))
        self.assertEqual({'/' + p.APK, *p.PAGES}, {r[0] for r in c.history})

    def test_refuses_ambiguous_paths_before_writing(self):
        for path in ('../escape', 'a/../../name', './a', '/tmp/name', 'a//b', 'a\\b', 'a/.', ''):
            with self.subTest(path=path), self.assertRaises(p.Refused):
                delivery.relative_file(path)

    def test_stopped_write_never_reaches_site(self):
        c = self.case
        with patch.object(delivery, '_copy', side_effect=OSError('interrupted')), self.assertRaises(OSError):
            self.deliver()
        self.assertEqual(c.blank, p._read(c.live))
        self.assertFalse(list(c.base.glob('.abi-incoming-*')))
        self.assertEqual(DIGEST, self.deliver())

    def test_wrong_external_bytes_rollback_and_retry(self):
        c = self.case
        def changed(path, limit):
            status, data = c.get(path, limit)
            return (200, b'bad') if path == '/' + p.APK and status == 200 else (status, data)
        with self.assertRaises(p.Refused):
            self.deliver(changed)
        self.assertEqual(c.blank, p._read(c.live))
        self.assertEqual(DIGEST, self.deliver())

    def test_refuses_journal_inside_served_root(self):
        c = self.case
        c.journal = c.live
        with self.assertRaises(p.Refused):
            self.deliver()
        self.assertEqual(c.blank, p._read(c.live))
