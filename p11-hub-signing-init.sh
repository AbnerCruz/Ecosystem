#!/usr/bin/env bash
# Generate the exclusive pilot Android signing identity in root custody.
# No upload, no app-link publication, no CI access and no APK signing here.
set -Eeuo pipefail
umask 077
test "$EUID" = 0
dir=/root/eco-hub-pilot-signing
test ! -e "$dir" && test ! -L "$dir"
keytool="$(command -v keytool)"
test -x "$keytool"
install -d -m 0700 -o root -g root "$dir"
openssl rand -hex 32 > "$dir/store-password"
chmod 0600 "$dir/store-password"
"$keytool" -genkeypair -storetype PKCS12 -keyalg RSA -keysize 3072 \
  -sigalg SHA256withRSA -validity 10000 -alias hub-pilot \
  -dname 'CN=Eco Hub Pilot,O=Eco' -keystore "$dir/hub-pilot.p12" \
  -storepass:file "$dir/store-password" -keypass:file "$dir/store-password" \
  -noprompt > "$dir/keytool.log" 2>&1
chmod 0600 "$dir/hub-pilot.p12"
"$keytool" -exportcert -alias hub-pilot -keystore "$dir/hub-pilot.p12" \
  -storepass:file "$dir/store-password" -file "$dir/hub-pilot.cer" >/dev/null 2>&1
chmod 0600 "$dir/hub-pilot.cer"
openssl x509 -in "$dir/hub-pilot.cer" -inform DER -noout -fingerprint -sha256
test "$(stat -c '%a:%U:%G' "$dir")" = 700:root:root
test "$(stat -c '%a:%U:%G' "$dir/hub-pilot.p12")" = 600:root:root
test "$(stat -c '%a:%U:%G' "$dir/store-password")" = 600:root:root
echo 'HUB PILOT KEY: encrypted PKCS12 with separate password file, root-only custody; off-host recovery and CI signing still pending.'
