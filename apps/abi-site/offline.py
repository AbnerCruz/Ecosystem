"""Observe the signed Abihub pilot on a fresh, disconnected API 33 emulator only."""
import hashlib
import os
from pathlib import Path
import re
import subprocess
import sys
from tempfile import TemporaryDirectory
import xml.etree.ElementTree as ET

from abihub_proof import APK, CERT, PACKAGE


def require(condition, message):
    if not condition:
        raise SystemExit(message)


def run(*args):
    # Never echo dumpsys, Android UI or tool output from the bench.
    return subprocess.check_output(args, stderr=subprocess.DEVNULL, timeout=90)


def shell(*args):
    return run('adb', 'shell', *args).decode().strip()


def disconnected():
    lines = shell('dumpsys', 'connectivity').splitlines()
    states = [s.strip() for s in lines if s.strip().startswith('Active default network:')]
    require(states == ['Active default network: none'], 'No confirmation of offline state')


def install(apk, digest):
    require(re.fullmatch(r'emulator-[0-9]+', os.getenv('ANDROID_SERIAL', ''))
            and shell('getprop', 'ro.kernel.qemu') == '1', 'Select a disposable emulator')
    require(shell('getprop', 'ro.build.version.sdk') == '33'
            and 'arm64-v8a' in shell('getprop', 'ro.product.cpu.abilist').split(','),
            'Android 13 with ARM64 required')
    require(not shell('pm', 'list', 'packages', PACKAGE), 'Use a clean emulator')
    require(hashlib.sha256(apk.read_bytes()).hexdigest() == digest, 'Wrong signed APK')
    signer = run('apksigner', 'verify', '--print-certs', apk).decode()
    require(f'Signer #1 certificate SHA-256 digest: {CERT}' in signer.splitlines()
            and 'Signer #2' not in signer, 'Unexpected signer')

    def manifest(key):
        return run('apkanalyzer', 'manifest', key, apk).decode().strip()

    version = manifest('version-code')
    require(manifest('application-id') == PACKAGE and manifest('debuggable') == 'false'
            and re.fullmatch('[1-9][0-9]*', version) and int(version) > 6, 'Invalid pilot')
    disconnected()
    run('adb', 'install', apk)
    path = shell('pm', 'path', PACKAGE)
    require(re.fullmatch(r'package:/data/app/[\w./~+=-]+/base\.apk', path), 'Expected a single APK')
    installed = run('adb', 'exec-out', 'cat', path.removeprefix('package:'))
    require(hashlib.sha256(installed).hexdigest() == digest, 'Different bytes installed')
    return version


def unverified():
    lines = [line.strip() for line in shell('pm', 'get-app-links', PACKAGE).splitlines()]
    # API 33 may record a verifier-specific error (>=1024) on a disconnected install.
    host = 'conta.abicruz.com.br: '
    headings = [line for line in lines if line.endswith(':')]
    states = [line[len(host):] for line in lines if line.startswith(host)]
    require(headings == [PACKAGE + ':', 'Domain verification state:']
            and lines[0] == PACKAGE + ':' and len(states) == 1
            and lines.index(host + states[0]) > lines.index('Domain verification state:'),
            'Ambiguous pilot domain status')
    state = states[0]
    # Android 13 Play may asynchronously report legacy_failure on a clean
    # disconnected install. It is a rejection, never an online verification.
    require(state in ('none', 'legacy_failure') or (re.fullmatch('[0-9]+', state) and int(state) >= 1024),
            'Expected an unverified pilot domain')


def resolve(category, *package):
    result = shell('cmd', 'package', 'resolve-activity', '--brief', '-a', 'android.intent.action.MAIN',
                   '-c', 'android.intent.category.' + category, *package)
    component = result.splitlines()[-1] if result else ''
    require(re.fullmatch(r'[a-zA-Z0-9_.]+/[a-zA-Z0-9_.]+', component), 'Unknown Android activity')
    return component


def screen():
    path = '/sdcard/abi-offline.xml'
    shell('rm', '-f', path)
    try:
        shell('uiautomator', 'dump', path)
        return list(ET.fromstring(shell('cat', path)).iter('node'))
    finally:
        shell('rm', '-f', path)


def check_screen(pid):
    disconnected()
    unverified()
    require(shell('pidof', PACKAGE) == pid, 'Pilot process disappeared or changed')
    controls = [node for node in screen() if node.get('package') == PACKAGE]
    buttons = [node for node in controls if node.get('text') == 'Entrar ou criar Conta Abi']
    require(len(buttons) == 1 and buttons[0].get('enabled') == 'false'
            and any('Vínculo da Conta Abi indisponível.' in node.get('text', '') for node in controls),
            'Expected disabled sign-in with unavailable link')
    require(shell('pidof', PACKAGE) == pid, 'Process changed during UI capture')
    disconnected()


def launch(activity, cold):
    disconnected()
    result = shell('am', 'start', '-W', '-a', 'android.intent.action.MAIN', '-c',
                   'android.intent.category.LAUNCHER', '-n', activity).splitlines()
    def field(prefix):
        values = [line[len(prefix):] for line in result if line.startswith(prefix.rstrip())]
        return values[0] if len(values) == 1 and prefix + values[0] in result else None

    expected = 'COLD' if cold else 'HOT'
    ok = field('Status: ') == 'ok'
    target = field('Activity: ') == activity
    state = field('LaunchState: ')
    observed = state if state in ('COLD', 'WARM', 'HOT') else 'unknown'
    require(ok and target and state == expected,
            f'Unexpected launch expected={expected} observed={observed} status_ok={ok} target_ok={target}')


def observe():
    activity = resolve('LAUNCHER', PACKAGE)
    require(activity.startswith(PACKAGE + '/') and activity.endswith('MainActivity'), 'Wrong launcher')
    home = resolve('HOME').split('/')[0]
    require(home != PACKAGE, 'Expected a separate home screen')
    pid = ''
    for _ in range(2):
        shell('am', 'force-stop', PACKAGE)
        launch(activity, cold=True)
        current = shell('pidof', PACKAGE)
        require(re.fullmatch('[1-9][0-9]*', current) and current != pid, 'Expected a new process')
        pid = current
        run('sleep', '12')
        check_screen(pid)

    shell('input', 'keyevent', 'KEYCODE_HOME')
    run('sleep', '2')
    nodes = screen()
    require(any(n.get('package') == home for n in nodes)
            and not any(n.get('package') == PACKAGE for n in nodes), 'HOME transition not observed')
    require(shell('pidof', PACKAGE) == pid, 'Process lost in background')
    launch(activity, cold=False)
    run('sleep', '2')
    check_screen(pid)


def main():
    require(len(sys.argv) == 3, 'Usage: offline.py SIGNED_APK EXPECTED_SHA256')
    digest = sys.argv[2]
    with TemporaryDirectory() as work:
        candidate = Path(work) / APK
        candidate.write_bytes(Path(sys.argv[1]).read_bytes())
        version = install(candidate, digest)
        unverified()
        observe()
    print(f'OFFLINE ONLY package={PACKAGE} versionCode={version} sha256={digest} cold=2 resume=1')


if __name__ == '__main__':
    try:
        main()
    except (OSError, ValueError, ET.ParseError, subprocess.SubprocessError):
        sys.exit('Offline observation incomplete. Check the emulator and Android tools.')
