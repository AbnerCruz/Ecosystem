"""Approval-event consumer for Abihub. An event is a hint; the registry is authority.

No subscriber service, secret, network adapter, automatic approval or production defaults.
The operator supplies authenticated lookup, private work resolution, transfer and outside GET.
"""
from contextlib import contextmanager
from dataclasses import asdict, dataclass
import fcntl
import json
import os
from pathlib import Path
import re
import stat
from uuid import uuid4

import publish as p


@dataclass(frozen=True)
class ApprovedReleaseEvent:
    sha256: str
    approval_reference: str


_CURSOR = 'cursor.json'
_HASH = re.compile('[a-f0-9]{64}')


def _digest(value):
    return type(value) is str and _HASH.fullmatch(value) is not None


@contextmanager
def _journal(directory):
    """A dedicated private operator directory; same lock covers cursor and transfer."""
    try:
        fd = os.open(directory, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW)
    except OSError as exc:
        raise p.Refused('Private event journal required') from exc
    try:
        info = os.fstat(fd)
        if info.st_uid != os.geteuid() or info.st_mode & 0o077:
            raise p.Refused('Private event journal required')
        try:
            fcntl.flock(fd, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except BlockingIOError as exc:
            raise p.Refused('Another approval event is running; retry') from exc
        yield fd
    finally:
        os.close(fd)


def _read_cursor(directory_fd):
    try:
        fd = os.open(_CURSOR, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK,
                     dir_fd=directory_fd)
    except FileNotFoundError:
        return None
    except OSError as exc:
        raise p.Refused('Invalid event cursor') from exc
    try:
        info = os.fstat(fd)
        if (not stat.S_ISREG(info.st_mode) or info.st_nlink != 1 or
                info.st_uid != os.geteuid() or info.st_mode & 0o077):
            raise p.Refused('Invalid event cursor')
        with os.fdopen(fd, 'rb', closefd=False) as source:
            data = source.read(4097)
        if len(data) > 4096:
            raise p.Refused('Invalid event cursor')
        try:
            cursor = json.loads(data)
        except (ValueError, UnicodeError) as exc:
            raise p.Refused('Invalid event cursor') from exc
        keys = {'version_code', 'sha256', 'evidence_sha256', 'phase'}
        if (type(cursor) is not dict or set(cursor) - {'last_verified'} != keys
                or type(cursor['version_code']) is not int or cursor['version_code'] <= 6
                or not _digest(cursor['sha256']) or not _digest(cursor['evidence_sha256'])
                or cursor['phase'] not in ('pending', 'verified')):
            raise p.Refused('Invalid event cursor')
        if 'last_verified' in cursor:
            last = cursor['last_verified']
            if (cursor['phase'] != 'pending' or type(last) is not dict
                    or set(last) != {'version_code', 'sha256'} or not _digest(last['sha256'])
                    or type(last['version_code']) is not int
                    or not p.FIRST_PUBLIC_CODE <= last['version_code'] < cursor['version_code']):
                raise p.Refused('Invalid verified predecessor')
        return cursor
    finally:
        os.close(fd)


def _write_cursor(directory_fd, cursor):
    # fsync before transfer: a crash can lose an acknowledgement, never the reserved high-water mark.
    tmp = '.cursor-' + uuid4().hex
    fd = os.open(tmp, os.O_WRONLY | os.O_CREAT | os.O_EXCL | os.O_NOFOLLOW, 0o600,
                 dir_fd=directory_fd)
    try:
        with os.fdopen(fd, 'w', encoding='utf-8') as out:
            json.dump(cursor, out, sort_keys=True, separators=(',', ':'))
            out.flush()
            os.fsync(out.fileno())
        os.replace(tmp, _CURSOR, src_dir_fd=directory_fd, dst_dir_fd=directory_fd)
        os.fsync(directory_fd)
    finally:
        try:
            os.unlink(tmp, dir_fd=directory_fd)
        except FileNotFoundError:
            pass


def _release_cursor(evidence, phase):
    fields = asdict(evidence)
    # Preserve the fingerprint of receipts written before upgrade evidence existed.
    if evidence.upgrade_from_sha256 is None and evidence.upgrade_approval_reference is None:
        del fields['upgrade_from_sha256'], fields['upgrade_approval_reference']
    return {'version_code': evidence.version_code, 'sha256': evidence.sha256,
            'evidence_sha256': p._sha(json.dumps(fields, sort_keys=True,
                                                 separators=(',', ':')).encode()),
            'phase': phase}


def consume_approved(journal, notification, lookup, work_for, transfer, get, *, after_version_code):
    """Consume one authenticated registry notification with at-least-once delivery.

    `work_for(approval)` is a trusted local resolver, not a path received in the event.
    `after_version_code` is the operator's trusted historical floor, not from the event.
    Return the APK hash only after the independently observed site and current approval agree.
    Do not acknowledge an exception; retry the same event via the authorized operator.
    """
    return _consume(journal, notification, lookup, work_for, lambda _approval, _last: transfer,
                    get, after_version_code=after_version_code)


def _consume(journal, notification, lookup, work_for, bind_transfer, get, *, after_version_code):
    if (type(notification) is not ApprovedReleaseEvent or not _digest(notification.sha256) or
            type(notification.approval_reference) is not str or not notification.approval_reference.strip()):
        raise p.Refused('Expected an approval registry notification')
    if type(after_version_code) is not int or after_version_code < 6:
        raise p.Refused('Trusted historical version floor required')
    digest = notification.sha256
    with _journal(journal) as journal_fd:
        approval = p._current_approval(digest, lookup)
        if approval.reference != notification.approval_reference:
            raise p.Refused('Different approval notification')
        evidence = approval.evidence
        if evidence.version_code <= after_version_code:
            raise p.Refused('Older release at or below the trusted historical floor')

        def bound_lookup(requested):
            record = lookup(requested)
            if requested != digest or record != approval:
                raise p.Refused('Approval changed during event delivery')
            return record

        target = _release_cursor(evidence, 'pending')
        cursor = _read_cursor(journal_fd)
        duplicate = cursor is not None and target['version_code'] == cursor['version_code']
        if cursor is not None:
            if target['version_code'] < cursor['version_code']:
                raise p.Refused('Older approved release refused')
            if duplicate and any(target[k] != cursor[k] for k in ('sha256', 'evidence_sha256')):
                raise p.Refused('Conflicting release at the same version code')

        work = Path(work_for(approval))
        files = p._checked(work / 'public', evidence)
        p._current_approval(digest, bound_lookup)
        if duplicate and cursor['phase'] == 'verified':
            # A stored receipt is not a public GET. Recheck without another upload.
            observed = p._outside(get, files)
            p._current_approval(digest, bound_lookup)
            return observed

        # A reservation is not a publication. Keep only the last confirmed public
        # identity across interrupted deliveries, under the same journal lock.
        last = None
        if cursor:
            last = (dict(version_code=cursor['version_code'], sha256=cursor['sha256'])
                    if cursor['phase'] == 'verified' else cursor.get('last_verified'))
            if last and last['version_code'] < max(p.FIRST_PUBLIC_CODE, after_version_code):
                last = None

        def read_last_verified():
            # The receiver reads only this locked journal, never a field from the event.
            if _read_cursor(journal_fd) != cursor:
                raise p.Refused('Event cursor changed')
            return last['sha256'] if last else None

        transfer = bind_transfer(approval, read_last_verified)
        if not duplicate:
            cursor = dict(target, last_verified=last) if last else target
            _write_cursor(journal_fd, cursor)
        # Never fabricate a release or send work/raw APK. This path invokes the real publisher,
        # including its frozen output and independent external response verification.
        observed = p.send_approved(work, evidence, bound_lookup, transfer, get)
        p._current_approval(digest, bound_lookup)
        _write_cursor(journal_fd, dict(target, phase='verified'))
        return observed
