"""Run the real builder and Bash probe against a disposable synthetic Android CLI."""
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

from test_build import BUILD, DIGEST, PAYLOAD, PIN

fixture = r'''#!/bin/bash
set -eu
pkg=io.ecosystem.hub.pilot
case "$0" in
 */apksigner)
  [[ "$1 $2" == 'verify --print-certs' ]]
  echo "Signer #1 certificate SHA-256 digest: $PIN"
  exit;;
 */apkanalyzer)
  [[ "$1" == manifest && -f "$3" ]]
  case "$2" in
   version-code) echo "${PILOT_CODE:-7}";;
   version-name) echo "same-visible-version";;  # v6 and v7 shared the displayed name.
   application-id) if [[ "$CASE" == bad_package ]]; then echo io.ecosystem.hub; else echo "$pkg"; fi;;
   debuggable) if [[ "$CASE" == debug ]]; then echo true; else echo false; fi
     if [[ "$CASE" == bad_analyzer ]]; then exit 9; fi;;
   *) exit 71;;
  esac
  exit;;
 */sleep) [[ "$*" == 12 ]]; exit;;
 */adb) ;;
 *) exit 72;;
esac
case "$*" in
 "shell getprop ro.kernel.qemu") echo 1;;
 "shell getprop ro.build.version.sdk") if [[ "$CASE" == wrong_sdk ]]; then echo 34; else echo 33; fi;;
 "shell getprop ro.product.cpu.abilist") echo 'x86_64,arm64-v8a';;
 "shell pm list packages $pkg") ;;
 "install "*) cp -- "$2" installed; echo Success;;
 "shell pm path $pkg") echo "package:/data/app/~~TEST==/$pkg-TEST==/base.apk";;
 "exec-out cat /data/app/~~TEST==/$pkg-TEST==/base.apk")
   if [[ "$CASE" == different_bytes ]]; then echo "another APK"; else cat installed; fi;;
 "shell cmd package resolve-activity "*) echo "$pkg/$pkg.MainActivity";;
 "shell am force-stop $pkg") ;;
 "shell am start -W "*)
   echo start >>count
   status=ok
   state=COLD
   activity="$pkg/$pkg.MainActivity"
   case "$CASE" in
     timeout) status=timeout;;
     warm) if [[ "$(wc -l < count)" == 2 ]]; then state=WARM; fi;;
     unknown) state="UNKNOWN (0)";;
     different_activity) activity="$pkg/$pkg.OtherActivity";;
   esac
   printf 'Status: %s\r\nLaunchState: %s\r\nActivity: %s\r\n' "$status" "$state" "$activity";;
 "shell pidof $pkg")
   if [[ "$CASE" == died && "$(wc -l < count)" == 2 ]]; then exit 1; fi
   if [[ "$CASE" == restart && -f captured ]]; then echo 5555
   elif [[ "$CASE" == reused_pid ]]; then echo 4242
   else echo "$((4242 + $(wc -l < count)))"; fi;;
 "shell uiautomator dump /sdcard/abi-launch.xml")
   if [[ "$CASE" != stale ]]; then touch screen; fi;;
 "shell rm -f /sdcard/abi-launch.xml") rm -f screen;;
 "shell cat /sdcard/abi-launch.xml")
   test -f screen
   touch captured
   if [[ "$CASE" == no_button ]]; then echo '<hierarchy/>'; exit; fi
   enabled=true
   clickable=true
   if [[ "$CASE" == disabled ]]; then enabled=false; fi
   if [[ "$CASE" == inert ]]; then clickable=false; fi
   printf '<hierarchy><node package="%s" text="Entrar ou criar Conta Abi" enabled="%s" clickable="%s"/></hierarchy>\n' "$pkg" "$enabled" "$clickable";;
 "shell rm /sdcard/abi-launch.xml") rm -f screen;;
 "shell dumpsys activity exit-info $pkg") ;;
 *) exit 73;;
esac
'''


class LaunchTests(unittest.TestCase):
    def test_cli(self):
        for case in ('no_serial', 'bad_package', 'debug', 'bad_analyzer', 'different_bytes',
                     'timeout', 'warm', 'unknown', 'different_activity', 'reused_pid',
                     'wrong_sdk', 'died', 'disabled', 'inert', 'no_button', 'stale', 'restart', 'matches'):
            with self.subTest(case=case), tempfile.TemporaryDirectory() as tmp:
                work = Path(tmp)
                for name in ('apksigner', 'apkanalyzer', 'sleep', 'adb'):
                    tool = work / name
                    tool.write_text(fixture)
                    tool.chmod(0o700)
                (work / 'Abihub.apk').write_bytes(PAYLOAD)
                (work / 'screen').touch()  # Old dump, must not count as a live UI.
                env = dict(PATH=f'{tmp}:/usr/bin:/bin', PIN=PIN, CASE=case, HOME=tmp, TMPDIR=tmp)
                if case != 'no_serial':
                    env['ANDROID_SERIAL'] = 'emulator-contract-fixture'
                proc = subprocess.run([sys.executable, '-B', str(BUILD)], cwd=work, env=env,
                                      capture_output=True, timeout=10)
                out = work / 'public'
                count = work / 'count'
                starts = len(count.read_text().splitlines()) if count.exists() else 0
                if case == 'matches':
                    self.assertEqual(0, proc.returncode, proc.stderr)
                    self.assertEqual(2, starts)
                    self.assertEqual(PAYLOAD, (out / 'Abihub.apk').read_bytes())
                    self.assertEqual(2, proc.stdout.count(DIGEST.encode()))
                else:
                    self.assertNotEqual(0, proc.returncode)
                    self.assertFalse(out.exists())
                    expected = {'died': 2, 'warm': 2, 'reused_pid': 2, 'timeout': 1, 'unknown': 1, 'different_activity': 1,
                                'disabled': 1, 'inert': 1, 'no_button': 1, 'stale': 1, 'restart': 1}
                    self.assertEqual(expected.get(case, 0), starts)
                    if case in ('no_serial', 'bad_package', 'debug', 'bad_analyzer', 'wrong_sdk'):
                        self.assertFalse((work / 'installed').exists())
