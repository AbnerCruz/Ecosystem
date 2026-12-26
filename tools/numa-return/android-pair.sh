#!/usr/bin/env bash
# Dedicated GitHub-hosted runner only. Share system files, never writable AVD state.
set -euo pipefail
umask 077
[[ ${RUNNER_ENVIRONMENT:-} == github-hosted && ${RUNNER_OS:-} == Linux &&
   ${RUNNER_ARCH:-} == X64 && -n ${RUNNER_TEMP:-} && -d $RUNNER_TEMP &&
   -n ${ANDROID_HOME:-} && -d $ANDROID_HOME && $# -gt 0 ]] || exit 2
[[ -c /dev/kvm ]] || { echo 'KVM unavailable' >&2; exit 2; }
[[ $(df -Pk "$RUNNER_TEMP" | awk 'NR==2{print $4}') -ge 10485760 ]] || { echo 'Insufficient scratch space' >&2; exit 2; }
[[ $(awk '/MemAvailable:/{print $2}' /proc/meminfo) -ge 6291456 ]] || exit 2
base=$(mktemp -d "$RUNNER_TEMP/numa-avd.XXXXXXXX")
export ANDROID_AVD_HOME="$base/avd" ANDROID_USER_HOME="$base/home"
export PATH="$ANDROID_HOME/cmdline-tools/latest/bin:$ANDROID_HOME/platform-tools:$ANDROID_HOME/emulator:$PATH"
unset ANDROID_SERIAL
mkdir -p "$ANDROID_AVD_HOME" "$ANDROID_USER_HOME"
pids=()
cleanup() {
  for pid in "${pids[@]}"; do kill "$pid" 2>/dev/null || true; done
  for pid in "${pids[@]}"; do wait "$pid" || true; done
  rm -rf -- "$base"
}
trap cleanup EXIT
if [[ ! -r /dev/kvm || ! -w /dev/kvm ]]; then
  # Limit access to this hosted job's account, never world-writable.
  sudo -n setfacl -m "u:$(id -un):rw" /dev/kvm
  trap 'cleanup; sudo -n setfacl -x "u:$(id -un)" /dev/kvm' EXIT
fi
if [[ ! -x "$ANDROID_HOME/emulator/emulator" || ! -x "$ANDROID_HOME/platform-tools/adb" ]]; then
  sdkmanager platform-tools emulator >/dev/null
fi
emulator -accel-check
adb start-server
[[ -z $(adb devices | tail -n +2) ]] || { echo 'Requires an empty runner' >&2; exit 2; }
# Android 13 Google APIs r15, pinned as in the signed installation run 51686745480.
curl -fsSL --max-time 240 https://dl.google.com/android/repository/sys-img/google_apis/x86_64-33_r15.zip -o "$base/image.zip"
echo "52e09523c6cc3b507fa4d5b13890fe9c6d34480bf3843cce16f5f6503cb98284  $base/image.zip" | sha256sum -c -
unzip -q "$base/image.zip" -d "$base"
rm -- "$base/image.zip"
image=$base/x86_64
test -s "$image/system.img"
for port in 5554 5556; do
  name="numa$port"
  dir="$ANDROID_AVD_HOME/$name.avd"
  mkdir "$dir"
  printf 'avd.ini.encoding=UTF-8\npath=%s\ntarget=android-33\n' "$dir" > "$ANDROID_AVD_HOME/$name.ini"
  cat > "$dir/config.ini" <<INI
AvdId=$name
avd.ini.displayname=$name
abi.type=x86_64
hw.cpu.arch=x86_64
hw.cpu.ncore=2
hw.keyboard=yes
hw.lcd.width=540
hw.lcd.height=960
hw.lcd.density=240
hw.ramSize=2048
hw.gpu.enabled=yes
hw.gpu.mode=swiftshader
hw.mainKeys=no
disk.dataPartition.size=2048M
image.sysdir.1=$image/
tag.id=google_apis
tag.display=Google APIs
target=android-33
skin.name=540x960
skin.path=_no_skin
INI
done
# Prepare both disks before starting either guest. KVM availability for a
# second cold start after the first guest boots varies by hosted machine.
emulator -accel-check
for port in 5554 5556; do
  emulator -avd "numa$port" -sysdir "$image" -port "$port" -no-window -no-snapshot -no-audio \
    -no-boot-anim -gpu swiftshader -cores 2 -memory 2048 -partition-size 2048 -no-metrics -accel on \
    > "$base/$port.log" 2>&1 &
  pids+=("$!")
done
for i in 0 1; do
  port=$((5554 + 2*i))
  pid=${pids[$i]}
  serial="emulator-$port"
  if ! timeout 320 bash -c 'until [[ $(timeout 10 adb -s "$1" shell getprop sys.boot_completed 2>/dev/null | tr -d "\r") == 1 ]]; do kill -0 "$2" 2>/dev/null || exit 3; sleep 2; done' _ "$serial" "$pid"; then
    echo "$serial did not complete its cold boot" >&2
    grep -Ei '(error|panic|fatal|lock|cannot|failed|kvm|accel|cpu |virtualization)' "$base/$port.log" | tail -8 || true
    emulator -accel-check || true
    exit 3
  fi
  adb -s "$serial" shell input keyevent KEYCODE_WAKEUP
  adb -s "$serial" shell wm dismiss-keyguard
  adb -s "$serial" shell settings put system screen_off_timeout 900000
  [[ $(adb -s "$serial" shell getprop ro.build.version.sdk) == 33 ]]
  abis=$(adb -s "$serial" shell getprop ro.product.cpu.abilist)
  bridge=$(adb -s "$serial" shell getprop ro.dalvik.vm.native.bridge)
  echo "$serial SDK=33 ABIs=$abis native-bridge=$bridge"
  [[ ,$abis, == *,arm64-v8a,* && -n $bridge && $bridge != 0 ]]
done
export NUMA_PAIR_A=emulator-5554 NUMA_PAIR_B=emulator-5556
"$@"
