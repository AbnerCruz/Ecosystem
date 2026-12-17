"""Pass disposable Keycloak tokens directly to two in-process consumers."""
import json
import os
import subprocess
import l05_oidc as o

if not __debug__:
    raise RuntimeError("Python assertions required")


def get(url):
    status, _, raw = o.req(url)
    assert status == 200
    return json.loads(raw)


config = get(o.BASE + "/.well-known/openid-configuration")
assert config["issuer"] == o.BASE
keys = get(config["jwks_uri"])
tokens = []
subjects = set()
clients = [("hub-lab", 17611), ("numa-lab", 17612)]
if os.getenv("P12_SYNC_LAB") == "1":
    clients.append(("sync-lab", 17614))
for client, port in clients:
    verifier, state, nonce, redirect, result = o.begin(config, client, port)
    if not tokens:
        assert result[0] == 200
        form = o.Forms()
        form.feed(result[2].decode())
        result = o.req(form.action, {"username": o.USER, "password": o.PASSWORD, "credentialId": ""})
    code = o.code_from(result, redirect, state)
    status, _, raw = o.exchange(config, client, redirect, code, verifier)
    assert status == 200
    pair = json.loads(raw)
    identity = o.verify(pair["id_token"], keys["keys"], o.BASE, client)
    access = o.verify(pair["access_token"], keys["keys"], o.BASE, "eco-sync" if client == "sync-lab" else "api-" + client)
    assert identity["nonce"] == nonce and identity["sub"] == access["sub"]
    assert access["azp"] == client and access["client_id"] == client
    assert "client_id" not in identity
    subjects.add(identity["sub"])
    tokens.append([pair["access_token"], pair["id_token"]])
    header = json.loads(o.decode(pair["access_token"].split(".")[0]))
    assert header["typ"] == "at+jwt"
    print(client, header["typ"], "client_id present", "client_id" in access, flush=True)
assert len(subjects) == 1
print("PASS S256, signed ID and access tokens, SSO, same sub", flush=True)
subprocess.run(["dotnet", "bin/Debug/net10.0/P11Lab.dll"],
               input=json.dumps([keys, *tokens]).encode(), check=True)
