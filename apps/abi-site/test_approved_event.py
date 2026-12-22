"""Approval-event delivery uses the genuine publisher; only its operator channels are fixtures."""
from dataclasses import replace
import os
import unittest
from unittest.mock import Mock

import approved_event as event
import publish as p
import test_publish as fixtures
from test_build import DIGEST, PAYLOAD


class ApprovedEventTests(unittest.TestCase):
    setUp = fixtures.PublicationTests.setUp
    review = fixtures.PublicationTests.review
    get = fixtures.PublicationTests.get
    upload = fixtures.PublicationTests.upload
    assert_offline_download = fixtures.PublicationTests.assert_offline_download

    def setup_event(self):
        self.review()
        self.journal = self.work.with_name('events')
        self.journal.mkdir(mode=0o700)
        self.works = {DIGEST: self.work}
        self.transfers = 0

    def notice(self, digest=DIGEST):
        return event.ApprovedReleaseEvent(digest, self.records[digest].reference)

    def locate(self, approval):
        return self.works[approval.evidence.sha256]

    def transfer(self, approval, files, external):
        self.transfers += 1
        self.incoming = self.journal.with_name(f'incoming-{self.transfers}')
        self.upload(files)
        return p.activate(self.base, self.incoming, approval, self.records.get, external)

    def consume(self, notification, transfer=None, get=None, lookup=None, floor=6):
        return event.consume_approved(self.journal, notification, lookup or self.records.get,
                                      self.locate, transfer or self.transfer, get or self.get,
                                      after_version_code=floor)

    def next_record(self, version, upgrade_from=None):
        self.signed.write_bytes(f'release-{version}'.encode())
        os.environ['PILOT_CODE'] = str(version)
        work = self.work.with_name(f'bench-{version}')
        evidence = p.prepare(self.signed, work)
        reference = f'approved-{version}'
        if upgrade_from is not None:
            evidence = replace(
                evidence,
                upgrade_from_sha256=upgrade_from,
                upgrade_approval_reference=reference,
            )
        self.records[evidence.sha256] = p.Approval(reference, evidence)
        self.works[evidence.sha256] = work
        return evidence

    def test_real_send_approved_then_duplicate_after_restart_rechecks_public_without_upload(self):
        self.setup_event()
        notice = self.notice()
        self.assertEqual(DIGEST, self.consume(notice))
        inode = self.live.stat().st_ino
        self.history.clear()
        self.assertEqual(DIGEST, self.consume(notice))
        self.assertEqual(1, self.transfers)
        self.assertEqual(inode, self.live.stat().st_ino)
        self.assertEqual({'/Abihub.apk', *p.PAGES}, {path for path, _, _ in self.history})

    def test_missing_or_wrong_approval_and_tag_only_never_transfer(self):
        self.setup_event()
        for notification in ('hub-v9', event.ApprovedReleaseEvent('0' * 64, 'not-approved'),
                             replace(self.notice(), approval_reference='wrong')):
            with self.subTest(notification=notification), self.assertRaises(p.Refused):
                self.consume(notification)
        self.assertEqual(0, self.transfers)
        self.assert_offline_download()

    def test_pending_after_lost_ack_retries_through_real_idempotent_receiver(self):
        self.setup_event()
        def lose_ack(approval, files, external):
            self.transfer(approval, files, external)
            raise TimeoutError()
        with self.assertRaises(TimeoutError):
            self.consume(self.notice(), transfer=lose_ack)
        inode = self.live.stat().st_ino
        self.assertEqual((200, PAYLOAD), self.get('/Abihub.apk', len(PAYLOAD)))
        self.assertEqual(DIGEST, self.consume(self.notice()))
        self.assertEqual(2, self.transfers)
        self.assertEqual(inode, self.live.stat().st_ino)
        self.consume(self.notice())
        self.assertEqual(2, self.transfers)

    def test_older_approval_refused_after_newer_publication_even_when_site_withdrawn(self):
        self.setup_event()
        newer = self.next_record(8)
        self.assertEqual(newer.sha256, self.consume(self.notice(newer.sha256)))
        # Revoke the active record and perform the existing withdrawal path.
        del self.records[newer.sha256]
        self.incoming = self.journal.with_name('incoming-old')
        self.upload(p._read(self.work / 'public'))
        with self.assertRaisesRegex(p.Refused, 'clean site confirmed'):
            p.activate(self.base, self.incoming, self.record, self.records.get, self.get)
        self.assert_offline_download()
        with self.assertRaisesRegex(p.Refused, 'Older'):
            self.consume(self.notice())
        self.assertEqual(1, self.transfers)
        self.assert_offline_download()

    def test_pending_newer_blocks_older_and_equal_version_cannot_change_bytes(self):
        self.setup_event()
        newer = self.next_record(8)
        send = Mock(side_effect=TimeoutError())
        with self.assertRaises(TimeoutError):
            self.consume(self.notice(newer.sha256), transfer=send)
        with self.assertRaisesRegex(p.Refused, 'Older'):
            self.consume(self.notice())
        # An independently approved different artifact with equal versionCode.
        self.work = self.work.with_name('other')
        self.signed.write_bytes(b'different v8')
        different = p.prepare(self.signed, self.work)
        self.records[different.sha256] = p.Approval('different-approved', different)
        self.works[different.sha256] = self.work
        with self.assertRaisesRegex(p.Refused, 'Conflicting'):
            self.consume(self.notice(different.sha256))
        self.assertEqual(0, self.transfers)
        self.assert_offline_download()

    def test_duplicate_public_readback_wrong_or_approval_lost_never_claims_success(self):
        self.setup_event()
        self.consume(self.notice())
        notification = self.notice()
        def wrong(path, limit):
            return (200, b'wrong') if path == '/Abihub.apk' else self.get(path, limit)
        with self.assertRaises(p.Refused):
            self.consume(notification, get=wrong)
        del self.records[DIGEST]
        with self.assertRaises(p.Refused):
            self.consume(notification)
        self.assertEqual(1, self.transfers)

    def test_mutated_work_fails_before_reserving_or_transfer(self):
        self.setup_event()
        out = self.work / 'public' / p.APK
        out.write_bytes(b'tampered')
        with self.assertRaises(p.Refused):
            self.consume(self.notice())
        self.assertEqual([], list(self.journal.iterdir()))
        self.assertEqual(0, self.transfers)

    def test_private_and_valid_cursor_required(self):
        self.setup_event()
        self.journal.chmod(0o755)
        with self.assertRaises(p.Refused):
            self.consume(self.notice())
        self.journal.chmod(0o700)
        (self.journal / 'cursor.json').write_text('{}')
        (self.journal / 'cursor.json').chmod(0o600)
        with self.assertRaises(p.Refused):
            self.consume(self.notice())
        self.assertEqual(0, self.transfers)

    def test_revocation_between_authentication_and_dispatch_never_sends(self):
        self.setup_event()
        lookup = Mock(side_effect=[self.record, None])
        with self.assertRaises(p.Refused):
            self.consume(self.notice(), lookup=lookup)
        self.assertEqual(0, self.transfers)
        self.assert_offline_download()

    def test_new_journal_requires_historical_floor_not_from_notification(self):
        self.setup_event()
        with self.assertRaisesRegex(p.Refused, 'historical floor'):
            self.consume(self.notice(), floor=7)
        self.assertEqual(0, self.transfers)
        self.assertEqual([], list(self.journal.iterdir()))
        self.assert_offline_download()

    def test_concurrent_event_is_rejected_while_one_sender_owns_cursor(self):
        self.setup_event()
        def nested(approval, files, external):
            with self.assertRaisesRegex(p.Refused, 'Another approval event'):
                self.consume(self.notice())
            return self.transfer(approval, files, external)
        self.assertEqual(DIGEST, self.consume(self.notice(), transfer=nested))
        self.assertEqual(1, self.transfers)

    def test_linked_cursor_is_refused(self):
        self.setup_event()
        cursor = self.journal / 'cursor.json'
        cursor.symlink_to(self.signed)
        with self.assertRaises(p.Refused):
            self.consume(self.notice())
        self.assertEqual(PAYLOAD, self.signed.read_bytes())
        self.assertEqual(0, self.transfers)
