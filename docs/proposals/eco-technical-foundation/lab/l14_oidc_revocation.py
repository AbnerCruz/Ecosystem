"""L14: synthetic Keycloak session and authorization test; loopback lab only."""
import json
import sys
import time
from pathlib import Path
from urllib.parse import urlencode

import l05_oidc as o

CLIENT = "l14-web-lab"
AUDIENCE = "api-hub-lab"
AUTH = {"client_id": CLIENT, "client_secret": "synthetic-l14-client-not-production"}


def realm(output):
    base = json.loads(Path(__file__).with_name("l05-realm.json").read_text())
    client = base["clients"][0]
    client.update(clientId=CLIENT, publicClient=False, secret=AUTH["client_secret"],
                  clientAuthenticatorType="client-secret")
    client["protocolMappers"].append({
        "name": "audience-l14-introspection", "protocol": "openid-connect",
        "protocolMapper": "oidc-audience-mapper",
        "config": {"included.custom.audience": CLIENT, "access.token.claim": "true"},
    })
    base.update(clients=[client], accessTokenLifespan=15)
    Path(output).write_text(json.dumps(base, indent=2) + "\n")


def api(config, endpoint, **fields):
    status, _, body = o.req(config[endpoint], {**AUTH, **fields})
    return status, json.loads(body) if body else {}


def login(config):
    o.jar.clear()
    verifier, state, nonce, redirect, result = o.begin(config, CLIENT, 17611)
    assert result[0] == 200
    form = o.Forms()
    form.feed(result[2].decode())
    code = o.code_from(o.req(form.action, {"username": o.USER, "password": o.PASSWORD,
                                         "credentialId": ""}), redirect, state)
    status, tokens = api(config, "token_endpoint", grant_type="authorization_code",
                         code=code, redirect_uri=redirect, code_verifier=verifier)
    assert status == 200
    assert json.loads(o.decode(tokens["id_token"].split(".")[1]))["nonce"] == nonce
    return tokens


def active(config, token):
    status, data = api(config, "introspection_endpoint", token=token)
    assert status == 200 and isinstance(data["active"], bool)
    return data["active"]


def refresh(config, token):
    return api(config, "token_endpoint", grant_type="refresh_token", refresh_token=token)


def main():
    status, _, body = o.req(o.BASE + "/.well-known/openid-configuration")
    assert status == 200
    config = json.loads(body)
    assert config["issuer"] == o.BASE
    status, _, body = o.req(config["jwks_uri"])
    assert status == 200
    jwks = json.loads(body)["keys"]
    for method in ("logout", "refresh-revoke"):
        tokens = login(config)
        at, rt = tokens["access_token"], tokens["refresh_token"]
        claims = o.verify(at, jwks, o.BASE, AUDIENCE)
        assert active(config, at)
        assert refresh(config, rt)[0] == 200
        _, _, _, _, session = o.begin(config, CLIENT, 17611)
        assert session[0] in (302, 303)
        if method == "logout":
            # ID-token hint confirms the current disposable browser session.
            status, _, _ = o.req(config["end_session_endpoint"] + "?" +
                                 urlencode({"id_token_hint": tokens["id_token"]}))
            assert status in (200, 204), status
            _, _, _, _, next_login = o.begin(config, CLIENT, 17611)
            page = o.Forms()
            page.feed(next_login[2].decode())
            assert next_login[0] == 200 and page.action is not None
        else:
            status, _ = api(config, "revocation_endpoint", token=rt,
                            token_type_hint="refresh_token")
            assert status == 200
        denied, detail = refresh(config, rt)
        assert denied == 400 and detail["error"] == "invalid_grant", (method, denied)
        introspected = active(config, at)
        assert claims["exp"] - time.time() >= 4, "probe must occur before expiration"
        assert o.verify(at, jwks, o.BASE, AUDIENCE)["sub"] == claims["sub"]
        print(f"PASS {method}: refresh denied; online active={str(introspected).lower()}; "
              "offline bearer still accepted before exp", flush=True)
        if method == "refresh-revoke":
            time.sleep(max(0, claims["exp"] - time.time() + .25))
            try:
                o.verify(at, jwks, o.BASE, AUDIENCE)
            except ValueError:
                print("PASS same signed bearer denied locally after exp", flush=True)
            else:
                raise AssertionError("expired bearer accepted locally")


if __name__ == "__main__":
    if len(sys.argv) == 3 and sys.argv[1] == "--realm":
        realm(sys.argv[2])
    else:
        main()
