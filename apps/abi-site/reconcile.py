"""Poll the operator registry for approved Abihub releases after restart or rotation."""
from dataclasses import asdict
import json
import os
from pathlib import Path
import re

import approval_registry as registry
import approved_event as events
from local_delivery import deliver_local
import publish as p


def reconcile(base, journal, digests, lookup, work_for, outside_get, *, after_version_code):
    if type(after_version_code) is not int or after_version_code < 6:
        raise p.Refused('Historical floor required')
    with events._journal(journal) as fd:
        # An explicitly revoked APK must come down even when unrelated records
        # or a damaged version cursor prevent any subsequent promotion.
        current = None
        live = Path(base) / 'abi-public'
        apk = live / p.APK
        if live.is_symlink() or apk.is_symlink():
            raise p.Refused('Unexpected site link')
        active = p._sha(apk.read_bytes()) if apk.is_file() else None
        # The incident predates the registry. A digest in the notes is only a
        # hint: withdraw_v6 checks the full tree again under the destination lock.
        if active == p.V6 or (active is None and
                              p.V6.encode() in p._read(live).get(p.PAGES['/atualizacoes/'], b'')):
            p.withdraw_v6(Path(base), outside_get)
            return None
        if active is not None:
            current = lookup(active)
            if current is None:
                with p._destination(Path(base), outside_get) as args:
                    p._active_approval(*args, lookup, outside_get)
                raise p.Refused('Active decision changed during poll')
            p._validate_approval(active, current)

        cursor = events._read_cursor(fd)
        candidates = {}
        for digest in digests:
            decision = lookup(digest)
            if decision is None:
                continue
            code = p._validate_approval(digest, decision).evidence.version_code
            if code <= after_version_code:
                continue
            if code in candidates and candidates[code] != decision:
                raise p.Refused('Ambiguous approved release')
            candidates[code] = decision

        if (current and cursor and cursor['phase'] == 'verified' and cursor['sha256'] == active
                and candidates and candidates[max(candidates)] == current):
            fingerprint = p._sha(json.dumps(asdict(current.evidence), sort_keys=True,
                                            separators=(',', ':')).encode())
            if (cursor['version_code'] != current.evidence.version_code
                    or cursor['evidence_sha256'] != fingerprint
                    or p._current_approval(active, lookup) != current):
                raise p.Refused('Current evidence changed')
            p._checked(live, current.evidence)
            return None

    if not candidates:
        return None
    latest = candidates[max(candidates)]
    event = events.ApprovedReleaseEvent(latest.evidence.sha256, latest.reference)
    return deliver_local(base, journal, event, lookup, work_for, outside_get,
                         after_version_code=after_version_code)


def poll_registry(parent_fd, name, owner_uid, base, journal, work_for, outside_get, *, after_version_code):
    """One timer tick. Enumerate only digest names. Never trust listing contents as approval."""
    with registry.open_registry(parent_fd, name, owner_uid=owner_uid) as lookup:
        def digests():
            fd = os.open(name, os.O_DIRECTORY | os.O_RDONLY | os.O_NOFOLLOW, dir_fd=parent_fd)
            try:
                names = os.listdir(fd)
            finally:
                os.close(fd)
            for filename in names:
                if re.fullmatch('[0-9a-f]{64}[.]json', filename):
                    yield filename[:-5]

        return reconcile(base, journal, digests(), lookup, work_for, outside_get,
                         after_version_code=after_version_code)
