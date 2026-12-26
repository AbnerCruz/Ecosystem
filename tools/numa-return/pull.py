"""Only public API reads for the current repository. Never follow a credentialed redirect."""
import json
import re
import urllib.request
API = "https://api.github.com"
SOURCE_REPO = "AbnerCruz/Ecosystem"
SOURCE_ID = 1398477796
LIMIT = 128 * 1024 * 1024
HEX = re.compile(r"[0-9a-f]{64}")


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        return None
CLIENT = urllib.request.build_opener(NoRedirect())


def api(path, bearer):
    if not path.startswith("/") or path.startswith("//"):
        raise ValueError("invalid API path")
    req = urllib.request.Request(API + path, headers={
        "Authorization": "Bearer " + bearer,
        "Accept": "application/vnd.github+json", "User-Agent": "EcoDeploySigning",
        "X-GitHub-Api-Version": "2022-11-28", "Content-Type": "application/json"})
    with CLIENT.open(req, timeout=30) as response:
        raw = response.read(4 * 1024 * 1024 + 1)
    if len(raw) > 4 * 1024 * 1024:
        raise ValueError("API response too large")
    return json.loads(raw)
