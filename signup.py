#!/usr/bin/env python3
import getpass, http.client, json, os, pathlib, re, secrets, subprocess, sys, tempfile, time, urllib.parse

BASE = pathlib.Path("/opt/eco-identity")
KC = BASE / "keycloak-26.8.3"
CONF = pathlib.Path("/etc/eco-p11/secrets/db-password")
UNIT = "eco-p11-keycloak.service"
os.umask(0o077)

def fail(msg):
    raise RuntimeError(msg)

def run(args):
    p = subprocess.run(args, stdin=subprocess.DEVNULL, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    if p.returncode:
        fail("command failed (exit %d): %s" % (p.returncode, args[0]))
    return p.stdout

def active(name):
    return subprocess.run(["systemctl", "is-active", "--quiet", name]).returncode == 0

def kc_request(method, path, body=None, token=None, form=False):
    headers = {"Host": host, "X-Forwarded-Host": host,
               "X-Forwarded-Proto": "https", "X-Forwarded-Port": "443"}
    if token: headers["Authorization"] = "Bearer " + token
    if body is not None:
        if form:
            headers["Content-Type"] = "application/x-www-form-urlencoded"
            body = urllib.parse.urlencode(body).encode()
        else:
            headers["Content-Type"] = "application/json"
            body = json.dumps(body).encode()
    c = http.client.HTTPConnection("127.0.0.1", 17610, timeout=15)
    try:
        c.request(method, path, body=body, headers=headers)
        r = c.getresponse()
        return r.status, r.read(2_000_000)
    finally:
        c.close()

def wait_ready():
    for _ in range(90):
        try:
            status, data = kc_request("GET", "/realms/eco/.well-known/openid-configuration")
            if status == 200 and json.loads(data)["issuer"] == "https://" + host + "/realms/eco":
                return
        except (OSError, ValueError, http.client.HTTPException):
            pass
        time.sleep(2)
    fail("Eco identity did not become ready")

def token_for(cid, secret):
    status, data = kc_request("POST", "/realms/master/protocol/openid-connect/token",
                        {"grant_type":"client_credentials","client_id":cid,"client_secret":secret}, form=True)
    if status != 200: fail("temporary service authentication failed: HTTP %d" % status)
    t = json.loads(data).get("access_token")
    if not t: fail("missing transient access token")
    return t

def get_json(path, token):
    status, body = kc_request("GET", path, token=token)
    if status != 200: fail("local admin read failed: HTTP %d" % status)
    return json.loads(body)

def remove_client(cid, secret, token=None):
    if token is None: token = token_for(cid, secret)
    vals = get_json("/admin/realms/master/clients?" + urllib.parse.urlencode({"clientId":cid}), token)
    ids = [x["id"] for x in vals if x["clientId"] == cid]
    if len(ids) != 1: fail("unexpected temporary client count")
    status, _ = kc_request("DELETE", "/admin/realms/master/clients/" + ids[0], token=token)
    if status != 204: fail("temporary client removal failed: HTTP %d" % status)
    status, _ = kc_request("POST", "/realms/master/protocol/openid-connect/token",
                     {"grant_type":"client_credentials","client_id":cid,"client_secret":secret}, form=True)
    if status != 401: fail("temporary client revocation not verified")

if os.geteuid() != 0 or not sys.stdin.isatty() or not sys.stderr.isatty():
    sys.exit("STOP: owner-root interactive console required.")
if not active("eco-p11-postgres.service") or not active(UNIT) or not active("eco-p11-edge.service"):
    sys.exit("STOP: isolated Eco services are not active.")
cfg = (KC / "conf/keycloak.conf").read_text()
match = re.search(r"^hostname=https://([a-z0-9.-]+\.ts\.net)$", cfg, re.M)
if not match or not CONF.is_file(): sys.exit("STOP: unexpected Eco configuration.")
host = match.group(1)
wait_ready()
MARKER = "    # assetlinks.json remains denied until the actual APK signing fingerprint\n"
BLOCK = """    # Eco pilot registration: read-only form and separately rate-limited submit.
    @registration_form {
      method GET
      path /realms/eco/login-actions/registration
    }
    handle @registration_form {
      import upstream
    }
    @registration_submit {
      method POST
      path /realms/eco/login-actions/registration
    }
    handle @registration_submit {
      forward_auth 127.0.0.1:17612 {
        uri /allow
        header_up -Cookie
        header_up -Authorization
        header_up -X-Forwarded-Uri
      }
      import upstream
    }
"""

def prepare(raw):
    if raw.count(MARKER) != 1:
        raise ValueError("unexpected baseline marker")
    if "/realms/eco/login-actions/registration" in raw or "17612" in raw:
        raise ValueError("registration already mentioned")
    if raw.count("bind 127.0.0.1") != 1 or "http://:17611" not in raw:
        raise ValueError("unexpected listener")
    if not re.search(r"@valid host [a-z0-9.-]+\.ts\.net\s", raw):
        raise ValueError("unexpected host matcher")
    if "admin off" not in raw or "auto_https off" not in raw:
        raise ValueError("unexpected Caddy global settings")
    return raw.replace(MARKER, BLOCK + MARKER)


GUARD = '#!/usr/bin/env python3\n"""Loopback-only admission guard for the Eco pilot registration POST route.\nNo cookies, credentials, addresses or request bodies are persisted or logged.\nA global rolling quota is intentionally independent of relay/client IP headers.\n"""\nimport http.server\nimport pathlib\nimport sqlite3\nimport time\n\nDB = pathlib.Path("/var/lib/eco-p11-registration/attempts.sqlite")\nBURST = 10\nDAILY = 40\nBURST_WINDOW = 600\nDAY_WINDOW = 86400\n\ndef reserve(db, now):\n    with sqlite3.connect(db, timeout=5, isolation_level=None) as conn:\n        conn.execute("PRAGMA busy_timeout=5000")\n        conn.execute("CREATE TABLE IF NOT EXISTS attempts (ts INTEGER NOT NULL)")\n        conn.execute("BEGIN IMMEDIATE")\n        try:\n            conn.execute("DELETE FROM attempts WHERE ts <= ?", (now-DAY_WINDOW,))\n            daily = conn.execute("SELECT COUNT(*) FROM attempts").fetchone()[0]\n            burst = conn.execute("SELECT COUNT(*) FROM attempts WHERE ts > ?", (now-BURST_WINDOW,)).fetchone()[0]\n            allowed = daily < DAILY and burst < BURST\n            if allowed:\n                conn.execute("INSERT INTO attempts(ts) VALUES (?)", (now,))\n            conn.execute("COMMIT")\n            return allowed\n        except BaseException:\n            conn.execute("ROLLBACK")\n            raise\n\nclass Guard(http.server.BaseHTTPRequestHandler):\n    protocol_version = "HTTP/1.0"\n    def log_message(self, *args):\n        pass\n    def do_GET(self):\n        if self.path.partition("?")[0] != "/allow" or self.headers.get("X-Forwarded-Method") != "POST":\n            self.send_response(403)\n            self.end_headers()\n            return\n        try:\n            granted = reserve(DB, int(time.time()))\n        except (OSError, sqlite3.Error):\n            self.send_response(503)\n            self.end_headers()\n            return\n        if granted:\n            self.send_response(204)\n            self.end_headers()\n        else:\n            body = b"Limite temporario de cadastro. Tente novamente mais tarde."\n            self.send_response(429)\n            self.send_header("Content-Type", "text/plain; charset=UTF-8")\n            self.send_header("Cache-Control", "no-store")\n            self.send_header("Retry-After", "600")\n            self.send_header("Content-Length", str(len(body)))\n            self.end_headers()\n            self.wfile.write(body)\n\nif __name__ == "__main__":\n    http.server.ThreadingHTTPServer(("127.0.0.1", 17612), Guard).serve_forever()\n'

edge=pathlib.Path("/etc/eco-p11/Caddyfile")
old=edge.read_text()
candidate=prepare(old)
unit=pathlib.Path("/etc/systemd/system/eco-p11-registration.service")
script=BASE/"registration-guard.py"
if unit.exists() or script.exists(): fail("unexpected existing guard")
if run(["ss","-H","-ltn","( sport = :17612 )"]).strip(): fail("guard port occupied")
script.write_text(GUARD)
script.chmod(0o644)
unit.write_text("""[Unit]
Description=Eco registration quota
After=local-fs.target
[Service]
DynamicUser=yes
StateDirectory=eco-p11-registration
StateDirectoryMode=0700
ExecStart=/usr/bin/python3 -I /opt/eco-identity/registration-guard.py
Restart=on-failure
ProtectSystem=strict
ProtectHome=yes
NoNewPrivileges=yes
PrivateTmp=yes
MemoryMax=96M
TasksMax=32
[Install]
WantedBy=multi-user.target
""")
unit.chmod(0o644)
run(["systemctl","daemon-reload"])
run(["systemctl","enable","--now",unit.name])
time.sleep(1)
def probe_guard():
    c=http.client.HTTPConnection("127.0.0.1",17612,timeout=3)
    c.request("GET","/allow")
    if c.getresponse().status!=403: fail("guard negative test failed")
    c.close()
probe_guard()
def replace_edge(raw,activate):
    tmp=edge.with_name("Caddyfile.signup")
    with tmp.open("x") as f: f.write(raw)
    os.chown(tmp,0,edge.stat().st_gid)
    tmp.chmod(0o640)
    run(["runuser","-u","eco_p11_edge","--",str(BASE/"caddy"),"validate","--config",str(tmp),"--adapter","caddyfile"])
    if activate:
        tmp.replace(edge)
        run(["systemctl","restart","eco-p11-edge"])
    else: tmp.unlink()
replace_edge(candidate,False)
print("GUARD ACTIVE; config validated",flush=True)
cid = "eco-p11-bootstrap-" + secrets.token_hex(8)
secret = secrets.token_urlsafe(48)
work = pathlib.Path(tempfile.mkdtemp(prefix="eco-p11-provision-", dir="/run"))
secretfile = work / "admin-secret"
secretfile.write_text(secret + "\n")
(work / "client-id").write_text(cid + "\n")
os.chmod(secretfile, 0o600)
created = False
bootstrapped = False
cleaned = False
t = None
try:
    # Dedicated temporary admin service credential; all admin access loopback only.
    run(["systemctl", "stop", UNIT])
    try:
        run(["systemd-run", "--unit="+cid, "--wait", "--collect", "--pipe",
             "--uid=eco_p11_kc", "--gid=eco_p11_kc",
             "--property=WorkingDirectory="+str(KC),
             "--property=LoadCredential=db-password:"+str(CONF),
             "--property=LoadCredential=admin-secret:"+str(secretfile),
             "--property=ProtectSystem=strict", "--property=ProtectHome=yes",
             "--property=PrivateTmp=yes", "--property=NoNewPrivileges=yes",
             "--property=ReadWritePaths=/var/lib/eco-p11/keycloak",
             "/bin/sh","-c",
             'set -eu; export KC_DB_PASSWORD="$(cat "$CREDENTIALS_DIRECTORY/db-password")"; '
             'export TEMP_SECRET="$(cat "$CREDENTIALS_DIRECTORY/admin-secret")"; '
             'exec /opt/eco-identity/keycloak-26.8.3/bin/kc.sh bootstrap-admin service '
             '--client-id "$1" --client-secret:env=TEMP_SECRET --optimized --no-prompt',
             "sh",cid])
        bootstrapped = True
    finally:
        run(["systemctl", "start", UNIT])
        run(["systemctl", "start", "eco-p11-edge.service"])
    wait_ready()
    t = token_for(cid, secret)
    realm = get_json("/admin/realms/eco", t)
    if realm.get("registrationAllowed") is not False:
        fail("public registration unexpectedly enabled")

    if not realm.get("bruteForceProtected") or realm.get("resetPasswordAllowed"): fail("realm policy mismatch")
    status,_=kc_request("PUT","/admin/realms/eco",{"registrationAllowed":True},token=t)
    if status!=204 or not get_json("/admin/realms/eco",t).get("registrationAllowed"): fail("registration update failed")
    created=True
except (RuntimeError, OSError, ValueError, http.client.HTTPException) as exc:
    print("STOP:", str(exc) if isinstance(exc, RuntimeError) else type(exc).__name__, file=sys.stderr)
finally:
    if active(UNIT):
        try:
            remove_client(cid,secret,t)
            cleaned=True
        except Exception:
            # Retain root-only recovery material if the bootstrap may have succeeded.
            print("ATENCAO: revogacao do cliente temporario nao confirmada; material root-only preservado em",work,file=sys.stderr)
    if cleaned:
        secretfile.unlink()
        (work / "client-id").unlink()
        work.rmdir()
        print("Cliente administrativo temporario removido; nenhum privilegio persistente concedido.")
    elif not bootstrapped:
        print("Se a inicializacao falhou, revisar estado isolado antes de repetir.",file=sys.stderr)
if not created or not cleaned or not active("eco-p11-edge.service") or not active(UNIT):
    sys.exit(1)

import hashlib,base64,html,re
def query(path):
    c=http.client.HTTPConnection("127.0.0.1",17611,timeout=8)
    c.request("GET",path,headers={"Host":host})
    r=c.getresponse()
    result=r.status,r.read().decode()
    c.close()
    return result
try:
    probe_guard()
    replace_edge(candidate,True)
    time.sleep(1)
    for path in ["/admin/","/realms/master/.well-known/openid-configuration","/health","/metrics"]:
        if query(path)[0]!=404: fail("restricted route reachable")
    q=urllib.parse.urlencode(dict(client_id="eco-hub",response_type="code",scope="openid",redirect_uri="https://"+host+"/hub/account/callback",state=secrets.token_urlsafe(24),code_challenge=base64.urlsafe_b64encode(hashlib.sha256(secrets.token_bytes(40)).digest()).rstrip(b"=").decode(),code_challenge_method="S256"))
    code,page=query("/realms/eco/protocol/openid-connect/auth?"+q)
    if code!=200 or "/realms/eco/login-actions/registration" not in page: fail("signup link missing")
    print("ECO SIGNUP LINK OK; ADMIN BLOCKED; TEMP ADMIN REVOKED")
except BaseException:
    replace_edge(old,True)
    raise
