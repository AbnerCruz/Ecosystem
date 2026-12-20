#!/usr/bin/env bash
# Eco P11 isolated, closed staging. Run only on an authorized Ubuntu 24.04
# amd64 host. Does not create public routes, users in Keycloak, or an APK.
set -Eeuo pipefail
umask 027
export LC_ALL=C DEBIAN_FRONTEND=noninteractive NEEDRESTART_MODE=l
fail(){ printf '%s\n' "ECO P11 STOP: $*" >&2; exit 1; }
[[ $EUID == 0 ]] || fail 'root required'
[[ "$(dpkg --print-architecture)" == amd64 ]] || fail 'amd64 required'
. /etc/os-release
[[ "$ID" == ubuntu && "$VERSION_ID" == 24.04 ]] || fail 'Ubuntu 24.04 required'
base=/opt/eco-identity
data=/var/lib/eco-p11
conf=/etc/eco-p11
kc="$base/keycloak-26.8.3"
pg=/usr/lib/postgresql/17/bin
socket=/run/eco-p11/pg
[[ -d "$base" && ! -L "$base" && "$(stat -c '%u:%a' "$base")" == 0:755 ]] || fail 'dedicated base must be owned by root'
for p in "$data" "$conf" "$kc" /etc/systemd/system/eco-p11-{postgres,keycloak}.service /etc/apt/sources.list.d/eco-p11-pgdg.sources /etc/apt/preferences.d/eco-p11-pgdg /etc/postgresql-common; do
  [[ ! -e "$p" && ! -L "$p" ]] || fail "existing path: $p"
done
for u in eco_p11_pg eco_p11_kc; do
  ! getent passwd "$u" >/dev/null || fail 'service account already exists'
  ! getent group "$u" >/dev/null || fail 'service group already exists'
done
[[ -z "$(ss -H -ltn '( sport = :17610 or sport = :17621 or sport = :17611 )')" ]] || fail 'reserved port already occupied'
[[ $(awk '/MemAvailable:/ {print $2}' /proc/meminfo) -ge 3670016 ]] || fail 'under 3.5 GiB available memory'
[[ $(df --output=avail -k "$base" | tail -1) -ge 8388608 ]] || fail 'under 8 GiB free disk'
# Refuse upgrades/removals to protect unrelated workloads. Simulate every install.
safe_install(){
  local plan
  plan="$(apt-get -s --no-install-recommends install "$@")" || fail 'apt simulation failed'
  grep -Eq '^0 upgraded, [0-9]+ newly installed, 0 to remove' <<< "$plan" || fail 'existing packages would change'
  apt-get -y --no-install-recommends install "$@"
}
# Obtain and independently verify the vendor distribution before provisioning.
command -v java >/dev/null || safe_install openjdk-21-jre-headless
java -version 2>&1 | grep -q 'version "21\.' || fail 'Java 21 unavailable'
command -v gpg >/dev/null || safe_install gpg
curl --fail --show-error --silent --location --proto '=https' --tlsv1.2 \
  -o "$base/keycloak.tar.gz" https://github.com/keycloak/keycloak/releases/download/26.8.3/keycloak-26.8.3.tar.gz
printf '%s  %s\n' 93c1f35fe34d210332c54f16ce7feb6e01b4da456baa5d6700d18125b98e2641 "$base/keycloak.tar.gz" | sha256sum --check -
# Add only the official scoped PostgreSQL repository, with a low priority.
curl --fail --silent --show-error --proto '=https' --tlsv1.2 \
  -o "$base/pgdg.asc" https://www.postgresql.org/media/keys/ACCC4CF8.asc
