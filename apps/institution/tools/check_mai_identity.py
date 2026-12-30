"""Offline consistency check for a disabled Mai proposal. No enrollment or authorization."""
import json
from pathlib import Path
import re
import runpy
import sys

APP = Path(__file__).resolve().parents[1]
ORIGIN = "https://conta.abicruz.com.br/"
ISSUER = ORIGIN + "realms/eco"
CLIENT = "eco-mai-mensagens"
AUDIENCE = "abi-mensagens-mai-v1"
REDIRECT = ORIGIN + "mai/account/callback"
PACKAGE = "com.abicruz.mai"


def require(ok, field):
    if not ok:
        raise ValueError(field)


def unique(pairs):
    require(len(pairs) == len(dict(pairs)), "duplicate field")
    return dict(pairs)


def mappers(rows):
    # Display names are not authority. Compare the complete proposed mapper semantics.
    require(len(rows) == 2 and all(set(row) == {"name", "protocol", "protocolMapper", "config"}
                                   for row in rows), "expected two protocol mappers")
    return unique([(row["protocolMapper"], (row["protocol"], row["config"])) for row in rows])


def check(doc):
    require(set(doc) == {"installation", "messages", "client", "assetlinks"}, "public projection")
    app = doc["installation"]
    require(set(app) == {"Package", "Instance", "CertificateSha256"} and app["Package"] == PACKAGE
            and re.fullmatch(r"ins_[0-9a-f]{20}", app["Instance"]), "installation")
    pin = app["CertificateSha256"]
    require(re.fullmatch("[0-9A-F]{64}", pin) and pin != "0" * 64, "certificate pin")
    require(doc["messages"] == dict(Origin=ORIGIN, Instance=app["Instance"], Issuer=ISSUER,
                                     Client=CLIENT, Audience=AUDIENCE), "Messages registration")

    # Same pure builder as deploy/messages/client.py. Never invoke its administration code.
    builder = APP.parents[1] / "platform/eco-sync/tools/provision-numa-client.py"
    expected = runpy.run_path(str(builder))["representation"](CLIENT, AUDIENCE, REDIRECT)
    expected["attributes"]["access.token.lifespan"] = "300"
    actual = doc["client"].copy()
    require(mappers(actual.pop("protocolMappers")) == mappers(expected.pop("protocolMappers")),
            "client claims")
    require(json.dumps(actual, sort_keys=True) == json.dumps(expected, sort_keys=True),
            "disabled PKCE client")

    linked = [row for row in doc["assetlinks"] if row["target"].get("package_name") == PACKAGE]
    fingerprint = ":".join(re.findall("..", pin))
    require(len(linked) == 1 and linked[0]["relation"] == ["delegate_permission/common.handle_all_urls"]
            and linked[0]["target"] == dict(namespace="android_app", package_name=PACKAGE,
                    sha256_cert_fingerprints=[fingerprint]), "Mai App Link")


if __name__ == "__main__":
    try:
        check(json.load(sys.stdin, object_pairs_hook=unique))
    except (KeyError, AttributeError, ValueError, TypeError, OSError):
        sys.exit("Incompatible or incomplete public Mai proposal")
    print("Compatible disabled proposal only. No authorization or activation.")
