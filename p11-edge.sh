#!/usr/bin/env bash
# Prepare and test a closed, loopback-only allowlisted proxy for Eco P11.
# Does not run Tailscale Serve/Funnel, expose sockets, or enable registration.
set -Eeuo pipefail
umask 027
[[ $EUID == 0 ]] || exit 1
base=/opt/eco-identity
conf=/etc/eco-p11
kc="$base/keycloak-26.8.3"
origin="$(sed -n 's/^hostname=//p' "$kc/conf/keycloak.conf")"
[[ "$origin" =~ ^https://[a-z0-9.-]+\.ts\.net$ ]]
host="${origin#https://}"
export origin host
systemctl is-active --quiet eco-p11-keycloak
test -z "$(ss -H -ltn '( sport = :17611 )')"
for p in "$base/caddy" "$base/caddy.tar.gz" "$conf/Caddyfile" /etc/systemd/system/eco-p11-edge.service; do
  [[ ! -e "$p" && ! -L "$p" ]]
done
! getent passwd eco_p11_edge >/dev/null
! getent group eco_p11_edge >/dev/null
# Official Caddy maintenance release; require the digest from its GitHub
# release API and the exact official artifact URL. No custom plugin builds.
version=2.11.9
name="caddy_${version}_linux_amd64.tar.gz"
export version name
digest="$(curl -fsS --proto '=https' --tlsv1.2 "https://api.github.com/repos/caddyserver/caddy/releases/tags/v$version" | python3 -c 'import sys,json,os,re; j=json.load(sys.stdin); v=os.environ["version"]; n=os.environ["name"]; assert j["tag_name"]=="v"+v and not j["draft"] and not j["prerelease"]; a=[x for x in j["assets"] if x["name"]==n]; assert len(a)==1; x=a[0]; assert x["browser_download_url"]=="https://github.com/caddyserver/caddy/releases/download/v"+v+"/"+n; d=x["digest"]; assert re.fullmatch(r"sha256:[0-9a-f]{64}",d); print(d[7:])')"
curl -fsSL --proto '=https' --tlsv1.2 -o "$base/caddy.tar.gz" "https://github.com/caddyserver/caddy/releases/download/v$version/$name"
printf '%s  %s\n' "$digest" "$base/caddy.tar.gz" | sha256sum -c -
tar --no-same-owner --no-same-permissions -xzf "$base/caddy.tar.gz" -C "$base" caddy
chmod 0755 "$base/caddy"
"$base/caddy" version | grep -q "^v$version"
useradd --system --user-group --home-dir /var/lib/eco-p11/edge --shell /usr/sbin/nologin eco_p11_edge
install -d -m 0700 -o eco_p11_edge -g eco_p11_edge /var/lib/eco-p11/edge
cat > "$conf/Caddyfile" <<EOF
{
  admin off
  auto_https off
}
(upstream) {
  reverse_proxy 127.0.0.1:17610 {
    header_up Host $host
    header_up X-Forwarded-Host $host
    header_up X-Forwarded-Proto https
    header_up X-Forwarded-Port 443
    header_up -Forwarded
  }
}
http://:17611 {
  bind 127.0.0.1
  @valid host $host
  handle @valid {
    header {
      X-Content-Type-Options nosniff
      Referrer-Policy no-referrer
      -Server
    }
    @discovery {
      method GET HEAD
      path /realms/eco/.well-known/openid-configuration /realms/eco/protocol/openid-connect/certs
    }
    handle @discovery {
      import upstream
    }
    @oidc_auth {
      method GET
      path /realms/eco/protocol/openid-connect/auth
    }
    handle @oidc_auth {
      import upstream
    }
    @token {
      method POST
      path /realms/eco/protocol/openid-connect/token /realms/eco/protocol/openid-connect/revoke
    }
    handle @token {
      import upstream
    }
    @login {
      method GET POST
      path /realms/eco/login-actions/authenticate /realms/eco/login-actions/restart /realms/eco/login-actions/required-action
    }
    handle @login {
      import upstream
    }
    @theme {
      method GET HEAD
      path_regexp theme ^/resources/[A-Za-z0-9_-]+/(login|common)/[A-Za-z0-9_./@%+-]+$
    }
    handle @theme {
      import upstream
    }
    @callback {
      method GET HEAD
      path /hub/account/callback
    }
    handle @callback {
      header Cache-Control "no-store"
      respond "Abra o Hub no Android para concluir a autenticacao." 400
    }
    # assetlinks.json remains denied until the actual APK signing fingerprint
    # has been verified and separately provisioned.
    handle {
      respond "Not found" 404
    }
  }
  handle {
    respond "Not found" 404
  }
}
EOF
chown root:eco_p11_edge "$conf/Caddyfile"
chmod 0640 "$conf/Caddyfile"
runuser -u eco_p11_edge -- "$base/caddy" validate --config "$conf/Caddyfile" --adapter caddyfile
cat > /etc/systemd/system/eco-p11-edge.service <<EOF
[Unit]
Description=Eco P11 loopback allowlisted edge
Requires=eco-p11-keycloak.service
After=eco-p11-keycloak.service
[Service]
User=eco_p11_edge
Group=eco_p11_edge
ExecStart=$base/caddy run --config $conf/Caddyfile --adapter caddyfile
Restart=on-failure
NoNewPrivileges=yes
PrivateTmp=yes
ProtectSystem=strict
ProtectHome=yes
ReadWritePaths=/var/lib/eco-p11/edge
Environment=HOME=/var/lib/eco-p11/edge
MemoryMax=256M
[Install]
WantedBy=multi-user.target
EOF
systemctl daemon-reload
systemctl start eco-p11-edge.service
systemctl is-active --quiet eco-p11-edge.service
for n in $(seq 1 30); do
  if curl -fsS --max-time 2 -H "Host: $host" -o /dev/null http://127.0.0.1:17611/realms/eco/.well-known/openid-configuration; then break; fi
  sleep 1
done
# Never print auth URL, code, cookie or query. Probe only the actual closed edge.
python3 - <<'PY'
import os, http.client, urllib.parse, json, secrets, base64, hashlib
from html.parser import HTMLParser
origin=os.environ["origin"]; host=os.environ["host"]
def request(path, method="GET", override=None):
    conn=http.client.HTTPConnection("127.0.0.1",17611,timeout=12)
    conn.request(method,path,headers={"Host":override or host})
    r=conn.getresponse()
    status=r.status
    data=r.read()
    conn.close()
    return status,data
s,b=request("/realms/eco/.well-known/openid-configuration")
assert s==200
d=json.loads(b)
assert d["issuer"]==origin+"/realms/eco"
assert "S256" in d["code_challenge_methods_supported"]
assert request("/realms/eco/protocol/openid-connect/certs")[0]==200
for path in ["/","/admin","/admin/","/admin/realms","/realms/master/.well-known/openid-configuration",
             "/metrics","/health","/realms/eco/account","/realms/eco/login-actions/registration","/.well-known/assetlinks.json"]:
    assert request(path)[0]==404, path
assert request("/realms/eco/.well-known/openid-configuration",override="invalid.example")[0]==404
challenge=base64.urlsafe_b64encode(hashlib.sha256(secrets.token_bytes(48)).digest()).rstrip(b"=").decode()
q=urllib.parse.urlencode(dict(client_id="eco-hub",response_type="code",scope="openid",redirect_uri=origin+"/hub/account/callback",state=secrets.token_urlsafe(18),code_challenge=challenge,code_challenge_method="S256"))
s,b=request("/realms/eco/protocol/openid-connect/auth?"+q)
assert s==200, "auth status"
class Page(HTMLParser):
    def __init__(self): super().__init__(); self.assets=[]; self.actions=[]
    def handle_starttag(self,tag,attrs):
        a=dict(attrs)
        if tag=="form" and "action" in a: self.actions.append(a["action"])
        for k in ("src","href"):
            if k in a and "/resources/" in a[k]: self.assets.append(a[k])
p=Page(); p.feed(b.decode())
assert any("/realms/eco/login-actions/authenticate" in a for a in p.actions), "login form missing"
for asset in set(p.assets):
    url=urllib.parse.urljoin(origin,asset)
    u=urllib.parse.urlsplit(url)
    assert u.scheme=="https" and u.netloc==host
    path=u.path+("?" + u.query if u.query else "")
    assert request(path)[0]==200, "theme asset unavailable"
print("ECO EDGE: discovery, JWKS, PKCE login form, theme assets, admin/master/health denial and Host denial passed.")
PY
systemctl enable eco-p11-edge.service
echo 'ECO EDGE READY LOCAL ONLY; no Funnel, no App Links or user account.'
