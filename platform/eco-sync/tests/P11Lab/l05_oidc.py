"""Integration against an ephemeral local Keycloak, never a production IdP."""
import base64
import hashlib
import html.parser
import http.cookiejar
import json
import pathlib
import secrets
import subprocess
import tempfile
import time
import urllib.error
import urllib.parse
import urllib.request

BASE = "http://127.0.0.1:17610/realms/eco-lab"
USER = "synthetic-eco"
PASSWORD = "eco-lab-synthetic-only-27"


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


class Forms(html.parser.HTMLParser):
    action = None

    def handle_starttag(self, tag, attrs):
        attrs = dict(attrs)
        if tag == "form" and attrs.get("id") == "kc-form-login":
            self.action = attrs.get("action")


jar = http.cookiejar.CookieJar(http.cookiejar.DefaultCookiePolicy(secure_protocols=("https", "wss", "http")))  # host guarded below; dev-loopback only
client = urllib.request.build_opener(
    urllib.request.ProxyHandler({}), urllib.request.HTTPCookieProcessor(jar), NoRedirect())


def req(url, data=None):
    if not url.startswith("http://127.0.0.1:17610/"):
        raise ValueError("lab endpoint must stay on loopback")
    payload = urllib.parse.urlencode(data).encode() if data is not None else None
    try:
        with client.open(url, data=payload, timeout=15) as response:
            return response.status, response.headers, response.read()
    except urllib.error.HTTPError as e:
        return e.code, e.headers, e.read()


def base64url(data):
    return base64.urlsafe_b64encode(data).decode().rstrip("=")


def decode(data):
    return base64.urlsafe_b64decode(data + "=" * (-len(data) % 4))


def begin(config, client_id, port, *, pkce=True):
    verifier, state, nonce = (secrets.token_urlsafe(45) for _ in range(3))
    redirect = f"http://127.0.0.1:{port}/callback"
    query = dict(client_id=client_id, redirect_uri=redirect, scope="openid",
                 response_type="code", state=state, nonce=nonce)
    if pkce:
        query.update(code_challenge=base64url(hashlib.sha256(verifier.encode()).digest()),
                     code_challenge_method="S256")
    result = req(config["authorization_endpoint"] + "?" + urllib.parse.urlencode(query))
    return verifier, state, nonce, redirect, result


def code_from(result, redirect, state):
    status, headers, _ = result
    assert status in (302, 303), f"callback status {status}"
    location = headers["Location"]
    assert location.startswith(redirect + "?")
    values = urllib.parse.parse_qs(urllib.parse.urlsplit(location).query)
    assert values.get("state") == [state] and len(values.get("code", [])) == 1
    return values["code"][0]


def exchange(config, client_id, redirect, code, verifier):
    return req(config["token_endpoint"], dict(client_id=client_id, redirect_uri=redirect,
               grant_type="authorization_code", code=code, code_verifier=verifier))


def verify(token, jwks, issuer, audience):
    header64, payload64, sig64 = token.split(".")
    header = json.loads(decode(header64))
    claims = json.loads(decode(payload64))
    assert header["alg"] == "RS256"
    key = next(item for item in jwks if item["kid"] == header["kid"])
    with tempfile.TemporaryDirectory() as d:
        root = pathlib.Path(d)
        (root / "sig").write_bytes(decode(sig64))
        (root / "data").write_bytes((header64 + "." + payload64).encode())
        public = subprocess.run(["openssl", "x509", "-inform", "DER", "-pubkey", "-noout"],
            input=base64.b64decode(key["x5c"][0]), check=True, capture_output=True).stdout
        (root / "pub").write_bytes(public)
        subprocess.run(["openssl", "dgst", "-sha256", "-verify", str(root / "pub"),
            "-signature", str(root / "sig"), str(root / "data")], check=True, capture_output=True)
    audiences = claims.get("aud", [])
    if isinstance(audiences, str):
        audiences = [audiences]
    if claims["iss"] != issuer or claims["exp"] <= time.time() or audience not in audiences:
        raise ValueError("claims not valid for this API")
    return claims


def main():
    st, _, data = req(BASE + "/.well-known/openid-configuration")
    assert st == 200
    config = json.loads(data)
    assert config["issuer"] == BASE
    _, _, raw = req(config["jwks_uri"])
    jwks = json.loads(raw)["keys"]
    start = time.monotonic()
    _, _, _, _, missing = begin(config, "hub-lab", 17611, pkce=False)
    if missing[0] in (302, 303):
        location = missing[1]["Location"]
        assert location.startswith("http://127.0.0.1:17611/callback?")
        error = urllib.parse.parse_qs(urllib.parse.urlsplit(location).query)
        assert error.get("error") == ["invalid_request"]
        assert "code_challenge" in error.get("error_description", [""])[0]
        assert "code" not in error
    else:
        assert missing[0] == 400 and b"code_challenge" in missing[2]
    print("PASS client rejects missing PKCE")
    verifier, state, nonce, redirect, result = begin(config, "hub-lab", 17611)
    assert result[0] == 200
    form = Forms()
    form.feed(result[2].decode())
    assert form.action is not None
    result = req(form.action, {"username": USER, "password": PASSWORD, "credentialId": ""})
    code = code_from(result, redirect, state)
    st, _, raw = exchange(config, "hub-lab", redirect, code, verifier)
    assert st == 200
    a = json.loads(raw)
    a_claims = verify(a["access_token"], jwks, BASE, "api-hub-lab")
    assert verify(a["id_token"], jwks, BASE, "hub-lab")["nonce"] == nonce
    assert exchange(config, "hub-lab", redirect, code, verifier)[0] == 400
    print("PASS login, signed token, state/nonce, one-time code")
    verifier, state, _, redirect, result = begin(config, "numa-lab", 17612)
    code = code_from(result, redirect, state)
    st, _, raw = exchange(config, "numa-lab", redirect, code, verifier)
    assert st == 200
    b = json.loads(raw)
    assert verify(b["access_token"], jwks, BASE, "api-numa-lab")["sub"] == a_claims["sub"]
    try:
        verify(a["access_token"], jwks, BASE, "api-numa-lab")
        raise AssertionError("wrong audience accepted")
    except ValueError:
        pass
    print("PASS second client reused browser session; API rejects other audience")
    verifier, state, _, redirect, result = begin(config, "numa-lab", 17612)
    code = code_from(result, redirect, state)
    st, _, raw = exchange(config, "numa-lab", redirect, code, secrets.token_urlsafe(45))
    assert st == 400 and json.loads(raw)["error"] == "invalid_grant"
    print("PASS wrong PKCE verifier denied")
    print(f"Elapsed {time.monotonic() - start:.3f}s (one local run, not SLO)")


if __name__ == "__main__":
    main()
