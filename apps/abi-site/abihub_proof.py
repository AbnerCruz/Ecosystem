"""Pilot identity, receipts and download markup shared by builder and receiver."""
from pathlib import Path
import re

PROBE = Path(__file__).resolve().with_name('check-pilot-launch.sh')
APK = 'Abihub.apk'
PACKAGE = 'io.ecosystem.hub.pilot'
CERT = '3b14d6d48e930f5e434908693a764c027607500e9679c7a610cba6eff81a4b6e'


def pinned_signer(report):
    """Only after a successful apksigner verify --verbose --print-certs."""
    lines = report.splitlines()
    count = 'Number of signers: 1'
    if lines.count('Verifies') != 1 or lines.count(count) != 1:
        return False
    label = 'Signer #1 '
    if any(line.startswith('V3.0 Signer: ') for line in lines):
        label = 'V3.0 Signer: '
        if [line for line in lines if line.startswith('Verified using v3 scheme')] != [
                'Verified using v3 scheme (APK Signature Scheme v3): true']:
            return False
    # Reject mixed formats and any extra identity, even a repeat of our pin.
    digests = [line for line in lines if 'certificate sha-256 digest' in line.lower()]
    return (digests == [f'{label}certificate SHA-256 digest: {CERT}']
            and all(line.startswith(label) and line.lower().count('signer') == 1 for line in lines
                    if 'signer' in line.lower() and line != count))


def eligible_name(name):
    # An operator approval cannot override an explicit development marker.
    return (type(name) is str and bool(name.strip()) and
            not re.search(r'(?<![a-z])(?:dev(?:elopment)?|debug|snapshot)(?![a-z])',
                          name, re.IGNORECASE | re.ASCII))


def launches(digest):
    identity = f'package={PACKAGE} sha256={digest} cert={CERT} api=33'
    return tuple(f'PASS launch {n} {identity}' for n in (1, 2))


def manifest_version(name, raw_code):
    if not re.fullmatch('[1-9][0-9]{0,9}', raw_code):
        raise ValueError('Invalid version code')
    code = int(raw_code)
    return code, release_label(name, code)


def release_label(name, code):
    # Only canonical manifest values can be rendered or recognized on withdrawal.
    if (not eligible_name(name) or not re.fullmatch(r'[A-Za-z0-9._+-]{1,128}', name)
            or type(code) is not int or not 6 < code <= 2147483647):
        raise ValueError('Invalid release version')
    return f'<small>Versão {name} · compilação {code}</small>'


def download_markup(digest=None, *, label=None):
    """The only fragments that change between a clean site and a pilot release."""
    if digest is None:
        return ('<a class="cta" href="/atualizacoes/">Acompanhar o lançamento →</a>',
                '<p>O primeiro APK assinado do Abihub ainda não está disponível neste site.</p>')
    button = f'<a class="cta" href="/{APK}" download>Baixar Abihub ↓</a>'
    # Retain the exact prior fragments for withdrawal of legacy pages only.
    if label:
        button += '<br>' + label
    return button, ('<h2>Abihub · Piloto Android</h2><p>Cadastro e login da Conta Abi. '
                    'A recuperação por e-mail ainda não está disponível.</p>'
                    f'{button}<p>SHA-256 do APK</p><code>{digest}</code>')
