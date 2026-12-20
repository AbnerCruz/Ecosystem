#!/bin/bash
set -euo pipefail
umask 077
d=/opt/eco-identity/abi-mta
v=/var/lib/abi-mail
u=abi_mail
[ ! -e "$d" ] && [ ! -e "$v" ] && [ ! -e /etc/systemd/system/abi-mail.service ] || exit 1
if id "$u" &>/dev/null; then exit 1; fi
mkdir -m700 /run/abi-pkg
cd /run/abi-pkg
mapfile -t packages < <(apt-get -s install --no-install-recommends exim4-daemon-light | awk '/^Inst (lib|exim4-daemon-light)/ {print $2}')
apt-get download "${packages[@]}" >apt.log
install -d -m755 "$d"
for f in *.deb; do dpkg-deb -x "$f" "$d"; done
find "$d" -type f -perm /6000 -exec chmod a-s {} +
bin="$d/usr/sbin/exim4"
test -x "$bin"
ld="$d/usr/lib/x86_64-linux-gnu:$d/lib/x86_64-linux-gnu"
LD_LIBRARY_PATH="$ld" ldd "$bin" >deps
if grep 'not found' deps; then exit 2; fi
useradd --system --user-group --home-dir "$v" --shell /usr/sbin/nologin "$u"
install -d -m750 -o root -g "$u" /etc/abi-mail
install -d -m700 -o "$u" -g "$u" "$v" "$v/log" "$v/spool"
cd /etc/abi-mail
openssl rand -hex 32 | tr -d '\n' >pass
openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:2048 -out key 2>/dev/null
openssl pkey -in key -pubout -outform DER | base64 -w0 >public
cat >config <<'CONF'
primary_hostname = mail.abicruz.com.br
qualify_domain = mail.abicruz.com.br
exim_user = abi_mail
exim_group = abi_mail
spool_directory = /var/lib/abi-mail/spool
log_file_path = /var/lib/abi-mail/log/%slog
exim_path = /opt/eco-identity/abi-mta/usr/sbin/exim4
local_interfaces = 127.0.0.1
daemon_smtp_ports = 17625
disable_ipv6 = true
tls_advertise_hosts =
message_size_limit = 128K
smtp_accept_max = 5
recipients_max = 1
acl_smtp_mail = sender_check
acl_smtp_rcpt = recipient_check
timeout_frozen_after = 1h
begin acl
sender_check:
  accept authenticated = *
         senders = conta@mail.abicruz.com.br
  deny
recipient_check:
  deny ratelimit = 60 / 1h / strict / abi
  accept authenticated = *
         domains = !mail.abicruz.com.br : !abicruz.com.br : !localhost
  deny
begin routers
outbound:
  driver = dnslookup
  domains = !mail.abicruz.com.br : !abicruz.com.br : !localhost
  transport = delivery
  ignore_target_hosts = 0.0.0.0/8 : 10.0.0.0/8 : 100.64.0.0/10 : 127.0.0.0/8 : 169.254.0.0/16 : 172.16.0.0/12 : 192.168.0.0/16 : 224.0.0.0/3
  no_more
begin transports
delivery:
  driver = smtp
  hosts_require_tls = *
  tls_verify_certificates = /etc/ssl/certs/ca-certificates.crt
  tls_verify_hosts = *
  tls_verify_cert_hostnames = *
  dkim_domain = mail.abicruz.com.br
  dkim_selector = abi1
  dkim_private_key = /etc/abi-mail/key
  dkim_strict = true
begin retry
* * F,30m,5m
begin authenticators
abi_plain:
  driver = plaintext
  public_name = PLAIN
  server_prompts = :
  server_condition = ${if and {{eq{$auth2}{abi}}{eq{$auth3}{${readfile{/etc/abi-mail/pass}}}}}}
  server_set_id = abi
CONF
chown root:abi_mail config key pass
chmod 640 config key pass
cat >/etc/systemd/system/abi-mail.service <<UNIT
[Unit]
Description=Abi outbound mail local submission
After=network.target
[Service]
User=abi_mail
Group=abi_mail
Environment=LD_LIBRARY_PATH=$ld
ExecStart=$bin -C /etc/abi-mail/config -bdf -q5m -oP /var/lib/abi-mail/pid
ProtectSystem=strict
ProtectHome=yes
PrivateTmp=yes
PrivateDevices=yes
NoNewPrivileges=yes
ReadWritePaths=/var/lib/abi-mail
UMask=0077
Restart=on-failure
[Install]
WantedBy=multi-user.target
UNIT
chmod 644 /etc/systemd/system/abi-mail.service
runuser -u abi_mail -- env LD_LIBRARY_PATH="$ld" "$bin" -C /etc/abi-mail/config -bV > /run/abi-pkg/version
systemctl daemon-reload
systemctl enable --now abi-mail
sleep 2
systemctl is-active abi-mail
ss -ltn | grep 17625
