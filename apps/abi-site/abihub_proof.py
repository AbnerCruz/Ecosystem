"""Pilot identity, receipts and download markup shared by builder and receiver."""
from pathlib import Path
import re

PROBE = Path(__file__).resolve().parents[1] / 'hub/tools/check-pilot-launch.sh'
APK = 'Abihub.apk'
PACKAGE = 'io.ecosystem.hub.pilot'
CERT = '3b14d6d48e930f5e434908693a764c027607500e9679c7a610cba6eff81a4b6e'


def eligible_name(name):
    # An operator approval cannot override an explicit development marker.
    return (type(name) is str and bool(name.strip()) and
            not re.search(r'(?<![a-z])(?:dev(?:elopment)?|debug|snapshot)(?![a-z])',
                          name, re.IGNORECASE | re.ASCII))


def launches(digest):
    identity = f'package={PACKAGE} sha256={digest} cert={CERT} api=33'
    return tuple(f'PASS launch {n} {identity}' for n in (1, 2))


def download_markup(digest=None):
    """The only fragments that change between a clean site and a pilot release."""
    if digest is None:
        return ('<a class="cta" href="/atualizacoes/">Acompanhar o lançamento →</a>',
                '<p>O primeiro APK assinado do Abihub ainda não está disponível neste site.</p>')
    button = f'<a class="cta" href="/{APK}" download>Baixar Abihub ↓</a>'
    return button, ('<h2>Abihub · Piloto Android</h2><p>Cadastro e login da Conta Abi. '
                    'A recuperação por e-mail ainda não está disponível.</p>'
                    f'{button}<p>SHA-256 do APK</p><code>{digest}</code>')
