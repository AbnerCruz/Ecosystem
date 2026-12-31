"""Abihub operator hooks. No credentials, transport, automatic approval or live defaults."""
from contextlib import contextmanager
import ctypes
from dataclasses import asdict, dataclass
import fcntl
import hashlib
from http.client import HTTPSConnection
import json
import os
from pathlib import Path
import re
import subprocess
import sys
from tempfile import TemporaryDirectory, mkdtemp
from types import MappingProxyType

from abihub_proof import (APK, CERT, PACKAGE, PROBE, eligible_name, download_markup,
                          launches, manifest_version, release_label)

BUILD = Path(__file__).resolve().with_name('build.py')
PAGES = {'/': 'index.html', '/docs/abihub/': 'docs/abihub/index.html',
         '/atualizacoes/': 'atualizacoes/index.html'}
FIRST_PUBLIC_CODE = 9
V6 = 'e49c4ea9e6fa55df6ce70b3921558b418f7429ef92b99e1d489e167ad3b1565c'


class Refused(RuntimeError):
    pass


@dataclass(frozen=True)
class Evidence:
    package: str
    version_code: int
    version_name: str
    certificate: str
    sha256: str
    starts: tuple[str, str]
    probe_sha256: str
    site_sha256: str
    # A clean install is not an update proof. The independent operator writes
    # this pair only after exercising the exact candidate over the exact APK
    # currently public. The opaque reference is not derived by this module: it
    # names that manual, versioned decision in the protected registry.
    upgrade_from_sha256: str | None = None
    upgrade_approval_reference: str | None = None


@dataclass(frozen=True)
class Approval:
    """Only from the operator's authenticated record, never from the transferred tree."""
    reference: str
    evidence: Evidence


def _sha(data):
    return hashlib.sha256(data).hexdigest()


def _site_hash(files):
    manifest = sorted((name, len(data), _sha(data)) for name, data in files.items())
    return _sha(json.dumps(manifest, separators=(',', ':')).encode())


def _read(root, allowed=None):
    """Capture bytes once. Never serve the incoming directory or run its contents."""
    if root.is_symlink() or not root.is_dir():
        raise Refused('Expected a dedicated site directory')
    files = {}
    for path in root.rglob('*'):
        if path.is_symlink() or not (path.is_dir() or path.is_file()):
            raise Refused('Unexpected site entry')
        if path.is_dir() and not any(path.iterdir()):
            raise Refused('Unexpected empty folder')
        if path.is_file():
            name = path.relative_to(root).as_posix()
            if allowed is not None and name not in allowed:
                raise Refused('File outside the static site')
            if path.stat().st_nlink != 1:
                raise Refused('Linked site file')
            files[name] = path.read_bytes()
    return files


def _build(work):
    return subprocess.check_output([sys.executable, '-E', '-s', '-B', str(BUILD)],
                                   cwd=work, text=True)


def prepare(signed, work):
    """Trusted Android bench. Return evidence for review, with only work/public eligible."""
    work.mkdir(mode=0o700)
    work = work.resolve(strict=True)
    apk = work / APK
    payload = signed.read_bytes()
    digest = _sha(payload)
    apk.write_bytes(payload)

    def manifest(field):
        return subprocess.check_output(['apkanalyzer', 'manifest', field, apk],
                                       cwd=work, text=True).strip()

    name = manifest('version-name')
    try:
        code, _ = manifest_version(name, manifest('version-code'))
    except ValueError as error:
        raise Refused('Non-eligible pilot version') from error
    if digest == V6:
        raise Refused('Non-eligible pilot version')
    if apk.read_bytes() != payload:
        raise Refused('Input changed during manifest check')
    probe_hash = _sha(PROBE.read_bytes())
    starts = tuple(_build(work).splitlines())
    files = _read(work / 'public')
    if starts != launches(digest) or files.get(APK) != payload or _sha(PROBE.read_bytes()) != probe_hash:
        raise Refused('No matching fresh launch proof')
    evidence = Evidence(PACKAGE, code, name, CERT, digest, starts, probe_hash, _site_hash(files))
    _check_labels(files, evidence)
    return evidence


