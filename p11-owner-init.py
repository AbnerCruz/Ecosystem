#!/usr/bin/env python3
"""Owner-interactive provisioner for the isolated Eco P11 deployment.
No public admin access, no open registration, no password in command args/logs.
Requires a root TTY; the temporary master service client is removed afterward.
"""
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

def http(method, path, body=None, token=None, form=False):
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
            status, data = http("GET", "/realms/eco/.well-known/openid-configuration")
            if status == 200 and json.loads(data)["issuer"] == "https://" + host + "/realms/eco":
                return
        except (OSError, ValueError, http.client.HTTPException):
            pass
        time.sleep(2)
    fail("Eco identity did not become ready")

def token_for(cid, secret):
    status, data = http("POST", "/realms/master/protocol/openid-connect/token",
                        {"grant_type":"client_credentials","client_id":cid,"client_secret":secret}, form=True)
    if status != 200: fail("temporary service authentication failed: HTTP %d" % status)
    t = json.loads(data).get("access_token")
    if not t: fail("missing transient access token")
    return t

def get_json(path, token):
    status, body = http("GET", path, token=token)
    if status != 200: fail("local admin read failed: HTTP %d" % status)
    return json.loads(body)

def remove_client(cid, secret, token=None):
    if token is None: token = token_for(cid, secret)
    vals = get_json("/admin/realms/master/clients?" + urllib.parse.urlencode({"clientId":cid}), token)
    ids = [x["id"] for x in vals if x["clientId"] == cid]
    if len(ids) != 1: fail("unexpected temporary client count")
    status, _ = http("DELETE", "/admin/realms/master/clients/" + ids[0], token=token)
    if status != 204: fail("temporary client removal failed: HTTP %d" % status)
    status, _ = http("POST", "/realms/master/protocol/openid-connect/token",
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
print("Criar a primeira conta Eco (usuario normal, cadastro publico continua fechado).")
username = input("Nome de usuario (ex.: abner): ").strip().lower()
if not re.fullmatch(r"[a-z0-9][a-z0-9._-]{2,63}", username):
    sys.exit("STOP: usuario invalido.")
first = input("Nome: ").strip()
last = input("Sobrenome: ").strip()
email = input("Email: ").strip()
if not first or not last or not re.fullmatch(r"[^\s@]+@[^\s@]+\.[^\s@]+", email):
    sys.exit("STOP: nome, sobrenome e email validos obrigatorios.")
password = getpass.getpass("Senha (minimo 12 caracteres, nao aparece): ")
confirm = getpass.getpass("Confirme a senha: ")
if len(password) < 12 or password.casefold() == username.casefold() or password != confirm:
    sys.exit("STOP: senha invalida ou confirmacao diferente.")
del confirm
if input("Digite CRIAR para concluir: ").strip() != "CRIAR":
    sys.exit("Cancelado; nenhuma alteracao.")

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
    users = get_json("/admin/realms/eco/users?max=2", t)
    if users: fail("not an empty pilot realm; stop without modifying existing accounts")
    status, _ = http("POST", "/admin/realms/eco/users", {
        "username":username,"enabled":True,"firstName":first,"lastName":last,
        "email":email,"emailVerified":False,"requiredActions":[],
        "credentials":[{"type":"password","value":password,"temporary":False}]
    }, token=t)
    del password
    if status != 201: fail("user creation failed: HTTP %d" % status)
    created = True
    users = get_json("/admin/realms/eco/users?"+urllib.parse.urlencode({"username":username,"exact":"true"}),t)
    if len(users)!=1 or users[0]["username"]!=username or users[0].get("enabled") is not True:
        fail("user readback not verified")
    uid=users[0]["id"]
    roles=get_json("/admin/realms/eco/users/"+uid+"/role-mappings/realm/composite",t)
    if any(r["name"] in ("admin","realm-admin","manage-users","manage-realm") for r in roles):
        fail("unexpected administrative role")
    print("Conta Eco criada e verificada no servidor; sem privilegios administrativos.")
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
print("ECO OWNER READY: conta normal criada; login no Hub ainda precisa ser testado.")
