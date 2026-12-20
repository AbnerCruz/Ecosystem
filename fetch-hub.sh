#!/bin/bash
set -euo pipefail
umask 077
cd /run/ecoapk
[[ $PWD == /run/ecoapk && -f read && $1 =~ ^[0-9]+$ && $2 =~ ^[0-9a-f]{64}$ ]]
printf '%s\n' 'github.com ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIOMqqnkVzrm0SdG6UOoqKLsabgH5C9okWi0dh2l9GKJl' > known
export GIT_SSH_COMMAND="ssh -F /dev/null -o BatchMode=yes -o IdentitiesOnly=yes -o StrictHostKeyChecking=yes -o UserKnownHostsFile=/run/ecoapk/known -o ConnectTimeout=12 -i /run/ecoapk/read"
git clone -q --no-checkout --depth=1 --branch "transfer-$1" git@github.com:AbnerCruz/Eco-Hub-Transfer-P11.git "repo-$1"
git -C "repo-$1" show HEAD:out/Hub-unsigned.apk > unsigned.apk
echo "$2  unsigned.apk" | sha256sum -c -
echo 'TRANSFER OK'
mkdir -p tools
apt-get download apksigner libapksig-java
for deb in apksigner_*.deb libapksig-java_*.deb; do dpkg-deb -x "$deb" tools; done
signer(){ java -cp '/run/ecoapk/tools/usr/share/java/*:/run/ecoapk/tools/usr/lib/android-sdk/build-tools/debian/lib/*' com.android.apksigner.ApkSignerTool "$@"; }
signer version
key=/root/eco-hub-pilot-signing
cert=$(sha256sum "$key/hub-pilot.cer"|cut -d' ' -f1)
test "$cert" = 3b14d6d48e930f5e434908693a764c027607500e9679c7a610cba6eff81a4b6e
signer sign --ks "$key/hub-pilot.p12" --ks-type PKCS12 --ks-key-alias hub-pilot --ks-pass "file:$key/store-password" --key-pass "file:$key/store-password" --v4-signing-enabled false --out Hub.apk unsigned.apk
signer verify --verbose --print-certs Hub.apk > verify.txt
grep -Fx "Signer #1 certificate SHA-256 digest: $cert" verify.txt
grep -E 'Verified using v[23] scheme.*true' verify.txt
grep -Fx 'Number of signers: 1' verify.txt
sha256sum Hub.apk
