#!/bin/sh
set -eu
base=/run/abi-messages
socket="$base/service.sock"
test "$(id -un)" = abi-messages
id -u eco_p11_edge >/dev/null
for i in $(seq 1 100); do
    if test -S "$socket" && ! test -L "$socket"; then
        setfacl -m u:eco_p11_edge:rw- "$socket"
        setfacl -m u:eco_p11_edge:--x "$base"
        exit 0
    fi
    sleep 0.2
done
exit 1