[[ "$(gpg --batch --with-colons --show-keys "$base/pgdg.asc" | awk -F: '$1=="fpr" {print $10; exit}')" == B97B0AFCAA1A47F044F244A07FCC7D46ACCC4CF8 ]] || fail 'PGDG signing key mismatch'
chmod 0644 "$base/pgdg.asc"
cat > /etc/apt/sources.list.d/eco-p11-pgdg.sources <<EOF
Types: deb
URIs: https://apt.postgresql.org/pub/repos/apt
Suites: noble-pgdg
Components: main
Architectures: amd64
Signed-By: $base/pgdg.asc
EOF
cat > /etc/apt/preferences.d/eco-p11-pgdg <<'EOF'
Package: *
Pin: origin apt.postgresql.org
Pin-Priority: 100
EOF
chmod 0644 /etc/apt/{sources.list.d/eco-p11-pgdg.sources,preferences.d/eco-p11-pgdg}
apt-get update
# There is no preexisting PostgreSQL package configuration or cluster.
safe_install postgresql-common/noble-pgdg postgresql-client-common/noble-pgdg
[[ -z "$(pg_lsclusters --no-header)" ]] || fail 'unexpected existing cluster'
install -d -m 0755 /etc/postgresql-common/createcluster.d
printf 'create_main_cluster = false\n' > /etc/postgresql-common/createcluster.d/eco-p11-no-main.conf
[[ "$(pg_conftool /etc/postgresql-common/createcluster.conf show -bs create_main_cluster)" == false ]] || fail 'automatic default cluster not disabled'
safe_install postgresql-17/noble-pgdg postgresql-client-17/noble-pgdg
[[ -z "$(pg_lsclusters --no-header)" ]] || fail 'unexpected default cluster'
"$pg/postgres" --version | grep -Eq 'PostgreSQL\) 17\.12([[:space:]]|$)' || fail 'PostgreSQL version does not match review baseline'
for u in eco_p11_pg eco_p11_kc; do
  useradd --system --user-group --home-dir "$data/$u" --shell /usr/sbin/nologin "$u"
