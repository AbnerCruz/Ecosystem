"""One Linux timer invocation. All inputs come from the operator, never a release."""
import argparse
import os
from pathlib import Path
import stat
import subprocess
import sys

import publish as p
from reconcile import poll_registry


def trusted_reader(path):
    # The reader is installed separately, not supplied by the publisher or bench.
    if not path.is_absolute() or path.resolve(strict=True) != path:
        raise p.Refused('Absolute reader without links required')
    for item in (path, *path.parents):
        info = item.lstat()
        if info.st_uid != 0 or info.st_mode & 0o022:
            raise p.Refused('Untrusted external reader')
    if (not path.is_file() or path.stat().st_mode & (stat.S_ISUID | stat.S_ISGID)
            or not os.access(path, os.X_OK)):
        raise p.Refused('Regular non-privileged reader required')
    return str(path)


def readback(reader, path, limit):
    # Fixed operator client. It runs https_get off-host and bounds the reply there.
    if path not in (*p.PAGES, '/' + p.APK) or type(limit) is not int or limit < 0:
        raise p.Refused('Invalid external request')
    result = subprocess.run([reader, path, str(limit)], check=True, timeout=30,
                            stdin=subprocess.DEVNULL, stdout=subprocess.PIPE,
                            stderr=subprocess.DEVNULL, env={'PATH': '/usr/bin:/bin'}, cwd='/')
    status, separator, body = result.stdout.partition(b'\n')
    if separator and status == b'200' and len(body) == limit:
        return 200, body
    if (path == '/' + p.APK and limit == 0 and separator and
            status in (b'404', b'410') and len(body) <= 1):
        return int(status), body
    raise p.Refused('Unexpected external response')


def run(*, registry, owner_uid, base, journal, bench, reader, after_version_code):
    client = trusted_reader(reader)
    roots = (base, journal, registry.parent, bench)
    for root in (*roots, registry, base / 'abi-public'):
        if not root.is_absolute() or not root.is_dir() or root.resolve(strict=True) != root:
            raise p.Refused('Dedicated real directories required')
    if any(a.is_relative_to(b) for i, a in enumerate(roots)
           for j, b in enumerate(roots) if i != j):
        raise p.Refused('Overlapping operator paths')
    parent = os.open(registry.parent, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW)
    try:
        return poll_registry(parent, registry.name, owner_uid, base, journal,
                             lambda approval: bench / approval.evidence.sha256,
                             lambda path, limit: readback(client, path, limit),
                             after_version_code=after_version_code)
    finally:
        os.close(parent)


def main():
    parser = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    for arg in ('registry', 'base', 'journal', 'bench', 'reader'):
        parser.add_argument('--' + arg, type=Path, required=True)
    for arg in ('owner-uid', 'after-version-code'):
        parser.add_argument('--' + arg, type=int, required=True)
    args = parser.parse_args()
    try:
        result = run(**vars(args))
    except Exception as failure:
        # Never log arbitrary paths, registry data or output from the external client.
        print('Publication cycle stopped:', type(failure).__name__, file=sys.stderr)
        return 1
    print('Verified APK ' + result if result else 'Cycle complete, no promotion')
    return 0


if __name__ == '__main__':
    sys.exit(main())
