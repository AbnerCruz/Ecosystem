"""One disposable browser session. Only exchange the authorization redirect via pipes."""
import sys
import l05_oidc as o
from urllib.parse import urlsplit, parse_qs

url = sys.stdin.readline().strip()
query = parse_qs(urlsplit(url).query)
assert url.startswith(o.BASE + "/protocol/openid-connect/auth?")
assert query["code_challenge_method"] == ["S256"]
assert query["client_id"] == ["sync-lab"]
assert query["redirect_uri"] == ["http://127.0.0.1:17614/callback"]
page = o.req(url)
assert page[0] == 200
form = o.Forms()
form.feed(page[2].decode())
assert form.action
user = {"A": o.USER, "B": "synthetic-second"}[sys.argv[1]]
response = o.req(form.action, {"username": user, "password": o.PASSWORD, "credentialId": ""})
o.code_from(response, query["redirect_uri"][0], query["state"][0])
print(response[1]["Location"])
