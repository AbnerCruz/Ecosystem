"""Same-host delivery. The event never controls paths, approval or readback."""
from pathlib import Path, PurePosixPath
from tempfile import TemporaryDirectory

import approved_event
import publish as p


def relative_file(name):
    if type(name) is not str or not name or '\\' in name or '\0' in name:
        raise p.Refused('Invalid site path')
    path = PurePosixPath(name)
    if path.is_absolute() or not path.parts or '..' in path.parts or str(path) != name:
        raise p.Refused('Invalid site path')
    return path


def _copy(directory, files):
    # Never import, execute, unpack or link anything from the bench.
    for name, content in files.items():
        target = directory / relative_file(name)
        target.parent.mkdir(parents=True, exist_ok=True)
        with target.open('xb') as stream:
            if stream.write(content) != len(content):
                raise p.Refused('Incomplete site transfer')


def deliver_local(base, journal, notification, lookup, work_for, outside_get, *, after_version_code):
    """Trusted operator paths on the signing host. outside_get must run off-host."""
    base = Path(base)
    if base.is_symlink() or not base.is_dir() or (base / 'abi-public').is_symlink():
        raise p.Refused('Dedicated site parent required')
    base = base.resolve(strict=True)
    live = base / 'abi-public'

    def private(path):
        path = Path(path)
        if path.is_symlink() or path.resolve(strict=True).is_relative_to(live):
            raise p.Refused('Private input expected outside the site')
        return path.resolve(strict=True)

    def locate(approval):
        work = private(work_for(approval))
        private(work / 'public')
        return work

    def transfer(approval, files, external):
        with TemporaryDirectory(dir=base, prefix='.abi-incoming-') as tmp:
            incoming = Path(tmp)
            _copy(incoming, files)
            if p._checked(incoming, approval.evidence) != files:
                raise p.Refused('Transfer differs from bench')
            return p.activate(base, incoming, approval, lookup, external)

    return approved_event.consume_approved(private(journal), notification, lookup,
                                           locate, transfer, outside_get,
                                           after_version_code=after_version_code)
