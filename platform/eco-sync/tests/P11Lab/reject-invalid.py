"""Single negative login assertion for the disposable synthetic realm only."""
import json
import l05_oidc as o

status, _, body = o.req(o.BASE + "/.well-known/openid-configuration")
assert status == 200
config = json.loads(body)
assert config["issuer"] == o.BASE
*_, page = o.begin(config, "hub-lab", 17611)
assert page[0] == 200
form = o.Forms()
form.feed(page[2].decode())
assert form.action
status, headers, body = o.req(form.action, {"username": o.USER, "password": "invalid-lab-only",
                                          "credentialId": ""})
assert status in (200, 401) and not headers.get("Location")
retry = o.Forms()
retry.feed(body.decode())
assert retry.action and b"input-error" in body
