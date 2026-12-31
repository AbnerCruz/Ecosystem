"""Exercise the offline observer with the same synthetic Android tools as test_launch."""
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

from test_launch import fixture
from test_build import BUILD, DIGEST, PAYLOAD, PIN


# Forward shared commands to the existing fake adb. HOME and the app have distinct screens.
ADB = r'''#!/bin/bash
set -eu
pkg=io.ecosystem.hub.pilot
case "$*" in
 "shell dumpsys connectivity")
    echo network >>log
    if [[ "$CASE" == unknown_network ]]; then echo 'Permission denied'
    elif [[ "$CASE" == online || ( "$CASE" == reconnected && -f away ) ]]; then
        echo 'Active default network: 123'
    else echo 'Active default network: none'; fi;;
 "shell pm get-app-links $pkg")
    state=none
    if [[ "$CASE" == verified ]]; then state=verified; fi
    if [[ "$CASE" == legacy_failure ]]; then state=legacy_failure; fi
    if [[ "$CASE" == manual ]]; then state=approved; fi
    if [[ "$CASE" == verifier_error ]]; then state=1024; fi
    if [[ "$CASE" == unrelated ]]; then
        printf '  %s:\n    Domain verification state:\n  other.package:\n    Domain verification state:\n      conta.abicruz.com.br: none\n' "$pkg"
        exit
    fi
    printf '  %s:\n    Domain verification state:\n      conta.abicruz.com.br: %s\n' "$pkg" "$state";;
 "shell cmd package resolve-activity "*android.intent.category.HOME*) echo "test.home/.Launcher";;
 "shell input keyevent KEYCODE_HOME")
    echo home >>log
    if [[ "$CASE" != stayed ]]; then touch away; fi;;
 "shell am start -W "*)
    if [[ -f away ]]; then
        echo resume >>log
        mv away returned
        state=HOT
        if [[ "$CASE" == duplicate_status ]]; then echo 'Status: timeout'; fi
        if [[ "$CASE" == duplicate_activity ]]; then echo 'Activity: other.app/PRIVATE_SENTINEL'; fi
        if [[ "$CASE" == relaunched ]]; then state=COLD; fi
        printf 'Status: ok\nLaunchState: %s\nActivity: %s/%s.MainActivity\n' "$state" "$pkg" "$pkg"
    else
        echo cold >>log
        exec base/adb "$@"
    fi;;
 "shell pidof $pkg")
    if [[ "$CASE" == changed && -f returned ]]; then echo 7890; else exec base/adb "$@"; fi;;
 "shell cat /sdcard/abi-launch.xml")
    test -f screen
    if [[ -f away ]]; then echo '<hierarchy><node package="test.home"/></hierarchy>'; exit; fi
    enabled=false
    if [[ "$CASE" == enabled ]]; then enabled=true; fi
    status='Entre ou crie sua Conta Abi. Vínculo da Conta Abi indisponível.'
    if [[ "$CASE" == missing_status ]]; then status='Processando'; fi
    printf '<hierarchy><node package="%s" text="%s"/><node package="%s" enabled="%s" clickable="true" text="Entrar ou criar Conta Abi"/></hierarchy>\n' "$pkg" "$status" "$pkg" "$enabled";;
 *) exec base/adb "$@";;
esac
'''


class OfflineTests(unittest.TestCase):
    def observe(self, case):
        with tempfile.TemporaryDirectory() as tmp:
            work = Path(tmp)
            (work / 'base').mkdir()
            for name in ('apksigner', 'apkanalyzer', 'sleep', 'adb', 'base/adb'):
                tool = work / name
                tool.write_text((ADB if name == 'adb' else fixture).replace('abi-launch.xml', 'abi-offline.xml'))
                tool.chmod(0o700)
            (work / 'Abihub.apk').write_bytes(PAYLOAD)
            (work / 'screen').touch()
            env = dict(PATH=f'{tmp}:/usr/bin:/bin', HOME=tmp, TMPDIR=tmp, CASE=case,
                       PIN='0' * 64 if case == 'wrong_cert' else PIN,
                       PILOT_CODE='6' if case == 'old' else '7',
                       ANDROID_SERIAL='phone' if case == 'phone' else 'emulator-5554')
            proc = subprocess.run([sys.executable, '-EsB', str(BUILD.with_name('offline.py')),
                                   'Abihub.apk', '0' * 64 if case == 'bad_hash' else DIGEST],
                                  cwd=work, env=env, capture_output=True, timeout=12)
            self.assertFalse((work / 'public').exists())
            self.assertNotIn(b'PASS launch', proc.stdout + proc.stderr)
            if case in ('offline', 'build_tools_37', 'verifier_error', 'legacy_failure'):
                self.assertEqual(0, proc.returncode, proc.stderr)
                self.assertIn(DIGEST.encode(), proc.stdout)
                events = (work / 'log').read_text().splitlines()
                self.assertEqual(['cold', 'cold', 'home', 'resume'], [e for e in events if e != 'network'])
            else:
                self.assertNotEqual(0, proc.returncode)
                self.assertFalse(proc.stdout)
                self.assertNotIn(b'Traceback', proc.stderr)
                if case in ('duplicate_status', 'duplicate_activity', 'relaunched'):
                    self.assertIn(b'expected=HOT', proc.stderr)
                    self.assertNotIn(b'PRIVATE_SENTINEL', proc.stderr)
                if case in ('old', 'bad_hash', 'wrong_cert', 'bad_package', 'debug', 'phone',
                            'wrong_sdk', 'online', 'unknown_network'):
                    self.assertFalse((work / 'installed').exists())
                if case in ('different_bytes', 'verified', 'manual', 'unrelated'):
                    self.assertFalse((work / 'count').exists())

    def test_no_publication_receipts(self):
        self.observe('offline')
        self.observe('build_tools_37')
        self.observe('verifier_error')
        self.observe('legacy_failure')

    def test_preconditions(self):
        for case in ('phone', 'wrong_sdk', 'old', 'bad_hash', 'wrong_cert', 'bad_package',
                     'debug', 'online', 'unknown_network', 'different_bytes', 'verified', 'manual', 'unrelated'):
            with self.subTest(case=case):
                self.observe(case)

    def test_cold_and_resume_fail_closed(self):
        for case in ('warm', 'reused_pid', 'died', 'stale', 'enabled', 'missing_status',
                     'stayed', 'reconnected', 'relaunched', 'changed', 'duplicate_status', 'duplicate_activity'):
            with self.subTest(case=case):
                self.observe(case)
