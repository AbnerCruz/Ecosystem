"""Offline, additive-only review of the first Account catalog change. No I/O or activation."""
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


def compare(before, after, *, version, code, tag_commit, release, downloaded_sha256, review=None):
    """Each input triple contains raw current.profile, automatic-releases and Android trust JSON.
    review must independently verify approval of the exact Hub configuration, the manual-only
    lifecycle, live authority and final byte acceptance. Returns a comparison hash, never a grant.
    """
    require(callable(review), "inactive")
    a = review()
    require(type(a) is Approval and re.fullmatch(r"DEC-[0-9]{4}", a.decision)
            and a.option and re.fullmatch(r"institution-account-[a-z0-9-]+\.ya?ml", a.workflow),
            "missing reviewed channel")
    require(re.fullmatch(r"[0-9a-f]{40}", a.source) and a.source != "0"*40 and tag_commit == a.source
            and all(re.fullmatch(r"[0-9a-f]{64}", x) and x != "0"*64
                    for x in (a.signer_sha256, a.signed_sha256)), "wrong source or pin")
    require(re.fullmatch(r"(0|[1-9][0-9]*)(\.(0|[1-9][0-9]*)){2}", a.version)
            and version == a.version and type(a.code) is int and 0 < a.code <= 2100000000
            and code == str(a.code), "version files differ")
    tag = PREFIX + version
    require(release["tag_name"] == tag and release["draft"] is False and release["prerelease"] is False,
            "not the stable release")
    apks = [x for x in release["assets"] if x["name"].lower().endswith(".apk")]
    require(len(apks) == 1, "expected one APK")
    apk, = apks
    require(re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9._-]*\.apk", apk["name"]) and
            apk["browser_download_url"] == f"https://github.com/{REPO}/releases/download/{tag}/" + apk["name"]
            and apk["state"] == "uploaded" and type(a.signed_size) is type(apk["size"]) is int
            and apk["size"] == a.signed_size > 0 and apk["digest"] == "sha256:" + a.signed_sha256
            and downloaded_sha256 == a.signed_sha256, "published bytes differ")

    profile, releases, pins = (json.loads(x, object_pairs_hook=unique) for x in before)
    proposal = [json.loads(x, object_pairs_hook=unique) for x in after]
    require(profile["status"] == "current" and profile["id"] == "current-distribution"
            and not any(x["component"] == PRODUCT for x in profile["entries"])
            and PRODUCT not in releases["products"], "not a first addition")
    for row in pins:
        require(row["ProductId"] != PRODUCT and row["PackageId"] != PACKAGE
                and row["CertificateSha256"].replace(":", "").lower() != a.signer_sha256,
                "identity already in use")
    for product in releases["products"].values():
        other = product["tagPrefix"]
        require(not other.startswith(PREFIX) and not PREFIX.startswith(other), "namespace collision")
    # Build the exact expected addition only in memory. Preserve every unrelated field.
    channel = dict(id="institution-account-release", kind="github-release", role="primary",
                   locationFrom="ecosystem.repository", artifacts=["android-apk"], updateMechanism="none")
    profile["entries"].append(dict(component=PRODUCT, availability="bundled", visibility="public",
                                   distribution="external-channel", commercialModel="undecided",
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
    require(review() == a, "review changed")
    return sha256(canonical([proposal, tag_commit, tag, a.code, a.signed_sha256, a.signed_size])).hexdigest()