def _validate_approval(digest, approval):
    if (type(approval) is not Approval or type(approval.reference) is not str
            or not approval.reference.strip()):
        raise Refused('Missing registered approval')
    evidence = approval.evidence
    if (type(evidence) is not Evidence or evidence.package != PACKAGE or
            evidence.certificate != CERT or type(evidence.version_code) is not int or
            evidence.version_code <= 6 or not eligible_name(evidence.version_name) or
            evidence.sha256 != digest or
            digest == V6 or not re.fullmatch('[a-f0-9]{64}', digest) or
            not re.fullmatch('[a-f0-9]{64}', evidence.probe_sha256) or
            evidence.starts != launches(evidence.sha256)):
        raise Refused('Invalid pilot evidence')
    pair = (evidence.upgrade_from_sha256, evidence.upgrade_approval_reference)
    # Code 9 is the canonical first public alpha. A later code is an update
    # even if the site was withdrawn or is temporarily blank; removing the APK
    # must never turn a candidate back into a clean-install decision.
    if evidence.version_code > FIRST_PUBLIC_CODE and pair == (None, None):
        raise Refused('Missing update evidence after the public alpha')
    if pair != (None, None):
        previous, reference = pair
        if (type(previous) is not str or not re.fullmatch('[a-f0-9]{64}', previous)
                or previous == evidence.sha256 or reference != approval.reference
                or len(reference) > 128 or not reference.isprintable()):
            raise Refused('Invalid update evidence')
    return approval


def _require_current_probe(evidence):
    # The old probe and the cold-start probe emit identical PASS lines.
    if evidence.probe_sha256 != _sha(PROBE.read_bytes()):
        raise Refused('Different Android launch probe')


def _current_approval(digest, lookup):
    approval = _validate_approval(digest, lookup(digest))
    _require_current_probe(approval.evidence)
    return approval


def _check_labels(files, evidence):
    try:
        label = release_label(evidence.version_name, evidence.version_code)
    except ValueError as error:
        raise Refused('Invalid public version') from error
    button, notes = download_markup(evidence.sha256, label=label)
    for name in PAGES.values():
        fragment = notes if name == PAGES['/atualizacoes/'] else button
        if files.get(name, b'').count(fragment.encode()) != 1:
            raise Refused('Site version differs from the approved manifest')


def _checked(root, evidence, allowed=None):
    files = _read(root, allowed)
    if (not files.get(APK) or _sha(files[APK]) != evidence.sha256 or
            any(b'href="/Abihub.apk"' not in files.get(name, b'') for name in PAGES.values()) or
            f'<code>{evidence.sha256}</code>'.encode() not in files[PAGES['/atualizacoes/']] or
            _site_hash(files) != evidence.site_sha256):
        raise Refused('Site differs from the approved builder output')
    _check_labels(files, evidence)
    return files


def send_approved(work, evidence, lookup, transfer, get):
    """Give the existing limited transport only the frozen output, never Hub.apk or work."""
    approval = _current_approval(evidence.sha256, lookup)
    if approval.evidence != evidence:
        raise Refused('Approval does not cover this Android run')
    files = _checked(work / 'public', evidence)
    # The outside caller sees the actual responses. A transport returning a local
    # checksum (or even the requested digest) has not completed a public GET.
    responses = {}

    def external(path, limit):
        responses[path] = get(path, limit)
        return responses[path]

    observed = transfer(approval, MappingProxyType(files), external)
    if observed != evidence.sha256:
        raise Refused('No matching external confirmation')
    return _outside(lambda path, limit: responses.get(path, (0, b'')), files)


def https_get(host, path, limit):
    """Run on the external side of the operator channel. Direct GET, no redirects."""
    if path not in (*PAGES, '/' + APK):
        raise Refused('Unexpected verification path')
    connection = HTTPSConnection(host, timeout=20)
    try:
        connection.request('GET', path, headers={'Accept-Encoding': 'identity'})
        response = connection.getresponse()
        if response.status == 200 and response.length not in (None, limit):
            raise Refused('External response length differs')
        return response.status, response.read(limit + 1)
    finally:
        connection.close()


def _outside(get, files):
    expected = files.get(APK)
    status, data = get('/' + APK, len(expected or b''))
    if expected is None:
        if status not in (404, 410):
            raise Refused('External APK withdrawal unconfirmed')
    elif status != 200 or _sha(data) != _sha(expected):
        raise Refused('External APK differs')
    for path, name in PAGES.items():
        if get(path, len(files[name])) != (200, files[name]):
            raise Refused('External site differs')
    return _sha(data) if expected is not None else None


