"""One-shot publisher with simulated operator UID, Android and external channel."""
import json
import os
from dataclasses import asdict
from pathlib import Path
import subprocess
import sys
import unittest
from unittest.mock import patch

import poll_once as tick
import publish as p
import test_approved_event as fixtures
from test_build import DIGEST


class ChannelTests(unittest.TestCase):
    def test_script_requires_explicit_configuration(self):
        result = subprocess.run([sys.executable, '-EsB', str(Path(tick.__file__))],
                                capture_output=True)
        self.assertEqual(2, result.returncode)
        self.assertIn(b'--after-version-code', result.stderr)

    def test_checked_executable_receives_only_path_and_limit(self):
        with patch.object(subprocess, 'run', return_value=subprocess.CompletedProcess(
                [], 0, b'200\nA\x00B')) as run:
            self.assertEqual((200, b'A\x00B'), tick.readback('/operator/get', '/', 3))
            self.assertEqual(['/operator/get', '/', '3'], run.call_args.args[0])
            self.assertTrue(run.call_args.kwargs['check'])
            self.assertEqual(30, run.call_args.kwargs['timeout'])
            self.assertEqual({'PATH': '/usr/bin:/bin'}, run.call_args.kwargs['env'])

    def test_malformed_response_never_confirms_publication(self):
        for result in (b'200\nshort', b'200\ntoolong', b'200 only', b'302\n', b'404\n'):
            with self.subTest(result=result), patch.object(subprocess, 'run',
                    return_value=subprocess.CompletedProcess([], 0, result)):
                with self.assertRaises(p.Refused):
                    tick.readback('/operator/get', '/', 6)

    def test_withdrawal_response_only_allowed_for_absent_apk(self):
        with patch.object(subprocess, 'run', return_value=subprocess.CompletedProcess(
                [], 0, b'404\n')):
            self.assertEqual((404, b''), tick.readback('/operator/get', '/' + p.APK, 0))
            with self.assertRaises(p.Refused):
                tick.readback('/operator/get', '/' + p.APK, 3)

    def test_untrusted_or_relative_script_rejected(self):
        with self.assertRaises(p.Refused):
            tick.trusted_reader(Path(__file__).resolve())
        with self.assertRaises(p.Refused):
            tick.trusted_reader(Path('reader'))


class TimerTests(unittest.TestCase):
    def setUp(self):
        c = self.c = fixtures.ApprovedEventTests()
        self.addCleanup(c.doCleanups)
        c.setUp()
        c.setup_event()
        self.bench = c.work.with_name('staging')
        self.bench.mkdir()
        c.work.rename(self.bench / DIGEST)
        parent = c.work.with_name('operator-approval')
        parent.mkdir(mode=0o750)
        self.registry = parent / 'approved'
        self.registry.mkdir(mode=0o750)
        self.file = self.registry / (DIGEST + '.json')
        self.file.write_text(json.dumps(dict(status='approved', **asdict(c.record))))
        self.file.chmod(0o640)
        self.args = dict(registry=self.registry, owner_uid=os.geteuid(), base=c.base,
                         journal=c.journal, bench=self.bench, reader=Path('/operator/get'),
                         after_version_code=6)
        self.enterContext(patch.object(tick, 'trusted_reader', return_value='/operator/get'))
        # File ownership is synthetic only for the independent approval registry.
        import approval_registry
        directory = approval_registry._directory
        def as_reader(fd, owner):
            with patch.object(os, 'geteuid', return_value=owner + 1):
                return directory(fd, owner)
        self.enterContext(patch.object(approval_registry, '_directory', as_reader))
        self.get = self.enterContext(patch.object(tick, 'readback',
                                    side_effect=lambda _, path, limit: c.get(path, limit)))

    def test_publish_once_then_idle(self):
        self.assertEqual(DIGEST, tick.run(**self.args))
        self.assertEqual(DIGEST, p._sha((self.c.live / p.APK).read_bytes()))
        self.assertEqual({*p.PAGES, '/' + p.APK}, {r[0] for r in self.c.history})
        self.get.reset_mock()
        self.assertIsNone(tick.run(**self.args))
        self.get.assert_not_called()

    def test_unavailable_channel_cannot_confirm_delivery(self):
        self.get.side_effect = subprocess.TimeoutExpired('operator', 30)
        with self.assertRaises(subprocess.TimeoutExpired):
            tick.run(**self.args)
        self.assertEqual(self.c.blank, p._read(self.c.live))

    def test_public_or_linked_directory_rejected_before_poll(self):
        link = self.bench.with_name('linked')
        link.symlink_to(self.bench)
        for changes in ({'journal': self.c.live}, {'bench': link},
                        {'base': self.bench}, {'registry': self.c.live}):
            with self.subTest(changes=changes), self.assertRaises(p.Refused):
                tick.run(**(self.args | changes))
        self.get.assert_not_called()
