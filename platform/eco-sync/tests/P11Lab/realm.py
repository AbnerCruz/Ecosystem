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
realm["clients"].extend(public)
out.write_text(json.dumps(realm))
