"""Read-only Linux approval lookup for a separate, trusted operator UID."""
from contextlib import contextmanager
import json
import os
import re
import stat

import publish as p


_DIGEST = re.compile('[0-9a-f]{64}')
_LIMIT = 16384


def _unique(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise p.Refused('Ambiguous registry record')
        result[key] = value
    return result


def _decode(digest, data):
    record = json.loads(data.decode('utf-8'), object_pairs_hook=_unique)
    if (type(record) is not dict or set(record) != {'status', 'reference', 'evidence'}
            or record['status'] not in ('approved', 'revoked')):
        raise p.Refused('Unknown decision')
    fields = record['evidence']
    if (type(fields) is not dict or type(fields.get('starts')) is not list
            or not _DIGEST.fullmatch(fields.get('site_sha256', ''))):
        raise p.Refused('Incomplete evidence')
    fields['starts'] = tuple(fields['starts'])
    approval = p.Approval(record['reference'], p.Evidence(**fields))
    p._validate_approval(digest, approval)
    for label in (approval.reference, approval.evidence.version_name):
        if not label.isprintable() or label.strip() != label:
            raise p.Refused('Ambiguous registry label')
    return approval if record['status'] == 'approved' else None


def _directory(fd, owner):
    info = os.fstat(fd)
    if (not stat.S_ISDIR(info.st_mode) or info.st_uid != owner or
            stat.S_IMODE(info.st_mode) not in (0o700, 0o750, 0o710, 0o550, 0o510)
            or os.geteuid() in (0, owner)):
        raise p.Refused('Independent operator directory required')
    return info


def _file(info, owner):
    if (not stat.S_ISREG(info.st_mode) or info.st_uid != owner or info.st_nlink != 1
            or stat.S_IMODE(info.st_mode) not in (0o440, 0o640)
            or not 0 < info.st_size <= _LIMIT):
        raise p.Refused('Unsafe registry file')
    return info.st_dev, info.st_ino, info.st_size, info.st_mtime_ns, info.st_ctime_ns


def _read(directory, owner, digest):
    if type(digest) is not str or not _DIGEST.fullmatch(digest):
        raise p.Refused('Invalid APK digest')
    name = digest + '.json'
    before = _file(os.stat(name, dir_fd=directory, follow_symlinks=False), owner)
    fd = os.open(name, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK, dir_fd=directory)
    try:
        if before != _file(os.fstat(fd), owner):
            raise p.Refused('Registry record changed before open')
        body = os.read(fd, _LIMIT + 1)
        if len(body) != before[2]:
            raise p.Refused('Incomplete registry read')
        result = _decode(digest, body)
        after = os.stat(name, dir_fd=directory, follow_symlinks=False)
        if before != _file(os.fstat(fd), owner) or before != _file(after, owner):
            raise p.Refused('Registry record changed during lookup')
        return result
    finally:
        os.close(fd)


@contextmanager
def open_registry(parent_fd, name, *, owner_uid):
    """Caller pins the trusted parent. Use the yielded lookup only inside this block."""
    if (type(owner_uid) is not int or owner_uid < 0 or type(name) is not str
            or not re.fullmatch('[A-Za-z0-9_-]+', name)):
        raise p.Refused('Invalid registry configuration')
    try:
        parent = os.dup(parent_fd)
        try:
            _directory(parent, owner_uid)
            directory = os.open(name, os.O_DIRECTORY | os.O_NOFOLLOW | os.O_RDONLY, dir_fd=parent)
        except BaseException:
            os.close(parent)
            raise
    except OSError as exc:
        raise p.Refused('Cannot open registry') from exc

    def check():
        _directory(parent, owner_uid)
        pinned = _directory(directory, owner_uid)
        if not os.path.samestat(pinned, os.stat(name, dir_fd=parent, follow_symlinks=False)):
            raise p.Refused('Registry replaced')

    def lookup(digest):
        if directory is None:
            raise p.Refused('Registry closed')
        try:
            check()
            result = _read(directory, owner_uid, digest)
            check()
            return result
        except (OSError, TypeError, ValueError, RecursionError) as exc:
            raise p.Refused('Registry unavailable or malformed') from exc

    try:
        check()
        yield lookup
    finally:
        os.close(directory)
        directory = None
        os.close(parent)