def _exchange(live, staged):
    """Linux renameat2(RENAME_EXCHANGE). Never substitute two non-atomic renames."""
    # No chmod/chown. Refuse staging created under incompatible operator permissions.
    for path in (staged, *staged.rglob('*')):
        old = live / path.relative_to(staged)
        if old == live / APK and not old.exists():
            old = live / 'index.html'
        before, after = old.stat(), path.stat()
        if (before.st_mode, before.st_uid, before.st_gid) != (after.st_mode, after.st_uid, after.st_gid):
            raise Refused('Site permissions differ')
    libc = ctypes.CDLL(None, use_errno=True)
    if not hasattr(libc, 'renameat2'):
        raise Refused('Atomic site exchange unavailable')
    if libc.renameat2(-100, os.fsencode(live), -100, os.fsencode(staged), 2) != 0:
        raise OSError(ctypes.get_errno(), 'Atomic site exchange failed')


def _withdraw(live, clean, blank, current, get):
    """Keep the rejected tree in private custody, outside both staging and rollback."""
    if _read(live, current) != current or _read(clean, blank) != blank:
        raise Refused('Site changed before withdrawal')
    archive = Path(mkdtemp(prefix='.abi-withdrawn-', dir=live.parent)) / 'site'
    clean.rename(archive)
    _exchange(live, archive)
    _outside(get, blank)


def _generated_release_pages(blank, current, digest):
    """Recognize only the exact three generated release pages."""
    button, notes = download_markup()
    # Reconstruct, never trust or copy HTML. Only exact whole pages qualify.
    label = None
    if digest != V6:
        match = re.search(r'<small>Versão ([A-Za-z0-9._+-]{1,128}) · compilação ([1-9][0-9]{0,9})</small>'.encode(),
                          current[PAGES['/atualizacoes/']])
        if match:
            try:
                label = release_label(match[1].decode('ascii'), int(match[2]))
            except ValueError:
                return False
    release_button, release_notes = download_markup(digest, label=label)
    for name in PAGES.values():
        old, new = ((notes, release_notes) if name == PAGES['/atualizacoes/']
                    else (button, release_button))
        if (blank[name].count(old.encode()) != 1 or
                current[name] != blank[name].replace(old.encode(), new.encode())):
            return False
    return True


@contextmanager
def _destination(base, get):
    """Private sibling staging on the same filesystem as the dedicated Abi static root."""
    live = base / 'abi-public'
    fd = os.open(base, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW)
    try:
        fcntl.flock(fd, fcntl.LOCK_EX | fcntl.LOCK_NB)
        with TemporaryDirectory(prefix='.abi-stage-', dir=base) as tmp:
            work = Path(tmp)
            _build(work)  # Clean fallback from trusted code. No uploaded HTML or APK.
            clean = work / 'public'
            blank = _read(clean)
            current = _read(live, blank.keys() | {APK})
            if (APK in blank or any(b'/Abihub.apk' in body for body in blank.values())
                    or current.keys() - {APK} != blank.keys()
                    or any(current[k] != blank[k] for k in blank if k not in PAGES.values())):
                raise Refused('Unrecognized site, leave it untouched')
            # Recovery after an operator has removed the known broken APK but
            # was interrupted before replacing its pages. No arbitrary site is
            # recognized by a missing APK or a single matching link.
            interrupted_v6 = (APK not in current and current != blank and
                              _generated_release_pages(blank, current, V6))
            if _sha(current.get(APK, b'')) == V6 or interrupted_v6:
                _withdraw(live, clean, blank, current, get)
                current = blank
                _build(work)
                if _read(clean) != blank:
                    raise Refused('Clean fallback changed')
            elif current == blank:
                _outside(get, blank)
            yield live, clean, blank, current
    finally:
        os.close(fd)


def withdraw_v6(base, get):
    """Authorized preflight, independent of transfer. No change to a different release."""
    with _destination(base, get) as (_, _, blank, current):
        if current != blank:
            raise Refused('Not the affected v6')


