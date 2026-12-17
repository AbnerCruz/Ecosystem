import json
import sys
from pathlib import Path
import l14_oidc_revocation as l14

out = Path(sys.argv[1])
l14.realm(out)
realm = json.loads(out.read_text())
public = json.loads(Path("l05-realm.json").read_text())["clients"]
# Separate callback for the confidential revocation probe.
realm["clients"][0]["redirectUris"] = ["http://127.0.0.1:17613/callback"]
for client in public:
    if client["clientId"] == "hub-lab" and "--hub-android" in sys.argv[2:]:
        client["redirectUris"].append("io.ecosystem.hub.lab://auth/callback")
    client.setdefault("attributes", {})["access.token.header.type.rfc9068"] = "true"
    client.setdefault("protocolMappers", []).append({
        "name": "lab-client-id",
        "protocol": "openid-connect",
        "protocolMapper": "oidc-hardcoded-claim-mapper",
        "config": {"claim.name": "client_id", "claim.value": client["clientId"],
                   "jsonType.label": "String", "access.token.claim": "true",
                   "id.token.claim": "false", "userinfo.token.claim": "false"}
    })
realm["clients"].extend(public)
out.write_text(json.dumps(realm))
