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
import urllib.request,hashlib
new="conta.abicruz.com.br"
edge=pathlib.Path('/etc/eco-p11/Caddyfile')
old=edge.read_text()
if host not in old or '17612' not in old or not active('eco-p11-registration.service'):fail('check signup service')
print('HTTPS checks')
for url in ['https://abicruz.com.br/Abihub.apk','https://'+new+'/.well-known/assetlinks.json']:
    with urllib.request.urlopen(url,timeout=20) as response:
        if response.url!=url:fail('unexpected redirect')
        data=response.read()
    if url.endswith('apk'):
        if data!=pathlib.Path('Hub.apk').read_bytes():fail('bad APK')
        print('download verified',hashlib.sha256(data).hexdigest())
    elif data!=(BASE/'abi-links/assetlinks.json').read_bytes():fail('links mismatch')
print('links verified')
previous=host
host=new
config=KC/'conf/keycloak.conf'
pathlib.Path('kc.before').write_text(cfg)
pathlib.Path('edge.before').write_text(old)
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
    config.write_text(cfg.replace(previous,new))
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
    def policy(r):
        if not r.get('registrationAllowed') or not r.get('bruteForceProtected') or r.get('resetPasswordAllowed') or r.get('verifyEmail'):fail('check policy')
    policy(realm)
    base='/admin/realms/eco/clients'
    clients=get_json(base+'?clientId=eco-hub',t)
    if len(clients)!=1:fail('client count')
    path=base+'/'+clients[0]['id']
    client=get_json(path,t)
    callback='/hub/account/callback'
    if not client['publicClient'] or client['redirectUris']!=['https://'+previous+callback]:fail('unexpected client')
    redirect=['https://'+new+callback]
    updated=False
    if kc_request('PUT',path,dict(client,name='Abihub',redirectUris=redirect),token=t)[0]!=204:fail('client update')
    updated=True
    if kc_request('PUT','/admin/realms/eco',{'displayName':'Conta Abi'},token=t)[0]!=204:fail('realm update')
    policy(get_json('/admin/realms/eco',t))
    if get_json(path,t)['redirectUris']!=redirect:fail('redirect mismatch')
    edge.write_text(old.replace(previous,new))
    run(['systemctl','restart','eco-p11-edge'])
    created=True
except (RuntimeError, OSError, ValueError, http.client.HTTPException) as exc:
    if globals().get("updated") and kc_request("PUT",path,client,token=t)[0]!=204:fail("restore client manually")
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

    if cleaned and not created:
        config.write_text(cfg)
        edge.write_text(old)
        run(['systemctl','restart',UNIT])
        run(['systemctl','restart','eco-p11-edge'])
    sys.exit(1)
for path in ['/admin/','/realms/master/.well-known/openid-configuration','/health']:
    c=http.client.HTTPSConnection(new,timeout=10)
    c.request('GET',path)
    r=c.getresponse()
    print(path,r.status)
    if r.status not in (403,404):fail('unexpected response')
    c.close()
with urllib.request.urlopen('https://'+new+'/realms/eco/.well-known/openid-configuration',timeout=10) as f:
    if json.load(f)['issuer']!='https://'+new+'/realms/eco':fail('issuer mismatch')
print('OIDC OK')
import http.client,http.cookies,urllib.parse as u,hashlib,secrets,base64,html,re,pathlib
host=re.search(r'@valid host ([a-z0-9.-]+)',pathlib.Path('/etc/eco-p11/Caddyfile').read_text())[1]
origin='https://'+host
cookies={}
def get(path):
    conn=http.client.HTTPSConnection(host,443,timeout=10)
    conn.request('GET',path,headers={'Host':host,'Cookie':'; '.join(k+'='+v for k,v in cookies.items())})
    r=conn.getresponse()
    for k,v in r.getheaders():
        if k.lower()=='set-cookie':
            cookies.update({n:m.coded_value for n,m in http.cookies.SimpleCookie(v).items()})
    print(r.status,u.urlsplit(path).path)
    if r.status!=200: raise SystemExit(1)
    body=r.read().decode()
    conn.close()
    return body
q=u.urlencode(dict(client_id='eco-hub',response_type='code',scope='openid',redirect_uri=origin+'/hub/account/callback',state=secrets.token_urlsafe(24),code_challenge=base64.urlsafe_b64encode(hashlib.sha256(secrets.token_bytes(40)).digest()).rstrip(b'=').decode(),code_challenge_method='S256'))
page=get('/realms/eco/protocol/openid-connect/auth?'+q)
route='/realms/eco/login-actions/registration'
link=next(html.unescape(s) for s in re.findall('href="([^"]+)"',page) if route in s)
url=u.urlsplit(u.urljoin(origin,link))
if url.scheme!='https' or url.netloc!=host or url.path!=route:raise SystemExit('invalid destination')
form=get(route+'?'+url.query)
if not all(('name="'+f+'"') in form for f in ['email','password','password-confirm']) or route not in form:raise SystemExit('form incomplete')
print('REGISTER FORM OK; NO POST')
