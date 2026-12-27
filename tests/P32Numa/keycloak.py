"""Isolated Keycloak lab. Accepts only local tool binaries and a pinned upstream archive."""
import base64
from contextlib import ExitStack
import hashlib
import html
import http.client as http_client
import ssl
import json
import os
from pathlib import Path
import re
import runpy
import secrets
import signal
import socket
import sqlite3
import subprocess
import sys
import tarfile
import tempfile
import time
import uuid
from urllib.parse import parse_qs, urlsplit

from cryptography.hazmat.primitives import serialization
from cryptography.x509 import load_der_x509_certificate
import requests

from native import check, stop

OPS = Path(__file__).resolve().parents[2] / "apps/institution/deploy/messages"
ARCHIVE = "93c1f35fe34d210332c54f16ce7feb6e01b4da456baa5d6700d18125b98e2641"

def port():
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        return str(sock.getsockname()[1])

def run(service, caddy, archive, ui=None, worker=None):
    split = ui == "--session-edge"
    if split:
        import session_edge as edge_lab
        check(not worker, "only one lab mode")
        ui = None
        ORIGIN = "https://" + edge_lab.HOST
    else:
        ORIGIN = "https://127.0.0.1"
    ISSUER = ORIGIN + "/realms/eco"
    OIDC = ISSUER + "/protocol/openid-connect"
    limits = ui == "--worker-limits"
    if limits:
        check(not worker, "only one lab mode")
        ui = None
    if worker:
        check(ui, "delivery needs the UI driver")
        worker = Path(worker).resolve(strict=True)
    check(os.geteuid() != 0, "run unprivileged")
    os.umask(0o077)
    service, caddy, archive = (Path(p).resolve(strict=True) for p in (service, caddy, archive))
    with archive.open("rb") as f:
        check(hashlib.file_digest(f, "sha256").hexdigest() == ARCHIVE, "unexpected Keycloak")
    with tempfile.TemporaryDirectory(prefix="p32-kc-") as work, ExitStack() as stack:
        root = Path(work)
        if split:
            edge_lab.isolate(stack)
        env = {x:os.environ[x] for x in ("PATH","DOTNET_ROOT","LANG") if x in os.environ}
        env.update(HOME=work, TMPDIR=work, XDG_DATA_HOME=work, XDG_CONFIG_HOME=work,
                   JAVA_OPTS_APPEND=f"-Xms64m -Xmx360m -XX:ActiveProcessorCount=2 -Djava.io.tmpdir={work}",
                   SSL_CERT_FILE=str(root/"lab.pem"))
        def start(*args):
            proc = subprocess.Popen(args, cwd=root, env=env, stdout=subprocess.DEVNULL, stderr=subprocess.STDOUT)
            stack.callback(stop, proc)
            return proc
        def http(method, url, **kwargs):
            check(url.startswith((ORIGIN + "/", "http://127.0.0.1:")), "non-local request")
            return browser.request(method, url, timeout=8, allow_redirects=False, **kwargs)
        def ready(proc, url):
            deadline = time.monotonic() + 140
            while time.monotonic() < deadline and proc.poll() is None:
                try:
                    if http("GET", url).status_code == 200:
                        return
                except requests.ConnectionError:
                    pass
                time.sleep(.3)
            raise RuntimeError("isolated process unavailable")
        browser = stack.enter_context(requests.Session())
        browser.trust_env = False
        browser.verify = env["SSL_CERT_FILE"]
        with tarfile.open(archive) as tar:
            tar.extractall(root, filter="data")
        kc = root / "keycloak-26.8.3"
        lab = runpy.run_path(str(OPS/"client.py"))["proposal"]()
        check(lab["enabled"] is False, "expected inactive proposal")
        lab.update(enabled=True, redirectUris=[ORIGIN + "/numa/account/callback"])
        sync = json.loads(json.dumps(lab))
        sync["clientId"] = "eco-numa"
        sync["protocolMappers"][0]["config"]["claim.value"] = sync["clientId"]
        sync["protocolMappers"][1]["config"]["included.custom.audience"] = "lab-sync"
        password = secrets.token_urlsafe()
        realm = dict(realm="eco", enabled=True, registrationAllowed=False, revokeRefreshToken=True,
                     refreshTokenMaxReuse=0, clients=[sync,lab], users=[dict(username="fixture", enabled=True,
                     firstName="Test", lastName="Lab", email="test@example.invalid", emailVerified=True,
                     credentials=[dict(type="password", value=password, temporary=False)])])
        if ui:
            tests = Path(ui).resolve(strict=True)
            peer_password = secrets.token_urlsafe()
            peer_subject = str(uuid.uuid4())
            realm["users"].append(dict(username="peer",id=peer_subject,enabled=True,
                firstName="Test",lastName="Peer",email="peer@example.invalid",emailVerified=True,
                credentials=[dict(type="password",value=peer_password,temporary=False)]))
        imports = kc / "data/import"
        imports.mkdir(parents=True)
        (imports/"eco-realm.json").write_text(json.dumps(realm))
        kp = port()
        keycloak = start(kc/"bin/kc.sh", "start-dev", "--http-host=127.0.0.1", "--http-port=" + kp,
                         "--hostname=" + ORIGIN, "--import-realm", "--cache=local")
        name = edge_lab.HOST if split else "127.0.0.1"
        san = "DNS:" if split else "IP:"
        subprocess.run(["openssl","req","-x509","-newkey","rsa:2048","-noenc","-days","1",
                        "-subj","/CN="+name,"-addext","subjectAltName="+san+name,
                        "-addext","extendedKeyUsage=serverAuth","-keyout","tls.key","-out","lab.pem"],
                       cwd=root, env=env, check=True, stderr=subprocess.DEVNULL)
        sock = root / "app.sock"
        snippet = (OPS/"routes.caddy").read_text().replace("/run/abi-messages/service.sock", str(sock))
        if worker:
            # Suppress only the response to a successful send, including the identical retry.
            lost = snippet.replace("@abiMessages", "@lost").replace(
                "header_up Host {host}", """header_up Host {host}
        @committed status 200
        handle_response @committed {
            respond 503
        }""")
            snippet = "@lost path /api/v1/commands/messages.send\n" + lost.split("\n",1)[1] + snippet.replace(
                "/api/v1/commands/messages.send", "/api/v1/commands/executions.list /api/v1/commands/artifacts.read")
        config = root/"Caddyfile"
        config.write_text(edge_lab.config_for(kp, snippet) if split else """{
    admin off
    auto_https off
}
https://127.0.0.1 {
    bind 127.0.0.1
    tls lab.pem tls.key
    handle /realms/eco/* {
        reverse_proxy 127.0.0.1:""" + kp + """
    }
""" + snippet + """
    handle {
        respond 404
    }
}
""")
        routed = config.read_text()
        baseline = routed.replace(snippet, "")
        if split:
            config.write_text(baseline)
            with_session = routed + edge_lab.session_site(OPS,kp)
        edge = start(caddy, "run", "--config", config, "--adapter", "caddyfile")
        local = "http://127.0.0.1:" + port()
        data = root/"data"
        app = (["dotnet", service] if service.suffix==".dll" else [service]) + ["serve", "--data", data]
        init = start(*app, "--urls", local)
        ready(init, local+"/ready")
        def setup(operation, body, token=None):
            res = http("POST", local+"/api/v1/"+operation, json=body,
                       headers={"Authorization":"Bearer "+token} if token else {})
            check(res.status_code == 200, "synthetic provisioning")
            return res.json()["data"]
        owner = setup("bootstrap",dict(install_code=(data/"install-code.txt").read_text().strip(), owner_name="lab"))
        member = setup("commands/principals.create_human",dict(name="Lab"),owner["token"])
        participants = [member["id"]]
        if ui:
            peer = setup("commands/principals.create_human",dict(name="Peer"),owner["token"])
            participants.append(peer["id"])
        conversation = dict(title="Entrega",participants=participants)
        if worker or limits:
            def make(command, **kwargs):
                return setup("commands/"+command, kwargs, owner["token"])["id"]
            org = make("organizations.create",name="Lab")
            url = "https://scripted.invalid/v1"
            if limits:
                # An unserved, reserved loopback address. Even a connection is a failure.
                sentinel = stack.enter_context(socket.socket())
                sentinel.bind(("127.0.0.1", 0))
                sentinel.listen()
                sentinel.setblocking(False)
                url = f"http://127.0.0.1:{sentinel.getsockname()[1]}/v1"
            provider = make("providers.create",name="scripted",base_url=url,
                            default_model="scripted-1",cost_policy="declared_free")
            agent = make("agents.create",name="Mai",home_org_id=org,provider_id=provider,
                         tools=["messages.send","artifacts.create"])
            participants.append(agent)
            conversation["organization_id"] = org
            for principal, action in [(agent,"artifacts.create"),(member["id"],"executions.read"),
                                      (member["id"],"artifacts.read")]:
                setup("commands/grants.create",dict(subject_id=principal,action=action,scope="org:"+org),owner["token"])
        chat = setup("commands/conversations.create",conversation,owner["token"])
        stop(init)
        print("PASS isolated participant")
        check(edge.poll() is None, "Caddy config")
        ready(keycloak, ISSUER+"/.well-known/openid-configuration")
        print("PASS Keycloak 26.8.3")
        def bearer(client, interactive=False):
            verifier, state = secrets.token_urlsafe(48), secrets.token_urlsafe()
            challenge = base64.urlsafe_b64encode(hashlib.sha256(verifier.encode()).digest()).rstrip(b"=").decode()
            redirect = lab["redirectUris"][0]
            params=dict(response_type="code",client_id=client,redirect_uri=redirect,scope="openid",
                        state=state,code_challenge=challenge,code_challenge_method="S256")
            if not interactive:
                params["prompt"]="none"
            res = http("GET", OIDC+"/auth",params=params)
            if interactive:
                match = re.search(r'<form[^>]*action="([^"]+)"', res.text)
                check(match, "login form")
                res = http("POST",html.unescape(match[1]),data=dict(username="fixture",password=password))
            target = res.headers.get("location","")
            query = parse_qs(urlsplit(target).query)
            check(target.startswith(redirect+"?") and query.get("state")==[state] and "code" in query,"SSO callback")
            return token(dict(grant_type="authorization_code",client_id=client,redirect_uri=redirect,
                              code=query["code"][0],code_verifier=verifier))
        def token(body):
            res = http("POST",OIDC+"/token", data=body)
            check(res.status_code == 200,"token")
            return res.json()
        sync_access = bearer(sync["clientId"],True)["access_token"]
        if split:
            edge_lab.transition(root,edge,config,with_session,True)
            status,_,payload = edge_lab.probe(root,edge_lab.PRIVATE,bearer=sync_access)
            check(status==200,"verified local fixture subject")
            subject = json.loads(payload)["sub"]
        else:
            verified = http("GET",OIDC+"/userinfo",headers={"Authorization":"Bearer "+sync_access})
            check(verified.status_code==200,"verified fixture subject")
            subject = verified.json()["sub"]
        keys = http("GET",OIDC+"/certs").json()["keys"]
        signing, = [k for k in keys if k.get("alg")=="RS256" and k.get("use")=="sig"]
        public = load_der_x509_certificate(base64.b64decode(signing["x5c"][0])).public_key()
        profile = root/"profile.json"
        profile.write_text(json.dumps(dict(Origin=ORIGIN+"/",Instance=owner["instance_id"],Issuer=ISSUER,
            Client=lab["clientId"],Audience="abi-mensagens-numa-v1",SyncAudience="lab-sync",
            KeyId=signing["kid"],PublicKey=public.public_bytes(serialization.Encoding.PEM,
                       serialization.PublicFormat.SubjectPublicKeyInfo).decode())))
        digest = hashlib.sha256(profile.read_bytes()).hexdigest()
        (root/"sessions").mkdir()
        sessions = root/"sessions/current"
        def policy(op, revision=None, ok=True, actor=None, sub=subject):
            args = [sys.executable, OPS/"policy.py",op,profile,digest]
            if op=="init-sessions":
                args += ["--sessions",sessions]
            row = dict(subject=sub,participant=actor or member["id"],revision=revision)
            result = subprocess.run(args,input=json.dumps(row),text=True,env=env,cwd=root,capture_output=True)
            check((result.returncode==0)==ok,"policy "+op)
        policy("init-policy")
        policy("init-sessions")
        worker_args = ["--messages-deliveries"] if worker else []
        if limits:
            policy("grant",0)
            spec = Path(str(profile) + ".worker")
            spec.write_text(json.dumps(dict(AuthoritySha256=digest, Participant=member["id"], Revision=1,
                Conversation=chat["id"], Organization=org, Agent=agent, Provider=provider, BaseUrl=url,
                Model="scripted-1", MaxSteps=12, MaxOutputTokens=256,
                Expires=time.strftime("%Y-%m-%dT%H:%M:%SZ",time.gmtime(time.time()+300)))))
            worker_args = ["--messages-deliveries","--messages-worker",hashlib.sha256(spec.read_bytes()).hexdigest()]
        def isolated():
            server=start(*app,"--messages-profile",profile,"--messages-sessions",sessions,"--messages-socket",sock,
                         *worker_args)
            ready(server,ORIGIN+"/api/v1/openapi.json")
            return server
        server = isolated()
        print("PASS isolated socket and HTTPS")
        if ui:
            policy("grant",0)
            policy("grant",0,actor=peer["id"],sub=peer_subject)
            # A JWT issued in the same second as the decision is not eligible.
            time.sleep(1.1)
            phases = ("lost","reject","revoke","accept") if worker else ("send","reply","read")
            for phase in phases:
                client_dir = root / phase
                client_dir.mkdir()
                msg = dict(instance=owner["instance_id"],phase=phase,
                    user="peer" if phase=="reply" else "fixture",
                    password=peer_password if phase=="reply" else password)
                if worker:
                    msg.update(org=org,agent=agent,principal=member["id"],chat=chat["id"])
                command = ["dotnet",tests,"-explicit","only","-method",
                    "Urbe.Client.Tests.HeadlessUiTests.P32_AccountBrowserMessages"]
                options = dict(cwd=client_dir,env=env | {"TMPDIR":str(client_dir)},text=True)
                if phase == "revoke":
                    with subprocess.Popen(command,stdin=subprocess.PIPE,stdout=subprocess.PIPE,
                                          stderr=subprocess.PIPE,**options) as proc:
                        try:
                            proc.stdin.write(json.dumps(msg)+"\n")
                            proc.stdin.close()
                            proc.stdin = None
                            deadline = time.monotonic()+80
                            while not (client_dir/"preview").exists() and proc.poll() is None and time.monotonic()<deadline:
                                time.sleep(.05)
                            check((client_dir/"preview").exists(),"preview before revocation")
                            policy("revoke",1)
                            (client_dir/"revoked").touch()
                            out,err = proc.communicate(timeout=60)
                            result = subprocess.CompletedProcess(command,proc.returncode,out,err)
                        finally:
                            stop(proc)
                    policy("grant",2)
                    time.sleep(1.1)
                else:
                    result = subprocess.run(command,
                        input=json.dumps(msg),**options,capture_output=True,timeout=120)
                lines = re.findall(r"MessagesPkceUiTests[.]cs[(]([0-9]+),",result.stdout+result.stderr)
                check(result.returncode==0 and re.search(r"Total: +1, Errors: 0, Failed: 0, Skipped: 0, Not Run: 0",result.stdout),
                    f"UI {phase} failed, rc={result.returncode}, lines={lines[:5]}")
                if phase == "lost":
                    drain = subprocess.run(["dotnet",worker,"-explicit","only","-method",
                        "Institution.Tests.MessageDeliveryLab.DrainLabRequest"],
                        env=env,cwd=root,text=True,capture_output=True,timeout=90)
                    trace = re.findall(r"MessageDeliveryLab[.]cs[(]([0-9]+),",drain.stdout+drain.stderr)
                    check(drain.returncode == 0 and re.search(r"Total: +1, Errors: 0, Failed: 0, Skipped: 0, Not Run: 0",drain.stdout),
                          f"worker failed, rc={drain.returncode}, lines={trace[:4]}")
                    print("PASS lost acknowledgement, same-key retry, process exit, one job, artifact and reply")
                elif worker:
                    print(f"PASS {phase}: native menu, PKCE, completed task, preview and local file assertions")
                else:
                    print(f"PASS {phase}: menu, browser SSO, PKCE, authorship, logout of both clients")
            return
        def call(access,path="whoami",status=200,body=None):
            res=http("GET" if body is None else "POST",ORIGIN+"/api/v1/"+path,json=body,
                     headers={"Authorization":"Bearer "+access,"Idempotency-Key":"case-1"} if body and "body" in body
                     else {"Authorization":"Bearer "+access})
            check(res.status_code==status,"unexpected "+path+" status "+str(res.status_code))
            return res.json()["data"] if status==200 else None
        if split:
            policy("grant",0)
            time.sleep(1.1)
            isolated_session = bearer(lab["clientId"])
            access = isolated_session["access_token"]
            call(sync_access,status=401)
            check(call(access)["you"] == member["id"], "session admission")
            # Remove only the session listener. An otherwise valid JWT must stop working.
            edge_lab.transition(root,edge,config,routed,False)
            call(access,status=401)
            edge_lab.transition(root,edge,config,with_session,True)
            check(call(access)["you"] == member["id"], "reconnect same session")
            print("PASS admission fails closed during loss of local listener and resumes after repair")
            result = http("POST",OIDC+"/logout",data=dict(client_id=lab["clientId"],
                          refresh_token=isolated_session["refresh_token"]))
            check(result.status_code in (200,204), "logout")
            call(access,status=401)
            print("PASS same bearer denied after IdP logout, separate audience and subject verified")
            edge_lab.transition(root,edge,config,baseline,False)
            check(config.read_text()==baseline and
                  http("GET",ORIGIN+"/api/v1/openapi.json").status_code == 404,"withdrawal")
            return
        if limits:
            time.sleep(1.1)
            access = bearer(lab["clientId"])["access_token"]
            check(call(access)["you"] == member["id"], "binding")
            request = dict(conversation_id=chat["id"],body="Test only")
            send = lambda: call(access,"commands/messages.send",body=request)
            check(send() == send(), "replay")
            with ExitStack() as cleanup:
                db = sqlite3.connect((data/"institution.db").as_uri()+"?mode=ro",uri=True)
                cleanup.callback(db.close)
                deadline = time.monotonic()+15
                while time.monotonic()<deadline:
                    row, = db.execute("SELECT state,wait_reason FROM executions")
                    if row[0]=="waiting":
                        break
                    time.sleep(.1)
                check(row == ("waiting","budget_required: hard agent tokens"),"unexpected worker state")
                check(db.execute("SELECT count(*) FROM reservations").fetchone()==(0,),"unexpected reservation")
                try:
                    conn,_ = sentinel.accept()
                except BlockingIOError:
                    pass
                else:
                    conn.close()
                    raise RuntimeError("provider contacted")
            policy("revoke",1)
            call(access,status=401)
            print("PASS actual isolated worker, one pending request, no account, no hold or connection, binding revoked")
            return
        call(owner["token"],status=401)
        call(sync_access,status=401)
        call(sync_access,"commands/tokens.create",404,{})
        before=bearer(lab["clientId"])
        call(before["access_token"],status=401)
        policy("grant",0)
        policy("grant",0,False)
        policy("revoke",1,False,owner["owner_id"])
        time.sleep(1.1)
        session=bearer(lab["clientId"])
        access=session["access_token"]
        call(access,"commands/conversations.list",401,{})
        identity=call(access)
        check(identity["sub"]==subject and identity["you"]==member["id"] and not identity["is_owner"],"assignment")
        print("PASS SSO + PKCE, distinct audience and explicit binding")
        # Only the Unix peer (Caddy) may supply the network address used
        # for throttling. A denied peer must not lock out the entire socket.
        second = http_client.HTTPSConnection("127.0.0.1", 443, timeout=8,
            source_address=("127.0.0.2",0), context=ssl.create_default_context(cafile=browser.verify))
        stack.callback(second.close)
        for value in [sync_access]*10+[access]:
            second.request("GET","/api/v1/whoami",headers={"Authorization":"Bearer "+value,
                           "X-Abi-Peer":"127.0.0.1"})
            denied = second.getresponse()
            check(denied.status == 401,"second peer must stay blocked")
            denied.read()
        check(call(access)==identity,"independent client still admitted")
        print("PASS peer isolation through Unix socket")
        message=dict(conversation_id=chat["id"],body="Case")
        receipt=call(access,"commands/messages.send",body=message)
        time.sleep(1.1)
        updated=token(dict(grant_type="refresh_token",client_id=lab["clientId"],refresh_token=session["refresh_token"]))
        newer=updated["access_token"]
        check(call(newer)==identity,"same actor after refresh")
        stop(server)
        check(not sock.exists(), "socket still occupied")
        server = isolated()
        call(access,status=401)
        check(call(newer,"commands/messages.send",body=message)==receipt,"idempotent receipt")
        policy("revoke",1)
        call(newer,"commands/messages.send",401,message)
        policy("grant",2)
        call(newer,status=401)
        time.sleep(1.1)
        last=bearer(lab["clientId"])
        check(call(last["access_token"])==identity,"regrant")
        result=http("POST",OIDC+"/logout",data=dict(client_id=lab["clientId"],refresh_token=last["refresh_token"]))
        check(result.status_code in (200,204),"logout")
        call(last["access_token"],status=401)
        print("PASS refresh, restart, replay, withdrawal, regrant, IdP logout")
        config.write_text(baseline)
        edge.send_signal(signal.SIGUSR1)
        deadline = time.monotonic() + 10
        while http("GET",ORIGIN+"/api/v1/openapi.json").status_code != 404:
            check(time.monotonic()<deadline and edge.poll() is None, "route not withdrawn")
            time.sleep(.1)
        check(http("GET",ISSUER+"/.well-known/openid-configuration").status_code == 200, "issuer affected")
        stop(server)
        print("PASS route withdrawn, same Caddy process and reachable issuer")

if __name__=="__main__":
    try:
        run(*sys.argv[1:])
    except Exception as e:
        # Never dump a redirect, request, credential or server log.
        print("STOP",type(e).__name__,str(e) if type(e) is RuntimeError else "", "line", e.__traceback__.tb_next.tb_lineno)
        sys.exit(1)
