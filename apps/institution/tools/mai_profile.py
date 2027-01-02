"""Print an offline proposal for review. No network, deployment, enrollment or issuance."""
from hashlib import sha256
import json
from pathlib import Path
import re
import runpy
import sys

TOOLS = Path(__file__).resolve().parent
APP = TOOLS.parent
identity = runpy.run_path(str(TOOLS / "check_mai_identity.py"))
require = identity["require"]

# First enrollment pins the domain's association set as a whole. Package names
# and certificate ownership come from the independently verified domain.
DOMAIN_LINKS = "78818400e5ecbc47a6cb220e744754d5ff070cd085d39454cc09c4f12983ef0c"
ORIGINAL = "6e40c318e2079b0405097e3e6a1008eee98e9afff2d628533c2edb12eebc6cd0"
OFF = (b"    internal const bool LinkEnabled = false;\n"
       b"    private static Installation? Reviewed => null;\n")


def link(package, fingerprint):
    return dict(relation=["delegate_permission/common.handle_all_urls"],
                target=dict(namespace="android_app", package_name=package,
                            sha256_cert_fingerprints=[bytes.fromhex(fingerprint).hex(":").upper()]))


def link_digest(rows):
    require(type(rows) is list and len(rows) == 2, "existing App Links")
    encoded = sorted(json.dumps(row, sort_keys=True, separators=(",", ":"), allow_nan=False)
                     for row in rows)
    return sha256(("[" + ",".join(encoded) + "]").encode("ascii")).hexdigest()


def preserved(previous, pin):
    require(link_digest(previous) == DOMAIN_LINKS, "existing App Links")
    require(all(pin != cert.replace(":", "").upper()
                for row in previous for cert in row["target"]["sha256_cert_fingerprints"]),
            "shared signer")


def fields(installation):
    require(type(installation) is dict and set(installation) == {"Package","Instance","CertificateSha256"}
            and installation["Package"] == identity["PACKAGE"], "installation")
    instance, pin = installation["Instance"], installation["CertificateSha256"]
    require(type(instance) is str and re.fullmatch("ins_[0-9a-f]{20}", instance)
            and instance != "ins_"+"0"*20, "instance")
    require(type(pin) is str and re.fullmatch("[0-9A-F]{64}", pin) and pin != "0"*64, "signer")
    return instance, pin


def propose(data):
    """Inputs are public projections. The operator must verify ownership and recovery separately."""
    require(type(data) is dict and set(data) == {"installation","assetlinks"}, "inputs")
    installation = data["installation"]
    instance, pin = fields(installation)
    previous = data["assetlinks"]
    preserved(previous, pin)
    client = runpy.run_path(str(APP/"deploy/messages/mai_client.py"))["proposal"]()
    messages = dict(Origin=identity["ORIGIN"], Issuer=identity["ISSUER"], Client=identity["CLIENT"],
                    Audience=identity["AUDIENCE"], Instance=instance)
    doc = dict(installation=installation.copy(), client=client, messages=messages,
               assetlinks=previous + [link(identity["PACKAGE"], pin)])
    identity["check"](doc)
    return doc


