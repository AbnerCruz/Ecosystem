"""Exercise the operator hooks against real temporary directories and a loopback file server."""
from dataclasses import replace
from functools import partial
import hashlib
from http.client import HTTPConnection
from http.server import HTTPServer, SimpleHTTPRequestHandler
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
from threading import Thread
import unittest
from unittest.mock import Mock, patch

import publish as p
from test_build import DIGEST, PAYLOAD, PIN
from test_launch import fixture


class Handler(SimpleHTTPRequestHandler):
    def log_message(self, *args):
        pass


class PublicationTests(unittest.TestCase):
    def setUp(self):
        root = Path(self.enterContext(tempfile.TemporaryDirectory()))
        self.base, self.work, self.incoming = root / 'operator', root / 'bench', root / 'incoming'
        self.signed = root / 'Hub.apk'
        self.signed.write_bytes(PAYLOAD)
        for name in ('apksigner', 'apkanalyzer', 'adb', 'sleep'):
            tool = root / name
            tool.write_text(fixture)
            tool.chmod(0o700)
        env = dict(PATH=f'{root}:/usr/bin:/bin', TMPDIR=str(root), HOME=str(root),
                   ANDROID_SERIAL='emulator-fixture', CASE='matches', PIN=PIN)
        self.enterContext(patch.dict(os.environ, env, clear=True))
        self.base.mkdir()
        self.live = self.base / 'abi-public'
        p._build(self.base)
        (self.base / 'public').rename(self.live)
        self.blank = p._read(self.live)
        self.records = {}
        self.history = []
        server = HTTPServer(('127.0.0.1', 0), partial(Handler, directory=str(self.live)))
        thread = Thread(target=server.serve_forever, kwargs={'poll_interval': 0.01})
        thread.start()
        self.addCleanup(server.server_close)
        self.addCleanup(thread.join)
        self.addCleanup(server.shutdown)
        # Only the test substitutes plaintext loopback for the operator's external TLS client.
        self.enterContext(patch.object(p, 'HTTPSConnection', HTTPConnection))
        self.host = '127.0.0.1:' + str(server.server_port)

    def get(self, path, limit):
        status, data = p.https_get(self.host, path, limit)
        self.history.append((path, status, hashlib.sha256(data).hexdigest()))
        return status, data

    def test_development_manifest_never_generates_site(self):
        with patch.dict(os.environ, PILOT_NAME='0.0.1-dev.21'):
            with self.assertRaises(p.Refused):
                p.prepare(self.signed, self.work)
        self.assertFalse((self.work / 'public').exists())

    def test_registry_cannot_approve_development_name(self):
        self.review()
        for name in ('0.0.1-dev.21', '1.0+DEV42', '1.0-debug', '2.0-SNAPSHOT', '1.0-development'):
            evidence = replace(self.evidence, version_name=name)
            with self.subTest(name=name), self.assertRaises(p.Refused):
                p._validate_approval(DIGEST, replace(self.record, evidence=evidence))

    def review(self):
        self.evidence = p.prepare(self.signed, self.work)
        self.record = p.Approval('registered-fixture-only', self.evidence)
        self.records[DIGEST] = self.record

    def old_site(self):
        old = b'withdrawn v6 fixture'
        self.enterContext(patch.object(p, 'V6', hashlib.sha256(old).hexdigest()))
        (self.live / p.APK).write_bytes(old)
        for name in p.PAGES.values():
            (self.live / name).write_bytes(b'<a href="/Abihub.apk">old v6</a>')
        self.assertEqual((200, old), self.get('/Abihub.apk', len(old)))
        return old

    def interrupted_v6_withdrawal(self):
        # The operator has already moved the broken binary into private custody.
        # The exact generated v6 HTML still promises the retired download.
        button, notes = p.download_markup()
        release_button, release_notes = p.download_markup(p.V6)
        for name in p.PAGES.values():
            old, new = ((notes, release_notes) if name == p.PAGES['/atualizacoes/']
                        else (button, release_button))
            (self.live / name).write_bytes(self.blank[name].replace(old.encode(), new.encode()))
        return p._read(self.live)

    def test_withdraw_already_moved_v6_repairs_only_exact_generated_pages(self):
        previous = self.interrupted_v6_withdrawal()
        p.withdraw_v6(self.base, self.get)
        self.assert_offline_download()
        archive, = self.base.glob('.abi-withdrawn-*/site')
        self.assertEqual(previous, p._read(archive))
        self.assertEqual(0, archive.parent.stat().st_mode & 0o077)
        self.assertFalse((archive / p.APK).exists())

    def test_interrupted_withdrawal_unknown_page_is_left_untouched(self):
        self.interrupted_v6_withdrawal()
        (self.live / 'index.html').write_bytes(b'operator custom page')
        previous = p._read(self.live)
        with self.assertRaises(p.Refused):
            p.withdraw_v6(self.base, self.get)
        self.assertEqual(previous, p._read(self.live))
        self.assertFalse(list(self.base.glob('.abi-withdrawn-*')))

    def test_activation_recovers_interrupted_v6_before_applying_approval(self):
        self.interrupted_v6_withdrawal()
        self.review()
        self.upload(p._read(self.work / 'public'))
        self.assertEqual(DIGEST, p.activate(self.base, self.incoming, self.record,
                                             self.records.get, self.get))
        self.assertEqual([404, 200], [s for path, s, _ in self.history if path == '/Abihub.apk'])

    def test_first_public_code_nine_can_start_from_blank_without_update_pair(self):
        self.signed.write_bytes(b'first public alpha fixture')
        os.environ['PILOT_CODE'] = '9'
        evidence = p.prepare(self.signed, self.work)
        approval = p.Approval('public-alpha-9', evidence)
        self.records[evidence.sha256] = approval
        self.upload(p._read(self.work / 'public'))
        self.assertEqual(evidence.sha256,
                         p.activate(self.base, self.incoming, approval,
                                    self.records.get, self.get))

    def test_blank_site_does_not_turn_code_above_nine_into_clean_install(self):
        self.signed.write_bytes(b'candidate after public alpha fixture')
        os.environ['PILOT_CODE'] = '10'
        evidence = p.prepare(self.signed, self.work)
        approval = p.Approval('candidate-10-without-upgrade', evidence)
        self.records[evidence.sha256] = approval
        self.upload(p._read(self.work / 'public'))
        with self.assertRaisesRegex(p.Refused, 'Missing update evidence'):
            p.activate(self.base, self.incoming, approval,
                       self.records.get, self.get)
        self.assert_offline_download()

    def test_direct_activation_cannot_assume_a_predecessor_on_a_blank_site(self):
        os.environ['PILOT_CODE'] = '10'
        evidence = replace(p.prepare(self.signed, self.work),
                           upgrade_from_sha256='b' * 64, upgrade_approval_reference='fixture-10')
        approval = p.Approval('fixture-10', evidence)
        self.records[evidence.sha256] = approval
        self.upload(p._read(self.work / 'public'))
        with self.assertRaises(p.Refused):
            p.activate(self.base, self.incoming, approval, self.records.get, self.get)
        self.assert_offline_download()

    def upload(self, files):
        self.incoming.mkdir()
        for name, data in files.items():
            dest = self.incoming / name
            dest.parent.mkdir(parents=True, exist_ok=True)
            dest.write_bytes(data)

    def receive(self, approval, files, external):
        self.upload(files)
        return p.activate(self.base, self.incoming, approval, self.records.get, external)

    def publish(self, transport=None):
        return p.send_approved(self.work, self.evidence, self.records.get, transport or self.receive,
                               self.get)

    def assert_offline_download(self):
        self.assertEqual(self.blank, p._read(self.live))
        self.assertEqual(404, self.get('/Abihub.apk', 1)[0])
        for url, name in p.PAGES.items():
            status, body = self.get(url, len(self.blank[name]))
            self.assertEqual(200, status)
            self.assertNotIn(b'/Abihub.apk', body)

    def test_approved_android_output_replaces_v6_and_serves_exact_bytes(self):
        old = self.old_site()
        self.review()
        self.assertEqual(('same-visible-version', 7, PIN, DIGEST, p.launches(DIGEST)),
                         (self.evidence.version_name, self.evidence.version_code, self.evidence.certificate,
                          self.evidence.sha256, self.evidence.starts))
        self.assertEqual(['start', 'start'], (self.work / 'count').read_text().splitlines())
        self.signed.write_bytes(b'substitution')
        (self.work / p.APK).write_bytes(b'not the validated output')
        (self.work / 'other').write_bytes(b'private')
        self.assertEqual(DIGEST, self.publish())
        self.assertEqual([200, 404, 200], [s for path, s, _ in self.history if path == '/Abihub.apk'])
        self.assertEqual(self.blank.keys() | {p.APK}, p._read(self.live).keys())
        self.assertEqual((200, PAYLOAD), self.get('/Abihub.apk', len(PAYLOAD)))
        self.assertIn(b'href="/Abihub.apk"', (self.live / 'index.html').read_bytes())
        self.assertIn(DIGEST.encode(), (self.live / 'atualizacoes/index.html').read_bytes())
        self.assertEqual(old, next(self.base.glob('.abi-withdrawn-*/site/Abihub.apk')).read_bytes())
        inode = self.live.stat().st_ino
        self.assertEqual(DIGEST, p.activate(self.base, self.incoming, self.record, self.records.get, self.get))
        self.assertEqual(inode, self.live.stat().st_ino)

    def test_no_approval_foreign_hash_wrong_version_or_missing_launch_never_sent(self):
        self.review()
        send = Mock()
        wrong = [None, True, p.Approval('', self.evidence)] + [
            replace(self.record, evidence=replace(self.evidence, **change)) for change in (
                dict(sha256='0' * 64), dict(package='other'), dict(version_code=6),
                dict(version_code=8), dict(version_name='another'), dict(certificate='0' * 64),
                dict(starts=()), dict(starts=p.launches('1' * 64)),
                dict(starts=self.evidence.starts[:1] * 2), dict(site_sha256='f' * 64))]
        for item in wrong:
            with self.subTest(item=item):
                self.records[DIGEST] = item
                with self.assertRaises(p.Refused):
                    self.publish(send)
        send.assert_not_called()
        self.assert_offline_download()

    def test_same_display_name_cannot_qualify_version_code_six(self):
        os.environ['PILOT_CODE'] = '6'
        with self.assertRaises(p.Refused):
            p.prepare(self.signed, self.work)
        self.assertFalse((self.work / 'installed').exists())
        self.assertFalse((self.work / 'public').exists())
        previous_name = subprocess.check_output(
            ['apkanalyzer', 'manifest', 'version-name', self.work / p.APK], text=True).strip()
        os.environ['PILOT_CODE'] = '7'
        new = p.prepare(self.signed, self.work.with_name('v7'))
        self.assertEqual(previous_name, new.version_name)
        self.assertEqual(7, new.version_code)

    def test_registered_same_apk_and_receipts_from_a_different_probe_do_not_qualify(self):
        self.review()
        self.upload(p._read(self.work / 'public'))
        self.assertEqual(hashlib.sha256(p.PROBE.read_bytes()).hexdigest(), self.evidence.probe_sha256)
        self.evidence = replace(self.evidence, probe_sha256='0' * 64)
        self.records[DIGEST] = replace(self.record, evidence=self.evidence)
        send = Mock()
        with self.assertRaisesRegex(p.Refused, 'Different Android launch probe'):
            self.publish(send)
        send.assert_not_called()
        with self.assertRaisesRegex(p.Refused, 'Different Android launch probe'):
            p.activate(self.base, self.incoming, self.records[DIGEST], self.records.get, self.get)
        self.assert_offline_download()

    def test_preparation_cli_returns_evidence_only(self):
        out = subprocess.check_output([sys.executable, '-B', p.__file__, 'Hub.apk', 'bench'],
                                      cwd=self.signed.parent)
        review = json.loads(out)
        self.assertEqual(DIGEST, review['sha256'])
        self.assertEqual(list(p.launches(DIGEST)), review['starts'])
        self.assertNotIn('reference', review)
        self.assertEqual(self.blank, p._read(self.live))

    def test_changed_builder_output_or_extra_payload_is_not_transferred(self):
        self.review()
        send = Mock()
        out = self.work / 'public'
        for file in (p.APK, 'index.html', 'approval.json', 'Hub.apk'):
            path = out / file
            previous = path.read_bytes() if path.is_file() else None
            path.write_bytes(b'other')
            with self.assertRaises(p.Refused):
                self.publish(send)
            if previous is None:
                path.unlink()
            else:
                path.write_bytes(previous)
        send.assert_not_called()

    def test_partial_transfer_and_changed_apk_do_not_take_over_site(self):
        self.old_site()
        self.review()
        p.withdraw_v6(self.base, self.get)
        self.assert_offline_download()
        inode = self.live.stat().st_ino
        self.upload(p._read(self.work / 'public'))
        for file in (p.APK, 'index.html', 'atualizacoes/index.html'):
            dest = self.incoming / file
            original = dest.read_bytes()
            dest.write_bytes(original[:3])
            with self.assertRaises(p.Refused):
                p.activate(self.base, self.incoming, self.record, self.records.get, self.get)
            dest.write_bytes(original)
        (self.incoming / 'docs/abihub/index.html').unlink()
        with self.assertRaises(p.Refused):
            p.activate(self.base, self.incoming, self.record, self.records.get, self.get)
        self.assertEqual(inode, self.live.stat().st_ino)
        self.assert_offline_download()

    def test_receiver_cannot_use_uploaded_approval_or_lost_authority(self):
        self.review()
        self.upload(p._read(self.work / 'public'))
        for lookup in (lambda digest: None, Mock(side_effect=[self.record, None])):
            with self.assertRaises(p.Refused):
                p.activate(self.base, self.incoming, self.record, lookup, self.get)
        self.assert_offline_download()

    def test_approval_revoked_at_readback_removes_download(self):
        self.review()
        self.upload(p._read(self.work / 'public'))

        def revoke_on_get(path, limit):
            result = self.get(path, limit)
            if path == '/Abihub.apk' and result == (200, PAYLOAD):
                self.records.clear()
            return result

        with self.assertRaises(p.Refused):
            p.activate(self.base, self.incoming, self.record, self.records.get, revoke_on_get)
        self.assert_offline_download()

    def test_no_live_input_or_silent_non_atomic_fallback(self):
        self.review()
        self.upload(p._read(self.work / 'public'))
        with self.assertRaises(p.Refused):
            p.activate(self.base, self.live, self.record, self.records.get, self.get)
        with patch.object(p.ctypes, 'CDLL', return_value=object()), self.assertRaises(p.Refused):
            p.activate(self.base, self.incoming, self.record, self.records.get, self.get)
        self.assert_offline_download()

    def test_receiver_does_not_take_over_new_site_during_transfer(self):
        self.review()
        self.upload(p._read(self.work / 'public'))
        calls = []

        def lookup(digest):
            calls.append(digest)
            if len(calls) == 2:
                (self.live / 'index.html').write_bytes(b'newer operator content')
            return self.record

        with self.assertRaises(p.Refused):
            p.activate(self.base, self.incoming, self.record, lookup, self.get)
        self.assertEqual(b'newer operator content', (self.live / 'index.html').read_bytes())
        self.assertFalse((self.live / p.APK).exists())

    def test_bad_external_download_or_page_rolls_back_to_no_apk(self):
        self.old_site()
        self.review()
        self.upload(p._read(self.work / 'public'))
        for url, failure in [('/Abihub.apk', (200, b'old v6')), ('/Abihub.apk', (302, b'')),
                             ('/Abihub.apk', TimeoutError()), ('/', (200, b'stale home'))]:
            def stale(path, limit):
                status, data = self.get(path, limit)
                if path == url and (self.live / p.APK).exists():
                    if isinstance(failure, Exception):
                        raise failure
                    return failure
                return status, data

            with self.subTest(url=url, failure=failure), self.assertRaises((p.Refused, TimeoutError)):
                p.activate(self.base, self.incoming, self.record, self.records.get, stale)
            self.assert_offline_download()

    def test_foreign_root_and_linked_upload_are_refused(self):
        self.review()
        self.upload(p._read(self.work / 'public'))
        extra = self.live / 'not-abi'
        extra.write_bytes(b'unrelated')
        with self.assertRaises(p.Refused):
            p.activate(self.base, self.incoming, self.record, self.records.get, self.get)
        self.assertEqual(b'unrelated', extra.read_bytes())
        extra.unlink()
        (self.incoming / p.APK).unlink()
        (self.incoming / p.APK).symlink_to(self.signed)
        with self.assertRaises(p.Refused):
            p.activate(self.base, self.incoming, self.record, self.records.get, self.get)
        self.assert_offline_download()

    def test_no_get_confirmation_no_success(self):
        self.review()
        for echo in (True, DIGEST):
            with self.subTest(echo=echo), self.assertRaises(p.Refused):
                self.publish(lambda record, files, external: echo)

    def prepare_update(self):
        self.review()
        self.publish()
        previous = p._read(self.live)
        self.signed.write_bytes(b'next release')
        self.work = self.work.with_name('bench-next')
        self.incoming = self.incoming.with_name('incoming-next')
        os.environ['PILOT_CODE'] = '8'
        self.evidence = p.prepare(self.signed, self.work)
        self.evidence = replace(
            self.evidence,
            upgrade_from_sha256=DIGEST,
            upgrade_approval_reference='next-fixture',
        )
        self.records[self.evidence.sha256] = p.Approval('next-fixture', self.evidence)
        self.upload(p._read(self.work / 'public'))
        return previous

    def test_update_requires_distinct_manual_decision_bound_to_active_bytes(self):
        self.review()
        self.publish()
        previous = p._read(self.live)
        self.signed.write_bytes(b'next release')
        next_work = self.work.with_name('bench-next-proof')
        next_incoming = self.incoming.with_name('incoming-next-proof')
        os.environ['PILOT_CODE'] = '8'
        candidate = p.prepare(self.signed, next_work)

        for change in (
            {},
            {'upgrade_from_sha256': 'f' * 64,
             'upgrade_approval_reference': 'next-proof'},
            {'upgrade_from_sha256': DIGEST,
             'upgrade_approval_reference': 'unregistered-decision'},
        ):
            evidence = replace(candidate, **change)
            approval = p.Approval('next-proof', evidence)
            self.records[evidence.sha256] = approval
            self.incoming = next_incoming
            if not self.incoming.exists():
                self.upload(p._read(next_work / 'public'))
            with self.subTest(change=change), self.assertRaises(p.Refused):
                p.activate(self.base, self.incoming, approval, self.records.get, self.get)
            self.assertEqual(previous, p._read(self.live))

        replayed = replace(
            candidate,
            upgrade_from_sha256=DIGEST,
            upgrade_approval_reference=self.record.reference,
        )
        replayed_approval = p.Approval(self.record.reference, replayed)
        self.records[replayed.sha256] = replayed_approval
        with self.assertRaisesRegex(p.Refused, 'No update proof'):
            p.activate(self.base, self.incoming, replayed_approval,
                       self.records.get, self.get)
        self.assertEqual(previous, p._read(self.live))

        evidence = replace(
            candidate,
            upgrade_from_sha256=DIGEST,
            upgrade_approval_reference='next-proof',
        )
        approval = p.Approval('next-proof', evidence)
        self.records[evidence.sha256] = approval
        self.assertEqual(candidate.sha256,
                         p.activate(self.base, self.incoming, approval, self.records.get, self.get))

    def test_revoked_before_update_withdraws_active_release_and_keeps_it_private(self):
        previous = self.prepare_update()
        del self.records[DIGEST]
        self.history.clear()
        with self.assertRaisesRegex(p.Refused, 'clean site confirmed'):
            p.activate(self.base, self.incoming, self.records[self.evidence.sha256],
                       self.records.get, self.get)
        self.assertEqual(404, self.get('/Abihub.apk', len(PAYLOAD))[0])
        self.assertIn(('/', 200, hashlib.sha256(self.blank['index.html']).hexdigest()), self.history)
        self.assertEqual([404, 404], [s for path, s, _ in self.history if path == '/Abihub.apk'])
        self.assert_offline_download()
        archive, = self.base.glob('.abi-withdrawn-*/site')
        self.assertEqual(0, archive.parent.stat().st_mode & 0o077)
        self.assertEqual(previous, p._read(archive))

    def test_revoked_same_release_retry_does_not_restore_after_unconfirmed_get(self):
        self.review()
        self.publish()
        self.records.clear()

        def stale(path, limit):
            if path == '/Abihub.apk':
                return 200, PAYLOAD
            return self.get(path, limit)

        with self.assertRaisesRegex(p.Refused, 'withdrawal unconfirmed'):
            p.activate(self.base, self.incoming, self.record, self.records.get, stale)
        self.assert_offline_download()
        archive, = self.base.glob('.abi-withdrawn-*/site/Abihub.apk')
        self.assertEqual(PAYLOAD, archive.read_bytes())

    def test_unavailable_or_invalid_registry_does_not_revoke_active_release(self):
        previous = self.prepare_update()
        inode = self.live.stat().st_ino
        for lookup, error in ((Mock(side_effect=TimeoutError), TimeoutError),
                              (Mock(return_value=False), p.Refused)):
            with self.subTest(error=error), self.assertRaises(error):
                p.activate(self.base, self.incoming, self.records[self.evidence.sha256],
                           lookup, self.get)
            lookup.assert_called_once_with(DIGEST)
            self.assertEqual(inode, self.live.stat().st_ino)
            self.assertEqual(previous, p._read(self.live))
            self.assertFalse(list(self.base.glob('.abi-withdrawn-*')))

    def test_revocation_leaves_unrecognized_site_untouched(self):
        self.prepare_update()
        del self.records[DIGEST]
        page = self.live / p.PAGES['/docs/abihub/']
        page.write_bytes(page.read_bytes() + b'<footer>operator notice</footer>')
        previous = p._read(self.live)
        with self.assertRaisesRegex(p.Refused, 'Unrecognized site'):
            p.activate(self.base, self.incoming, self.records[self.evidence.sha256],
                       self.records.get, self.get)
        self.assertEqual(previous, p._read(self.live))
        self.assertFalse(list(self.base.glob('.abi-withdrawn-*')))

    def test_approved_previous_release_or_no_download_if_revoked(self):
        previous = self.prepare_update()
        for revoke in (False, True):
            def stale(path, limit):
                result = self.get(path, limit)
                if path == '/Abihub.apk' and result == (200, b'next release'):
                    if revoke:
                        del self.records[DIGEST]
                    return 200, b'incomplete download'
                return result

            with self.subTest(revoke=revoke), self.assertRaises(p.Refused):
                p.activate(self.base, self.incoming, self.records[self.evidence.sha256],
                           self.records.get, stale)
            self.assertEqual(self.blank if revoke else previous, p._read(self.live))
            if revoke:
                self.assert_offline_download()
            else:
                self.assertEqual((200, PAYLOAD), self.get('/Abihub.apk', len(PAYLOAD)))

    def test_interruption_before_exchange_and_concurrent_writer_leave_site_intact(self):
        self.review()
        self.upload(p._read(self.work / 'public'))
        before = self.live.stat().st_ino
        with p._destination(self.base, self.get), self.assertRaises(BlockingIOError):
            p.activate(self.base, self.incoming, self.record, self.records.get, self.get)
        write = Path.write_bytes

        def interrupted(path, data):
            if path.name == p.APK and path.parent.name == 'next':
                write(path, data[:2])
                raise OSError('transfer interrupted')
            return write(path, data)

        with patch.object(Path, 'write_bytes', interrupted), self.assertRaisesRegex(OSError, 'interrupted'):
            p.activate(self.base, self.incoming, self.record, self.records.get, self.get)
        self.assertEqual(before, self.live.stat().st_ino)
        self.assert_offline_download()

    def test_previous_approval_revoked_during_rollback_get_cannot_stay_live(self):
        self.prepare_update()

        def revoke_during_restore(path, limit):
            result = self.get(path, limit)
            if path == '/Abihub.apk' and result == (200, b'next release'):
                return 200, b'incomplete download'
            if path == '/atualizacoes/' and DIGEST.encode() in result[1]:
                del self.records[DIGEST]
            return result

        with self.assertRaisesRegex(p.Refused, 'External APK differs'):
            p.activate(self.base, self.incoming, self.records[self.evidence.sha256],
                       self.records.get, revoke_during_restore)
        self.assertNotIn(DIGEST, self.records)
        self.assert_offline_download()
