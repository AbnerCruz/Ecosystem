"""First Account catalog review with independent read-only callbacks. No activation."""
from dataclasses import dataclass
from hashlib import sha256
import json
import re


PRODUCT = "institution"
PACKAGE = "com.abicruz.mai"
PREFIX = "institution-account-v"
REPO = "AbnerCruz/Ecosystem"
ROOT = "apps/institution/src/Mai.Android/"


@dataclass(frozen=True)
class Approval:
    """From the protected reviewer only. Never obtain this from a catalog, build or release."""
    source: str
    version: str
    code: int
    signer_sha256: str
    signed_sha256: str
    signed_size: int
    decision: str
    option: str
    workflow: str


def require(condition, message):
    if not condition:
        raise ValueError(message)


def unique(items):
    require(len(items) == len(dict(items)), "duplicate field")
    return dict(items)


def canonical(value):
    return json.dumps(value, sort_keys=True, ensure_ascii=False, allow_nan=False,
                      separators=(",", ":")).encode()


def compare(before, after, *, version, code, source, origin, decisions=None, observe=None, inspect=None, review=None):
    """Compare the three proposed documents and the first observation on the VPS.

    The trusted caller provides the live approval, decisions and pinned manifest
    origin. observe must perform strict HTTPS GETs of the requested byte count,
    rejecting redirects, compression and caching. inspect must independently check
    the signed APK, package, version, code and signer. Never load callbacks from
    the candidate. Returns only a comparison digest, never a publication grant.
    """
    require(all(callable(f) for f in (review, decisions, observe, inspect)), "inactive")
    require(origin == "https://abicruz.com.br/abi/", "wrong origin")
    a = review()
    require(type(a) is Approval and re.fullmatch(r"DEC-[0-9]{4}", a.decision)
            and a.workflow == "institution-account-unsigned.yml", "missing reviewed channel")
    require(re.fullmatch(r"[0-9a-f]{40}", a.source) and a.source != "0"*40 and source == a.source
            and all(re.fullmatch(r"[0-9a-f]{64}", x) and x != "0"*64
                    for x in (a.signer_sha256, a.signed_sha256)), "wrong source or pin")
    require(re.fullmatch(r"(0|[1-9][0-9]{0,8})(\.(0|[1-9][0-9]{0,8})){2}", a.version)
            and version == a.version and type(a.code) is int and 0 < a.code <= 2100000000
            and code == str(a.code) and type(a.signed_size) is int and 0 < a.signed_size <= 128*1024*1024,
            "version files or size differ")
    fields = [PRODUCT, PACKAGE, REPO, PREFIX, a.signer_sha256.upper(), a.decision,
              ROOT+"MaiAccount.props", "private"]
    binding = sha256(canonical(fields)).hexdigest().upper()
    require(a.option == "A — Aprovar "+", ".join(fields[:4])+", certificado "+fields[4]
            +" (chave privada); configuração SHA-256 "+binding, "wrong approval option")

    def live():
        rows = [row for row in decisions() if row["id"] == a.decision]
        require(len(rows) == 1 and rows[0].get("status") == "decided"
                and rows[0].get("record") == f"docs/governance/responses/{a.decision}.md"
                and type(rows[0].get("decision")) is str and rows[0]["decision"].startswith(
                    "Alternativa A — "+a.option+" (escolhida pelo proprietário pelo portal; Issue "),
                "missing reviewed decision")
        return canonical(rows[0])

    decision = live()
    catalog = canonical(dict(product=PRODUCT, package=PACKAGE, certificate=a.signer_sha256, code=a.code,
                             version=a.version, size=a.signed_size, sha256=a.signed_sha256, generation=1))
    enrollment = sha256(catalog).hexdigest()

    profile, releases, pins = (json.loads(x, object_pairs_hook=unique) for x in before)
    proposal = [json.loads(x, object_pairs_hook=unique) for x in after]
    require(profile["status"] == "current" and profile["id"] == "current-distribution"
            and not any(x["component"] == PRODUCT for x in profile["entries"])
            and PRODUCT not in releases["products"], "not a first addition")
    for row in pins:
        require(row["ProductId"] != PRODUCT and row["PackageId"] != PACKAGE
                and row["TagPrefix"] != PREFIX and row["ApprovalDecision"] != a.decision
                and row["CertificateSha256"].replace(":", "").lower() != a.signer_sha256,
                "identity already in use")
    for product in releases["products"].values():
        other = product["tagPrefix"]
        require(not other.startswith(PREFIX) and not PREFIX.startswith(other), "namespace collision")
    # Build the exact expected addition only in memory. Preserve every unrelated field.
    channel = dict(id="institution-abi-android", kind="abi-android-https", role="primary",
                   locationFrom="ecosystem.abiAndroidOrigin", artifacts=["android-apk"],
                   updateMechanism="abi-catalog", enrollmentSha256=enrollment)
    profile["entries"].append(dict(component=PRODUCT, availability="bundled", visibility="public",
                                   distribution="first-party", commercialModel="undecided",
                                   channels=[channel]))
    if a.decision not in profile["decisions"]:
        profile["decisions"].append(a.decision)
    releases["products"][PRODUCT] = dict(publication="manual", tagPrefix=PREFIX, format="text",
                                         versionFile=ROOT+"ACCOUNT_VERSION", versionCodeFile=ROOT+"ACCOUNT_CODE",
                                         workflow=a.workflow, minimumAssets=1)
    pins.append(dict(ProductId=PRODUCT, PackageId=PACKAGE, Repository=REPO, TagPrefix=PREFIX,
                     CertificateSha256=a.signer_sha256.upper(), ApprovalDecision=a.decision,
                     ApprovalOption=a.option, IdentitySource=ROOT+"MaiAccount.props", PublicDevelopmentKey=False))
    require(canonical(proposal) == canonical([profile, releases, pins]), "not the additive reviewed change")
    base = origin+PRODUCT+"/current/"

    def read(name, size):
        require(review() == a and live() == decision, "review changed")
        data = observe(base+name, size)
        require(type(data) is bytes and len(data) == size, "unexpected size")
        return data

    require(read("catalog.json", len(catalog)) == catalog, "wrong first generation")
    apk = read(a.signed_sha256+".apk", a.signed_size)
    require(sha256(apk).hexdigest() == a.signed_sha256 and inspect(apk, a) is True, "wrong APK")
    require(read("catalog.json", len(catalog)) == catalog, "catalog changed")
    require(review() == a and live() == decision, "review changed")
    return sha256(canonical([proposal, source, enrollment, sha256(decision).hexdigest()])).hexdigest()
