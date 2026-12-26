#!/usr/bin/env bash
# Called only on a dedicated, disposable hosted runner; no auth or APK material.
set -euo pipefail
cd -- "$(dirname -- "$0")"
lab=/opt/numa-lab
[[ $RUNNER_ENVIRONMENT == github-hosted && $RUNNER_OS == Linux && $RUNNER_ARCH == X64 ]]
[[ $NUMA_PAIR_A == emulator-5554 && $NUMA_PAIR_B == emulator-5556 ]]
[[ $(command -v adb) == /usr/local/lib/android/sdk/platform-tools/adb ]]
[[ $1 =~ ^[a-f0-9]{64}$ && -f journey && ! -L journey && ! -e $lab && ! -L $lab ]]
echo "$1  journey" | sha256sum -c -
# Never run project code as root. Only create these new, fixed paths.
sudo -n mkdir -m 0755 "$lab"
sudo -n install -o root -g root -m 0555 -- journey "$lab/journey"
sudo -n install -d -o "$(id -u)" -g "$(id -g)" -m 0700 "$lab/run"
echo "$1  $lab/journey" | sha256sum -c -
