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

# First enrollment only. Preserve each already published Android App Link.
EXISTING = {
    "io.ecosystem.hub.pilot": "3b14d6d48e930f5e434908693a764c027607500e9679c7a610cba6eff81a4b6e",
    "com.abicruz.numa": "043ecc64a4b8a71f60dab70392c8f49c236dc6a2f2111e0d26afc221e1c94a2e",
}
ORIGINAL = "6e40c318e2079b0405097e3e6a1008eee98e9afff2d628533c2edb12eebc6cd0"
OFF = (b"    internal const bool LinkEnabled = false;\n"
       b"    private static Installation? Reviewed => null;\n")


def link(package, fingerprint):
    return dict(relation=["delegate_permission/common.handle_all_urls"],
                target=dict(namespace="android_app", package_name=package,
                            sha256_cert_fingerprints=[bytes.fromhex(fingerprint).hex(":").upper()]))


def fields(installation):
    require(type(installation) is dict and set(installation) == {"Package","Instance","CertificateSha256"}
            and installation["Package"] == identity["PACKAGE"], "installation")
    instance, pin = installation["Instance"], installation["CertificateSha256"]
    require(type(instance) is str and re.fullmatch("ins_[0-9a-f]{20}", instance)
            and instance != "ins_"+"0"*20, "instance")
    require(type(pin) is str and re.fullmatch("[0-9A-F]{64}", pin) and pin != "0"*64
            and pin.lower() not in EXISTING.values(), "signer")
    return instance, pin


def propose(data):
    """Inputs are public projections. The operator must verify ownership and recovery separately."""
    require(type(data) is dict and set(data) == {"installation","assetlinks"}, "inputs")
    installation = data["installation"]
    instance, pin = fields(installation)
    previous = data["assetlinks"]
    require(type(previous) is list and len(previous) == len(EXISTING)
            and all(previous.count(link(k, v)) == 1 for k,v in EXISTING.items()), "existing App Links")
    client = runpy.run_path(str(APP/"deploy/messages/mai_client.py"))["proposal"]()
    messages = dict(Origin=identity["ORIGIN"], Issuer=identity["ISSUER"], Client=identity["CLIENT"],
                    Audience=identity["AUDIENCE"], Instance=instance)
    doc = dict(installation=installation.copy(), client=client, messages=messages,
               assetlinks=previous + [link(identity["PACKAGE"], pin)])
    identity["check"](doc)
    return doc


def _block(installation):
    instance, pin = fields(installation)
    # These three fields are constrained to a fixed ASCII alphabet. No optional services.
    return (b"#if MAI_ACCOUNT_EDITION\n"
            b"    internal const bool LinkEnabled = true;\n"
            b"    private static Installation? Reviewed => new Installation(\n"
            + f'        "{identity["PACKAGE"]}", "{pin}", "{instance}");\n'.encode("ascii")
            + b"#else\n" + OFF + b"#endif\n")


def matches(native, installation):
    block = _block(installation)
    return type(native) is bytes and native.count(block) == 1 and sha256(native.replace(block, OFF)).hexdigest() == ORIGINAL


def source(before, profile):
    """Only render the exact reviewed source delta. Never patch the checkout or alter a build."""
    require(sha256(before).hexdigest() == ORIGINAL and before.count(OFF) == 1, "review current native source")
    identity["check"](profile)
    installation = profile["installation"]
    require(profile == propose(dict(installation=installation, assetlinks=profile["assetlinks"][:-1])),
            "wrong proposed profile")
    candidate = before.replace(OFF, _block(installation))
    require(matches(candidate, installation), "review candidate")
    return candidate


def main(args):
    require(args in (["profile"], ["source"]), "expected profile or source")
    raw = sys.stdin.buffer.read(262145)
    require(0 < len(raw) <= 262144, "input size")
    doc = json.loads(raw.decode("utf8"), object_pairs_hook=identity["unique"])
    if args == ["profile"]:
        print(json.dumps(propose(doc), sort_keys=True, indent=2, allow_nan=False))
    else:
        sys.stdout.buffer.write(source((APP/"src/Mai.Android/DeviceAccount.cs").read_bytes(), doc))


if __name__ == "__main__":
    try:
        main(sys.argv[1:])
    except (ValueError, TypeError, KeyError, AttributeError, OSError, RecursionError):
        sys.exit("Invalid Mai proposal or native source. Review the public inputs.")
