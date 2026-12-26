#!/usr/bin/env bash
# Resource test on disposable AVDs only. No release APK, account or service.
set -euo pipefail
[[ ${RUNNER_ENVIRONMENT:-} == github-hosted && ${NUMA_PAIR_A:-} == emulator-5554 && ${NUMA_PAIR_B:-} == emulator-5556 ]]
a=$NUMA_PAIR_A
b=$NUMA_PAIR_B
device() { timeout 10 adb -s "$1" shell "${@:2}" | tr -d '\r'; }
boot() { device "$1" cat /proc/sys/kernel/random/boot_id; }
state() {
  local report
  report=$(device "$1" dumpsys connectivity) || return 1
  case "$2" in
    online) grep -Eq 'Active default network: [0-9]+' <<< "$report" ;;
    offline) grep -Eq 'Active default network: (none|null)' <<< "$report" ;;
  esac
}
await_state() {
  for _ in {1..60}; do
    if state "$1" "$2"; then echo "$1 default network $2"; return; fi
    sleep 2
  done
  echo "Default network state not confirmed: $1 $2" >&2
  exit 3
}
await_state "$a" online
await_state "$b" online
before=$(boot "$a")
other=$(boot "$b")
[[ -n $before && -n $other && $before != "$other" ]]
marker=/data/local/tmp/numa-ephemeral-marker
device "$a" touch "$marker"
device "$b" test ! -e "$marker"
device "$a" cmd connectivity airplane-mode enable
device "$a" svc wifi disable
device "$a" svc data disable
await_state "$a" offline
await_state "$b" online
adb -s "$a" reboot
for _ in {1..120}; do
  if [[ $(device "$a" getprop sys.boot_completed 2>/dev/null) == 1 ]] &&
     after=$(boot "$a") && [[ -n $after && $after != "$before" ]]; then break; fi
  sleep 2
done
[[ -n ${after:-} && $after != "$before" && $(boot "$b") == "$other" ]]
device "$a" test -f "$marker"
device "$b" test ! -e "$marker"
[[ $(device "$a" settings get global airplane_mode_on) == 1 ]]
await_state "$a" offline
await_state "$b" online
device "$a" cmd connectivity airplane-mode disable
device "$a" svc data enable
device "$a" svc wifi enable
await_state "$a" online
[[ $(boot "$a") == "$after" && $(boot "$b") == "$other" ]]
echo "PASS two disposable AVDs, distinct disks, offline reboot A, B online, A reconnected. No APK or Sync verdict."
