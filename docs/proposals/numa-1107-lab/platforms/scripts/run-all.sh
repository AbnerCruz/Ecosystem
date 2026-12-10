#!/usr/bin/env bash
# Reproduz a prova de compilacao por plataforma (saidas em $OUT, nunca no repo). Evidencia: README.md desta pasta.
set -u
export PATH=$HOME/.dotnet:$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1 USER=${USER:-root}
OUT=${OUT:-/tmp/numa-platforms}; mkdir -p "$OUT"
cd "$(git rev-parse --show-toplevel)/apps/urbe/csharp"
for rid in linux-x64 win-x64 osx-x64 osx-arm64; do   # desktop, self-contained, SEM single-file (o CI do Windows usa single-file)
  dotnet publish src/Urbe.Desktop/Urbe.Desktop.csproj -c Release -r $rid --self-contained true -o "$OUT/$rid" > "$OUT/$rid.log" 2>&1
  echo "$rid exit=$? size=$(du -sm "$OUT/$rid" | cut -f1)MB"
done
# Android (precisa: dotnet workload install android; SDK via -t:InstallAndroidDependencies -p:AndroidSdkDirectory=...)
# dotnet publish src/Urbe.Android/Urbe.Android.csproj -c Release -p:AndroidSdkDirectory=$SDK -p:AndroidPackageFormat=apk -p:AndroidCreatePackagePerAbi=false -o "$OUT/android"
# Linux headless: Xvfb :99 + HOME/XDG_CONFIG_HOME isolados + $XDG_CONFIG_HOME/Urbe/native-vault.json = {"Folder":"<vault>"}; ./Urbe ; xdrive.py