def messages_candidate(before, before_pin, account, account_pin):
    """Propose one additional pair in memory. Pins are independent SHA-256s of exact file bytes.
    The caller verifies issuer metadata, exclusive custody and recovery separately.
    The result is neither a service profile authorization nor a migration receipt.
    """
    def reviewed(raw, digest, limit):
        require(type(raw) is bytes and 0 < len(raw) <= limit and
                sha256(raw).hexdigest() == digest, "input digest or size")
        return json.loads(raw.decode("utf-8"), object_pairs_hook=identity["unique"])

    old = reviewed(before, before_pin, 32768)
    doc = reviewed(account, account_pin, 262144)
    identity["check"](doc)
    require(doc == propose(dict(installation=doc["installation"], assetlinks=doc["assetlinks"][:-1])),
            "different installation review")
    messages = doc["messages"]
    fields = {"Origin", "Instance", "Issuer", "Client", "Audience", "SyncAudience", "KeyId", "PublicKey"}
    require(type(old) is dict and set(old) == fields and all(type(v) is str and v for v in old.values()),
            "single existing registration")
    require(all(old[k] == messages[k] for k in ("Origin", "Instance", "Issuer")), "different authority")
    primary = runpy.run_path(str(APP/"deploy/messages/client.py"))["proposal"]()
    audiences = [m["config"]["included.custom.audience"] for m in primary["protocolMappers"]
                 if m["protocolMapper"] == "oidc-audience-mapper"]
    require(primary["enabled"] is False and old["Client"] == primary["clientId"]
            and audiences == [old["Audience"]], "unexpected first client")
    require(re.fullmatch(r"-----BEGIN PUBLIC KEY-----\r?\n[A-Za-z0-9+/=\r\n]+\r?\n-----END PUBLIC KEY-----(?:\r?\n)?",
                         old["PublicKey"]), "issuer metadata")
    extra = dict(Client=messages["Client"], Audience=messages["Audience"])
    ids = [old["Client"], old["Audience"], old["SyncAudience"], *extra.values()]
    require(len(set(ids)) == len(ids) and all(re.fullmatch(r"[A-Za-z0-9_.:-]{1,256}", v) for v in ids),
            "distinct client names and audiences")
    result = json.dumps(dict(old, AdditionalPairs=[extra]), sort_keys=True, separators=(",", ":")).encode()
    require(len(result) <= 32768, "profile size")
    return result


def _block(installation, *, mai_replies=False):
    instance, pin = fields(installation)
    # Only the reviewed Android source can select the optional text reply action.
    require(type(mai_replies) is bool, "reply selection")
    option = ", MaiReplies: true" if mai_replies else ""
    return (b"#if MAI_ACCOUNT_EDITION\n"
            b"    internal const bool LinkEnabled = true;\n"
            b"    private static Installation? Reviewed => new Installation(\n"
            + f'        "{identity["PACKAGE"]}", "{pin}", "{instance}"{option});\n'.encode("ascii")
            + b"#else\n" + OFF + b"#endif\n")


def matches(native, profile, *, mai_replies=False):
    identity["check"](profile)
    installation = profile["installation"]
    _, pin = fields(installation)
    preserved(profile["assetlinks"][:-1], pin)
    block = _block(installation, mai_replies=mai_replies)
    return type(native) is bytes and native.count(block) == 1 and sha256(native.replace(block, OFF)).hexdigest() == ORIGINAL


def source(before, profile, *, mai_replies=False):
    """Only render the exact reviewed source delta. Never patch the checkout or alter a build."""
    require(sha256(before).hexdigest() == ORIGINAL and before.count(OFF) == 1, "review current native source")
    identity["check"](profile)
    installation = profile["installation"]
    require(profile == propose(dict(installation=installation, assetlinks=profile["assetlinks"][:-1])),
            "wrong proposed profile")
    candidate = before.replace(OFF, _block(installation, mai_replies=mai_replies))
    require(matches(candidate, profile, mai_replies=mai_replies), "review candidate")
    return candidate


def main(args):
    replies = args == ["source", "--mai-replies"]
    require(replies or args in (["profile"], ["source"]), "expected profile or source [--mai-replies]")
    raw = sys.stdin.buffer.read(262145)
    require(0 < len(raw) <= 262144, "input size")
    doc = json.loads(raw.decode("utf8"), object_pairs_hook=identity["unique"])
    if args == ["profile"]:
        print(json.dumps(propose(doc), sort_keys=True, indent=2, allow_nan=False))
    else:
        sys.stdout.buffer.write(source((APP/"src/Mai.Android/DeviceAccount.cs").read_bytes(), doc,
                                       mai_replies=replies))


if __name__ == "__main__":
    try:
        main(sys.argv[1:])
    except (ValueError, TypeError, KeyError, AttributeError, OSError, RecursionError):
        sys.exit("Invalid Mai proposal or native source. Review the public inputs.")