def _restore_previous(live, staged, previous, prior, lookup, get):
    try:
        if (_current_approval(prior.evidence.sha256, lookup) != prior or _read(staged) != previous):
            return False
        _exchange(live, staged)
        digest = _outside(get, previous)
        # A restored APK may lose approval while the public pages are read back.
        return _current_approval(digest, lookup) == prior
    except Exception:
        # A revoked approval, incomplete backup, or stale GET forbids this fallback.
        return False


def _active_approval(live, clean, blank, current, lookup, get):
    if current == blank:
        return None
    if not current.get(APK):
        raise Refused('Unrecognized current site')
    digest = _sha(current[APK])
    # Only an authoritative negative permits withdrawal. A failed lookup must raise.
    record = lookup(digest)
    if record is None:
        # With no approved tree hash, recognize the exact generated pages independently.
        # _destination already checked all other paths and static content.
        if not _generated_release_pages(blank, current, digest):
            raise Refused('Unrecognized site, leave it untouched')
        _withdraw(live, clean, blank, current, get)
        raise Refused('Active approval withdrawn, clean site confirmed')
    prior = _validate_approval(digest, record)
    if prior.evidence.site_sha256 != _site_hash(current):
        raise Refused('Unverified previous release')
    return prior


def _check_blank_upgrade(evidence, read_last_verified):
    if (evidence.version_code > FIRST_PUBLIC_CODE and
            (read_last_verified is None or evidence.upgrade_from_sha256 != read_last_verified())):
        raise Refused('No update proof from the last verified public APK')


def activate(base, incoming, approval, lookup, get, *, read_last_verified=None):
    """Operator receiver. Approval arrives via the trusted control channel, not incoming."""
    with _destination(base, get) as (live, clean, blank, current):
        prior = _active_approval(live, clean, blank, current, lookup, get)
        if type(approval) is not Approval or type(approval.evidence) is not Evidence:
            raise Refused('No operator record')
        evidence = approval.evidence
        if _current_approval(evidence.sha256, lookup) != approval:
            raise Refused('Different operator record')
        source = incoming.resolve(strict=True)
        if (source == base.resolve() or source.is_relative_to(live.resolve())
                or live.resolve().is_relative_to(source)):
            raise Refused('The transfer must be outside the live site')
        files = _checked(incoming, evidence, blank.keys() | {APK})
        if (files.keys() != blank.keys() | {APK} or
                any(files[k] != blank[k] for k in blank if k not in PAGES.values())):
            raise Refused('Not the expected site')
        if prior is None:
            _check_blank_upgrade(evidence, read_last_verified)
        if prior and prior != approval and prior.evidence.version_code >= evidence.version_code:
            raise Refused('Not a newer release')
        if prior and prior != approval:
            if (evidence.upgrade_from_sha256 != prior.evidence.sha256 or
                    evidence.upgrade_approval_reference != approval.reference or
                    approval.reference == prior.reference):
                raise Refused('No update proof from the active APK')
            # Do not displace an approved site if this receiver already knows it
            # cannot restore it. The rollback itself still rechecks the live
            # approval before the exchange and after external verification.
            _require_current_probe(prior.evidence)

        if current != files:
            staged = clean.parent / 'next'
            staged.mkdir()
            for name, data in files.items():
                path = staged / name
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_bytes(data)
            if _current_approval(evidence.sha256, lookup) != approval:
                raise Refused('Approval changed before activation')
            if _checked(staged, evidence) != files or _read(live, current) != current:
                raise Refused('Private stage or live site changed')
            _exchange(live, staged)
        try:
            digest = _outside(get, files)
            if _current_approval(digest, lookup) != approval:
                raise Refused('Approval withdrawn during verification')
            return digest
        except BaseException:
            if not (prior and current != files and
                    _restore_previous(live, staged, current, prior, lookup, get)):
                _exchange(live, clean)
                _outside(get, blank)
            raise


if __name__ == '__main__':
    # Preparation only. There is deliberately no CLI flag or file granting approval.
    if len(sys.argv) != 3:
        raise SystemExit('usage: publish.py SIGNED_APK NEW_PRIVATE_DIRECTORY')
    print(json.dumps(asdict(prepare(Path(sys.argv[1]), Path(sys.argv[2]))), sort_keys=True))
