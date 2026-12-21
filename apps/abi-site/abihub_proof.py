"""Identity and exact receipt format shared by the site builder and receiver."""
from pathlib import Path

PROBE = Path(__file__).resolve().parents[1] / 'hub/tools/check-pilot-launch.sh'
APK = 'Abihub.apk'
PACKAGE = 'io.ecosystem.hub.pilot'
CERT = '3b14d6d48e930f5e434908693a764c027607500e9679c7a610cba6eff81a4b6e'


def launches(digest):
    identity = f'package={PACKAGE} sha256={digest} cert={CERT} api=33'
    return tuple(f'PASS launch {n} {identity}' for n in (1, 2))