done
install -d -m 0755 "$data" "$conf"
install -d -m 0700 -o eco_p11_pg -g eco_p11_pg "$data/postgresql"
install -d -m 0700 -o eco_p11_kc -g eco_p11_kc "$data/keycloak"
runuser -u eco_p11_pg -- "$pg/initdb" -D "$data/postgresql" --no-locale --encoding=UTF8 --auth-local=peer --auth-host=scram-sha-256
cat > "$conf/pg_hba.conf" <<'EOF'
local all eco_p11_pg peer
local all all reject
host eco_p11_identity eco_p11_keycloak 127.0.0.1/32 scram-sha-256
host all all 0.0.0.0/0 reject
host all all ::/0 reject
EOF
cat > "$conf/postgresql.conf" <<EOF
data_directory = '$data/postgresql'
hba_file = '$conf/pg_hba.conf'
listen_addresses = '127.0.0.1'
port = 17621
unix_socket_directories = '$socket'
unix_socket_permissions = 0700
password_encryption = 'scram-sha-256'
max_connections = 18
shared_buffers = 96MB
log_statement = 'none'
log_parameter_max_length_on_error = 0
EOF
chown root:eco_p11_pg "$conf/"{postgresql.conf,pg_hba.conf}
chmod 0640 "$conf/"{postgresql.conf,pg_hba.conf}
cat > /etc/systemd/system/eco-p11-postgres.service <<EOF
[Unit]
Description=Eco P11 isolated PostgreSQL
After=local-fs.target
[Service]
Type=notify
User=eco_p11_pg
Group=eco_p11_pg
RuntimeDirectory=eco-p11/pg
RuntimeDirectoryMode=0700
ExecStart=$pg/postgres -D $data/postgresql -c config_file=$conf/postgresql.conf
Restart=on-failure
TimeoutStartSec=90
TimeoutStopSec=90
NoNewPrivileges=yes
PrivateTmp=yes
ProtectSystem=strict
ProtectHome=yes
ReadWritePaths=$data/postgresql
MemoryMax=768M
[Install]
WantedBy=multi-user.target
EOF
# Socket and TCP only on the loopback; no firewall/VPN changes.
systemctl daemon-reload
systemctl start eco-p11-postgres.service
systemctl is-active --quiet eco-p11-postgres.service
install -d -m 0700 "$conf/secrets"
(umask 077; openssl rand -hex 32 > "$conf/secrets/db-password")
dbpw="$(cat "$conf/secrets/db-password")"
runuser -u eco_p11_pg -- "$pg/psql" -X -v ON_ERROR_STOP=1 -h "$socket" -p 17621 -d postgres <<EOF
CREATE ROLE eco_p11_owner NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
CREATE ROLE eco_p11_keycloak LOGIN NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS PASSWORD '$dbpw';
CREATE DATABASE eco_p11_identity OWNER eco_p11_owner;
REVOKE ALL ON DATABASE eco_p11_identity FROM PUBLIC;
GRANT CONNECT ON DATABASE eco_p11_identity TO eco_p11_keycloak;
EOF
unset dbpw
runuser -u eco_p11_pg -- "$pg/psql" -X -v ON_ERROR_STOP=1 -h "$socket" -p 17621 -d eco_p11_identity <<'EOF'
REVOKE ALL ON SCHEMA public FROM PUBLIC;
CREATE SCHEMA eco_p11 AUTHORIZATION eco_p11_keycloak;
EOF
tar --no-same-owner --no-same-permissions -xzf "$base/keycloak.tar.gz" -C "$base"
[[ -d "$kc" && ! -L "$kc" ]] || fail 'vendor distribution layout'
if [[ -d "$kc/data" ]]; then rmdir "$kc/data"; fi
ln -s "$data/keycloak" "$kc/data"
# Build without application or database credentials.
chown -R eco_p11_kc:eco_p11_kc "$kc"
runuser -u eco_p11_kc -- "$kc/bin/kc.sh" build --db=postgres --health-enabled=false --metrics-enabled=false
chown -R root:eco_p11_kc "$kc"
chmod -R g+rX "$kc"
# Use the actual tailnet DNS identity but DO NOT provision any network route.
dns="$(tailscale status --json | python3 -c 'import sys,json,re; x=json.load(sys.stdin)["Self"]["DNSName"].rstrip("."); assert re.fullmatch(r"[a-z0-9.-]+\.ts\.net",x); print(x)')"
cat > "$kc/conf/keycloak.conf" <<EOF
hostname=https://$dns
hostname-strict=true
hostname-backchannel-dynamic=false
proxy-headers=xforwarded
proxy-trusted-addresses=127.0.0.1/32
http-enabled=true
http-host=127.0.0.1
http-port=17610
http-management-host=127.0.0.1
http-access-log-enabled=false
health-enabled=false
metrics-enabled=false
cache=local
db=postgres
db-url=jdbc:postgresql://127.0.0.1:17621/eco_p11_identity
db-username=eco_p11_keycloak
db-schema=eco_p11
db-pool-max-size=5
EOF
chown root:eco_p11_kc "$kc/conf/keycloak.conf"
chmod 0640 "$kc/conf/keycloak.conf"
cat > "$base/start-keycloak.sh" <<EOF
#!/bin/sh
set -eu
export KC_DB_PASSWORD="\$(cat "\$CREDENTIALS_DIRECTORY/db-password")"
exec "$kc/bin/kc.sh" start --optimized
EOF
chmod 0755 "$base/start-keycloak.sh"
cat > /etc/systemd/system/eco-p11-keycloak.service <<EOF
[Unit]
Description=Eco P11 isolated Keycloak
Requires=eco-p11-postgres.service
After=eco-p11-postgres.service
[Service]
User=eco_p11_kc
Group=eco_p11_kc
WorkingDirectory=$kc
LoadCredential=db-password:$conf/secrets/db-password
Environment="JAVA_OPTS_KC_HEAP=-Xms128m -Xmx768m"
ExecStart=$base/start-keycloak.sh
Restart=on-failure
TimeoutStartSec=180
TimeoutStopSec=90
NoNewPrivileges=yes
PrivateTmp=yes
ProtectSystem=strict
ProtectHome=yes
ReadWritePaths=$data/keycloak
MemoryMax=1800M
[Install]
WantedBy=multi-user.target
EOF
systemctl daemon-reload
systemctl start eco-p11-keycloak.service
for n in $(seq 1 90); do
  if curl --silent --fail --output /dev/null --max-time 3 http://127.0.0.1:17610/realms/master/.well-known/openid-configuration; then break; fi
  sleep 2
done
curl --silent --fail --output /dev/null --max-time 3 http://127.0.0.1:17610/realms/master/.well-known/openid-configuration || fail 'Keycloak discovery failed'
systemctl is-active --quiet eco-p11-keycloak.service
# Only enable after successful local proof.
systemctl enable eco-p11-postgres.service eco-p11-keycloak.service
printf '%s\n' 'ECO P11 STAGED: loopback only; no realm, public proxy, Funnel, or APK configured.'
