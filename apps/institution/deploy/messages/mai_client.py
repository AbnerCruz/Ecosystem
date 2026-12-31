"""Print only the disabled public Mai PKCE client. No realm access, profile or enrollment."""
import hashlib
import json
from pathlib import Path
import runpy
import sys

APP = Path(__file__).resolve().parents[2]
# Regression pin for the complete public proposal, including mapper labels.
# A change to the shared builder must be reviewed before emitting different JSON.
EXPECTED = "e9ba0c0033ab115e6934e17f78b85ae3283067b43a21003e21c84f122f1b8ad7"


def validate(client):
    raw = json.dumps(client, sort_keys=True, separators=(",", ":"), allow_nan=False).encode()
    if client.get("enabled") is not False or hashlib.sha256(raw).hexdigest() != EXPECTED:
        raise ValueError("Unexpected Mai client definition")


def proposal():
    identity = runpy.run_path(str(APP / "tools/check_mai_identity.py"))
    source = APP.parents[1] / "platform/eco-sync/tools/provision-numa-client.py"
    build = runpy.run_path(str(source))["representation"]
    client = build(identity["CLIENT"], identity["AUDIENCE"], identity["REDIRECT"])
    client["attributes"]["access.token.lifespan"] = "300"
    labels = {"oidc-hardcoded-claim-mapper": "mai-client-id", "oidc-audience-mapper": "mai-mensagens-audience"}
    for mapper in client["protocolMappers"]:
        mapper["name"] = labels[mapper["protocolMapper"]]
    validate(client)
    return client


if __name__ == "__main__":
    if len(sys.argv) != 1:
        sys.exit("Usage: python3 -ISB mai_client.py")
    print(json.dumps(proposal(), indent=2))
