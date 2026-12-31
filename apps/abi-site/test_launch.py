"""Run the real builder and Bash probe against a disposable synthetic Android CLI."""
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

from abihub_proof import CERT, pinned_signer
from test_build import BUILD, CHECK, DIGEST, PAYLOAD, PIN

fixture = r'''#!/bin/bash
set -eu
pkg=io.ecosystem.hub.pilot
case "$0" in
 */apksigner)
  [[ "$1 $2 $3" == 'verify --verbose --print-certs' && -f "$4" ]]
  if [[ -v REPORT ]]; then
    printf '%s\n' "$REPORT"
    exit "${SIGNER_STATUS:-0}"
  fi
  echo Verifies
  echo 'Number of signers: 1'
  if [[ "$CASE" == build_tools_37 ]]; then
    echo 'Verified using v3 scheme (APK Signature Scheme v3): true'
    echo "V3.0 Signer: certificate SHA-256 digest: $PIN"
    exit
  fi
  echo "Signer #1 certificate SHA-256 digest: $PIN"
  exit;;
 */apkanalyzer)
  [[ "$1" == manifest && -f "$3" ]]
  case "$2" in
   version-code) echo "${PILOT_CODE:-7}";;
   version-name) echo "${PILOT_NAME:-same-visible-version}";;  # v6 and v7 shared the displayed name.
   application-id) if [[ "$CASE" == bad_package ]]; then echo io.ecosystem.hub; else echo "$pkg"; fi;;
   debuggable) if [[ "$CASE" == debug ]]; then echo true; else echo false; fi
     if [[ "$CASE" == bad_analyzer ]]; then exit 9; fi;;
   *) exit 71;;
  esac
  exit;;
 */sleep) [[ "$*" == 12 || "$*" == 2 ]]; exit;;
 */adb) ;;
 *) exit 72;;
esac
case "$*" in
 "shell getprop ro.kernel.qemu") echo 1;;
 "shell getprop ro.build.version.sdk") if [[ "$CASE" == wrong_sdk ]]; then echo 34; else echo 33; fi;;
 "shell getprop ro.product.cpu.abilist") echo 'x86_64,arm64-v8a';;
 "shell dumpsys connectivity")
   echo poll >>network
   case "$CASE" in
     net_error) exit 1;;
     net_ambiguous) printf 'Active default network: none\nActive default network: 100\n'; exit;;
     net_absent) echo 'Active default network: none'; exit;;
     net_late) if [[ "$(wc -l <network)" == 1 ]]; then echo 'Active default network: none'; exit; fi;;
   esac
   printf '  Active default network: 100\r\n';;
 "shell pm list packages $pkg") ;;
 "install "*) cp -- "$2" installed; echo Success;;
 "shell pm path $pkg") echo "package:/data/app/~~TEST==/$pkg-TEST==/base.apk";;
 "exec-out cat /data/app/~~TEST==/$pkg-TEST==/base.apk")
   echo bytes >>events
   if [[ "$CASE" == different_bytes ]]; then echo "another APK"; else cat installed; fi;;
 "shell pm get-app-links $pkg")
   echo link >>events
   host=conta.abicruz.com.br
   state=verified
   case "$CASE" in
     link_late) if [[ "$(grep -c '^link$' events)" -le 7 ]]; then state=none; fi;;
     link_timeout) state=none;;
     link_other) host=other.conta.abicruz.com.br;;
     link_manual) state=approved;;
     link_package) pkg=io.ecosystem.hub;;
     link_error) exit 1;;
   esac
   printf '  %s:\r\n    ID: fixture\r\n    Domain verification state:\r\n      %s: %s\r\n' "$pkg" "$host" "$state"
   if [[ "$CASE" == link_manual ]]; then
     printf '    User 0:\n      Selection state:\n        Enabled:\n          %s\n' "$host"
   fi;;
 "shell cmd package resolve-activity "*) echo "$pkg/$pkg.MainActivity";;
 "shell am force-stop $pkg") ;;
 "shell am start -W "*)
   echo start >>events
   echo start >>count
   status=ok
   state=COLD
   activity="$pkg/$pkg.MainActivity"
   case "$CASE" in
     timeout) status=timeout;;
     frame_*)
       if [[ "$(wc -l < count)" == 2 ]]; then
          status=timeout
          state="UNKNOWN (-1)"
          printf 'WaitTime: 10653\r\n'
          if [[ "$CASE" == frame_duplicate ]]; then echo 'WaitTime: PRIVATE'; fi
       fi;;
     cold_duplicate_activity) echo "Activity: $pkg/$pkg.OtherActivity";;
     cold_duplicate_status) echo "Status: timeout";;
     warm) if [[ "$(wc -l < count)" == 2 ]]; then state=WARM; fi;;
     unknown) state="UNKNOWN (0)";;
     different_activity) activity="$pkg/$pkg.OtherActivity";;
   esac
   printf 'Status: %s\r\nLaunchState: %s\r\nActivity: %s\r\n' "$status" "$state" "$activity";;
 "shell dumpsys gfxinfo $pkg")
   echo sample >>samples
   echo PRIVATE
   if [[ "$CASE" == frame_error ]]; then echo PRIVATE >&2; exit 1; fi
   echo "** Graphics info for pid 4244 [$pkg] **"
   if [[ "$CASE" == frame_duplicate ]]; then echo 'Total frames rendered: 1'; fi
   if [[ "$CASE" == frame_wrong ]]; then echo "** Graphics info for pid 4245 [$pkg] **"; fi
   if [[ "$CASE" != frame_present && "$(wc -l < samples)" == 1 ]]; then echo 'Total frames rendered: 0'
   else echo 'Total frames rendered: 12'; fi;;
 "shell pidof $pkg")
   if [[ "$CASE" == frame_restart && -f samples ]]; then echo 5555; exit; fi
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
    def test_pinned_certificate_only_in_builder_and_standalone_probe(self):
        self.assertEqual(CERT, PIN)
        header = 'Verifies\nVerified using v3 scheme (APK Signature Scheme v3): true\nNumber of signers: 1\n'
        digest = f'certificate SHA-256 digest: {PIN}'
        old = 'Signer #1 ' + digest
        new = 'V3.0 Signer: ' + digest
        valid = header + new + '\nV3.0 Signer: public key SHA-256 digest: ' + '0' * 64
        with tempfile.TemporaryDirectory() as tmp:
            work = Path(tmp)
            for name in ('apksigner', 'apkanalyzer', 'adb'):
                tool = work / name
                tool.write_text(fixture)
                tool.chmod(0o700)
            apk = work / 'Abihub.apk'
            apk.write_bytes(PAYLOAD)
            for report in (header + old, valid, header + old + '\nSigner #2 certificate DN: other',
                           valid.replace('Verifies\n', ''), valid.replace('true', 'false'),
                           valid.replace('Number of signers: 1', ''), valid.replace('signers: 1', 'signers: 2'),
                           valid + '\nNumber of signers: 1', valid.replace(PIN, '0' * 64),
                           valid.replace('certificate', 'public key'), valid.replace('V3.0', 'V3.1'),
                           valid + '\n' + old, valid + '\n' + new, valid + '\nV2 Signer: certificate DN: other',
                           header + old + '\nSigner #1 certificate DN: Signer #2',
                           valid + '\n' + digest, valid + '\n' + new.replace(PIN, '0' * 64)):
                with self.subTest(report=report):
                    accepted = report in (header + old, valid)
                    self.assertEqual(accepted, pinned_signer(report))
                    # A deliberately ineligible package stops accepted reports before install.
                    env = dict(PATH=f'{tmp}:/usr/bin:/bin', ANDROID_SERIAL='emulator-fixture',
                               CASE='bad_package', REPORT=report, HOME=tmp)
                    cmd = ['bash', str(CHECK), str(apk), DIGEST]
                    proc = subprocess.run(cmd, cwd=work, env=env, capture_output=True, timeout=10)
                    self.assertEqual(8 if accepted else 4, proc.returncode, proc.stderr)
                    self.assertFalse((work / 'installed').exists())
            proc = subprocess.run(cmd, cwd=work, env=dict(env, REPORT=valid, SIGNER_STATUS='21'),
                                  capture_output=True, timeout=10)
            self.assertEqual(21, proc.returncode)
            self.assertFalse((work / 'installed').exists())

    def test_cli(self):
        self.check_cases(('no_serial', 'bad_package', 'debug', 'bad_analyzer', 'different_bytes',
                          'timeout', 'warm', 'unknown', 'different_activity', 'reused_pid',
                          'wrong_sdk', 'died', 'disabled', 'inert', 'no_button', 'stale', 'restart'))

    def test_timeout_measurements_never_authorize_a_release(self):
        self.check_cases(('frame_late', 'frame_present', 'frame_duplicate', 'frame_wrong', 'frame_error',
                          'frame_restart', 'cold_duplicate_status', 'cold_duplicate_activity'))

    def test_network_before_install(self):
        self.check_cases(('net_late', 'net_error', 'net_absent', 'net_ambiguous'))

    def test_app_link_before_cold_starts(self):
        self.check_cases(('matches', 'build_tools_37', 'link_late', 'link_timeout', 'link_other', 'link_manual',
                          'link_package', 'link_error'))

    def check_cases(self, cases):
        for case in cases:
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
                if case in ('matches', 'build_tools_37', 'link_late', 'net_late'):
                    if case == 'net_late':
                        self.assertEqual(['poll', 'poll'], (work / 'network').read_text().splitlines())
                    self.assertEqual(0, proc.returncode, proc.stderr)
                    self.assertEqual(2, starts)
                    self.assertEqual(PAYLOAD, (out / 'Abihub.apk').read_bytes())
                    self.assertEqual(2, proc.stdout.count(DIGEST.encode()))
                    polls = 8 if case == 'link_late' else 1
                    self.assertEqual(['bytes'] + ['link'] * polls + ['start', 'start'],
                                     (work / 'events').read_text().splitlines())
                else:
                    self.assertNotEqual(0, proc.returncode)
                    self.assertFalse(out.exists())
                    expected = {'died': 2, 'warm': 2, 'reused_pid': 2, 'timeout': 1, 'unknown': 1, 'different_activity': 1,
                                'disabled': 1, 'inert': 1, 'no_button': 1, 'stale': 1, 'restart': 1}
                    if case.startswith('frame_'):
                        self.assertEqual(2, starts)
                        self.assertNotIn(b'PRIVATE', proc.stderr + proc.stdout)
                        self.assertNotIn(b'PASS launch', proc.stdout)
                        wait = 'unknown' if case == 'frame_duplicate' else '10653'
                        frames = {'frame_late': '0,12', 'frame_present': '12,12'}.get(case, 'unknown,unknown')
                        self.assertIn(f'wait_ms={wait} frames={frames}'.encode(), proc.stderr)
                    elif case in ('cold_duplicate_status', 'cold_duplicate_activity'):
                        self.assertEqual(1, starts)
                        self.assertNotIn(b'OtherActivity', proc.stderr)
                        self.assertFalse((work / 'samples').exists())
                    else:
                        self.assertEqual(expected.get(case, 0), starts)
                    if case in ('timeout', 'unknown', 'warm', 'different_activity'):
                        self.assertIn(b'expected=COLD', proc.stderr)
                        self.assertNotIn(b'OtherActivity', proc.stderr)
                    if case.startswith('net_'):
                        self.assertFalse((work / 'installed').exists())
                        self.assertIn(b'default network', proc.stderr)
                    if case.startswith('link_'):
                        self.assertNotIn(b'PASS launch', proc.stdout)
                        self.assertIn(b'App Link query failed' if case == 'link_error'
                                      else b'App Link verification timeout', proc.stderr)
                        self.assertNotIn(b'Cold start', proc.stderr)
                    if case in ('no_serial', 'bad_package', 'debug', 'bad_analyzer', 'wrong_sdk'):
                        self.assertFalse((work / 'installed').exists())
                    if case == 'different_bytes':
                        self.assertEqual(['bytes'], (work / 'events').read_text().splitlines())
