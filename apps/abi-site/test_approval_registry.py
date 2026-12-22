"""Local reader contract. All records and digests are synthetic fixtures."""
from dataclasses import asdict, replace
import json
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import approval_registry as registry
import publish as p
from test_build import DIGEST


class RegistryTests(unittest.TestCase):
    def setUp(self):
        self.parent = Path(self.enterContext(tempfile.TemporaryDirectory()))
        self.root = self.parent / 'decisions'
        self.root.mkdir(mode=0o700)
        self.path = self.root / (DIGEST + '.json')
        self.parent_fd = os.open(self.parent, os.O_DIRECTORY | os.O_RDONLY)
        self.addCleanup(os.close, self.parent_fd)
        self.owner = os.geteuid()
        self.approval = p.Approval('review-7', p.Evidence(
            p.PACKAGE, 7, 'pilot', p.CERT, DIGEST, p.launches(DIGEST),
            p._sha(p.PROBE.read_bytes()), '1' * 64))
        self.data = dict(status='approved', **asdict(self.approval))
        self.write()
        # Unit tests own their temp files. Production must not run as their owner.
        self.reader = self.enterContext(patch.object(registry.os, 'geteuid', return_value=self.owner + 1))
        self.lookup = self.enterContext(self.open_registry())

    def open_registry(self):
        return registry.open_registry(self.parent_fd, 'decisions', owner_uid=self.owner)

    def write(self, content=None):
        self.path.write_text(json.dumps(self.data) if content is None else content)
        self.path.chmod(0o640)

    def test_current_approval_then_explicit_revocation_only(self):
        self.assertEqual(self.approval, p._current_approval(DIGEST, self.lookup))
        self.data['status'] = 'revoked'
        self.write()
        self.assertIsNone(self.lookup(DIGEST))
        self.path.unlink()
        with self.assertRaises(p.Refused):
            self.lookup(DIGEST)

    def test_incomplete_or_ambiguous_records_never_authorize_or_revoke(self):
        for status in ('approved', 'revoked'):
            self.data['status'] = status
            raw = json.dumps(self.data)
            for text in ('true', '{}', 'null', raw[:-1], 'x' * 17000,
                         raw.replace('"status":', '"status":"revoked","status":'),
                         raw.replace('"version_code":', '"version_code":8,"version_code":'),
                         raw.replace('"version_code": 7', '"version_code": true'),
                         raw.replace('"version_code": 7', '"version_code": 6'),
                         raw.replace('"review-7"', '"  "'), raw.replace('"review-7"', 'false'),
                         raw.replace('"review-7"', '"review-7","extra":1'),
                         raw.replace(DIGEST, 'f' * 64), raw.replace(p.CERT, 'f' * 64),
                         raw.replace('1' * 64, 'bad'), raw.replace('PASS launch 2', 'PASS launch 1'),
                         raw.replace('"starts"', '"missing"'), raw.replace(status, 'unknown')):
                with self.subTest(text=text[:60]), self.assertRaises(p.Refused):
                    self.write(text)
                    self.lookup(DIGEST)

    def test_upgrade_evidence_is_all_or_nothing_and_bound_to_manual_decision(self):
        for previous, reference in (
            ('f' * 64, None),
            (None, self.approval.reference),
            ('f' * 64, 'another-decision'),
        ):
            self.data['evidence']['upgrade_from_sha256'] = previous
            self.data['evidence']['upgrade_approval_reference'] = reference
            self.write()
            with self.subTest(previous=previous, reference=reference), self.assertRaises(p.Refused):
                self.lookup(DIGEST)

        previous = 'f' * 64
        self.data['evidence']['upgrade_from_sha256'] = previous
        self.data['evidence']['upgrade_approval_reference'] = self.approval.reference
        self.write()
        expected = p.Approval(self.approval.reference, replace(
            self.approval.evidence,
            upgrade_from_sha256=previous,
            upgrade_approval_reference=self.approval.reference,
        ))
        self.assertEqual(expected, self.lookup(DIGEST))
        self.assertFalse(hasattr(p, 'upgrade_receipt'))

    def test_unsafe_objects_and_paths(self):
        for bad in ('../anything', 'A' * 64, None, True):
            with self.assertRaises(p.Refused):
                self.lookup(bad)
        saved = self.root / 'saved'
        self.path.rename(saved)
        for create in (lambda: self.path.symlink_to(saved), lambda: os.link(saved, self.path),
                       lambda: os.mkfifo(self.path)):
            create()
            with self.assertRaises(p.Refused):
                self.lookup(DIGEST)
            self.path.unlink()
        (self.parent / 'alias').symlink_to(self.root)
        with self.assertRaises(p.Refused), registry.open_registry(self.parent_fd, 'alias', owner_uid=self.owner):
            self.fail('linked registry')

    def test_permissions_are_checked_on_every_read(self):
        for path, mode in ((self.path, 0o660), (self.path, 0o644), (self.root, 0o770),
                           (self.parent, 0o777)):
            before = path.stat().st_mode
            path.chmod(mode)
            with self.assertRaises(p.Refused):
                self.lookup(DIGEST)
            path.chmod(before)
        with self.assertRaises(p.Refused), registry.open_registry(
                self.parent_fd, 'decisions', owner_uid=self.owner + 2):
            self.fail('wrong owner')
        for uid in (0, self.owner):
            self.reader.return_value = uid
            with self.assertRaises(p.Refused):
                self.lookup(DIGEST)

    def test_registry_replaced_between_reads(self):
        self.root.rename(self.parent / 'old')
        self.root.mkdir(mode=0o700)
        self.write()
        with self.assertRaises(p.Refused):
            self.lookup(DIGEST)

    def test_record_replaced_during_read(self):
        read = os.read

        def replace(fd, count):
            data = read(fd, count)
            self.path.rename(self.root / 'old')
            self.write()
            return data

        with patch.object(registry.os, 'read', side_effect=replace), self.assertRaises(p.Refused):
            self.lookup(DIGEST)

    def test_closed_reader_refuses_reuse(self):
        with self.open_registry() as lookup:
            self.assertEqual(self.approval, lookup(DIGEST))
        with self.assertRaises(p.Refused):
            lookup(DIGEST)


class RegistryDeliveryTests(unittest.TestCase):
    def test_receiver_uses_registry_and_duplicate_requires_new_lookup(self):
        from test_approved_event import ApprovedEventTests
        case = ApprovedEventTests()
        self.addCleanup(case.doCleanups)
        case.setUp()
        case.setup_event()
        root = case.work.parent / 'operator-records'
        root.mkdir(mode=0o700)
        path = root / (DIGEST + '.json')
        data = dict(status='approved', **asdict(case.record))
        path.write_text(json.dumps(data))
        path.chmod(0o640)
        parent = os.open(root.parent, os.O_RDONLY | os.O_DIRECTORY)
        self.addCleanup(os.close, parent)
        owner = os.geteuid()

        def lookup(digest):
            with patch.object(registry.os, 'geteuid', return_value=owner + 1):
                with registry.open_registry(parent, root.name, owner_uid=owner) as read:
                    return read(digest)

        def transfer(approval, files, external):
            case.upload(files)
            return p.activate(case.base, case.incoming, approval, lookup, external)

        notice = case.notice()
        self.assertEqual(DIGEST, case.consume(notice, transfer=transfer, lookup=lookup))
        path.unlink()
        with self.assertRaises(p.Refused):
            case.consume(notice, transfer=transfer, lookup=lookup)
        self.assertEqual(DIGEST, p._sha((case.live / p.APK).read_bytes()))
