"""Reconcile only a previously reviewed publication. Identity and signed bytes are immutable."""
from pathlib import Path
import json
import re
import time
import urllib.parse
import urllib.request
import zipfile
import authorization
import numa
import numa as n
from numa import require,sign


def publication(code, policy, evidence, receipt, previous, access):
    # Public decision contains only hashes; never ship the private review document in Ecosystem.
    n.require(type(policy["pr"]) is int and policy["pr"] > 0, "invalid review reference")
    proof = n.approval.read_promotion(policy["pr"], code, access)
    data = receipt["input"]
    expected = dict(mode="numa-promote-v1", app="numa", source=data["source"], versionCode=code,
                    versionName=data["versionName"], signed_sha256=receipt["signed_sha256"],
                    previous_sha256=n.seal(previous), receipt_sha256=n.seal(receipt),
                    evidence_sha256=n.seal(evidence), notes=policy["notes"], expires=policy["expires"],
                    allow_publication=True)
    n.require(type(expected["expires"]) is int and expected["expires"] > time.time() and
              proof["record"] == expected and proof["record"]["allow_publication"] is True and
              proof["approval_head"] == policy["head"] and proof["manifest_sha256"] == policy["digest"],
              "missing or different promotion approval")
    return expected



REPO = "AbnerCruz/Ecosystem"
NAME = "Numa-signed.apk"
MEDIA = "application/vnd.android.package-archive"


def verify_profiles(apk):
    with zipfile.ZipFile(apk) as archive:
        for name, digest in (("NumaAndroid", numa.IDENTITY), ("NumaSync", numa.SYNC)):
            require(numa.hashlib.sha256(archive.read("assets/numa/"+name+".profile")).hexdigest() == digest,
                    "profile changed")


def validate(policy, previous, receipt, apk, evidence):
    require(policy["allow_publication"] is True and policy["expires"] > numa.time.time(),
            "separate promotion decision required")
    require(receipt["state"] == "signed-private-not-published"
            and numa.seal(receipt) == policy["receipt_sha256"]
            and numa.seal(previous) == policy["previous_sha256"], "wrong receipt or previous version")
    data = receipt["input"]
    require(data["package"] == numa.PACKAGE and data["signer_sha256"] == numa.CERT
            and data["identityProfileSha256"] == numa.IDENTITY and data["syncProfileSha256"] == numa.SYNC
            and re.fullmatch("[0-9a-f]{40}", data["source"]), "wrong channel")
    sign.check_version(data, previous)
    require(numa.version(data["versionName"]) > numa.version(previous["versionName"]), "version rollback")
    require(receipt["signed_sha256"] != data["apk_sha256"] and receipt["signed_sha256"] == policy["signed_sha256"] == sign.digest(apk)
            and apk.stat().st_size == receipt["signed_size"] and sign.payload(apk) == receipt["payload_sha256"],
            "wrong signed bytes")
    verify_profiles(apk)
    require(numa.seal(evidence) == policy["evidence_sha256"]
            and evidence["signed_sha256"] == receipt["signed_sha256"]
            and evidence["previous_sha256"] == previous["signed_sha256"]
            and evidence["source"] == data["source"], "different reviewed evidence")
    if "validation_scope" in policy:
        require(policy["validation_scope"] == authorization.SCOPE and
                evidence == authorization.artifact(data, previous, receipt["signed_sha256"],
                                                     receipt["payload_sha256"]), "wrong validation scope")
    else:
        for key in ("clean_install", "upgrade", "app_link_verified", "offline_restart_two_clients"):
            require(numa.pull.HEX.fullmatch(evidence[key]), "missing reviewed evidence")
    return data


def reconcile(api, policy, previous, receipt, apk, evidence, still_authorized):
    """Read before each mutation; on ambiguity stop, never clobber a tag, draft or asset."""
    data = validate(policy, previous, receipt, apk, evidence)
    tag = numa.PREFIX + data["versionName"]
    digest = receipt["signed_sha256"]
    spec = dict(tag_name=tag, target_commitish=data["source"], prerelease=True,
                name="Numa "+data["versionName"]+" · Conta Abi", body=policy["notes"])
    require(isinstance(spec["body"], str) and spec["body"].strip(), "no reviewed release notes")
    def guard():
        still_authorized()
        require(policy["expires"] > numa.time.time() and sign.digest(apk) == digest, "authorization expired")
    for _ in range(4):
        guard()
        release, target = api.lookup(tag, previous)
        if release is None:
            guard()
            require(target is None, "tag already exists without release")
            api.create(dict(spec, draft=True, make_latest="false"))
            continue
        require(target in (None, data["source"]) and
                all(release[k] == v for k, v in spec.items() if k != "target_commitish")
                and (target == data["source"] or release["target_commitish"] == data["source"]),
                "different release")
        if release["draft"]:
            require(release["target_commitish"] == data["source"], "draft target changed")
        assets = release["assets"]
        if not assets:
            require(release["draft"] is True, "incomplete public release")
            guard()
            api.upload(release["id"], apk)
            continue
        require(len(assets) == 1 and assets[0]["name"] == NAME and assets[0]["state"] == "uploaded"
                and assets[0]["content_type"] == MEDIA and assets[0]["digest"] == "sha256:"+digest
                and assets[0]["size"] == receipt["signed_size"], "wrong asset")
        if release["draft"]:
            guard()
            api.publish(release["id"])
            continue
        require(target == data["source"] and release["draft"] is False, "public tag not bound")
        require(api.download(tag, receipt["signed_size"]) == digest, "external GET differs")
        return dict(state="public-download-verified-awaiting-abihub", tag=tag, release=release["id"],
                    asset=assets[0]["id"], **data, signed_sha256=digest)
    raise ValueError("no convergence")


class GitHub:
    """Intended for an independently authorized release job, never the read installation."""
    def __init__(self, token):
        self.token = token

    def call(self, path, method="GET", body=None, asset=None):
        if asset is None:
            url = "https://api.github.com/" + path
            data = None if body is None else json.dumps(body).encode()
        else:
            require(path.startswith("https://uploads.github.com/repos/"+REPO+"/releases/"), "upload host")
            url, data = path, asset.read_bytes()
        request = urllib.request.Request(url, data=data, method=method, headers={
            "Authorization": "Bearer " + self.token,
            "Accept": "application/vnd.github+json", "User-Agent": "NumaRelease",
            "Content-Type": MEDIA if asset is not None else "application/json"})
        with numa.pull.CLIENT.open(request, timeout=180) as response:
            return json.loads(response.read(16*1024*1024))

    def lookup(self, tag, previous):
        base = "repos/"+REPO
        rows = []
        for page in range(1, 21):
            batch = self.call(base+f"/releases?per_page=100&page={page}")
            rows.extend(r for r in batch if r["tag_name"].startswith(numa.PREFIX))
            if len(batch) < 100:
                break
        else:
            raise ValueError("incomplete release list")
        prior = [r for r in rows if r["tag_name"] == numa.PREFIX+previous["versionName"]]
        require(len(prior) == 1 and not prior[0]["draft"] and len(prior[0]["assets"]) == 1
                and prior[0]["assets"][0]["digest"] == "sha256:"+previous["signed_sha256"], "baseline mismatch")
        require(all(numa.version(r["tag_name"][len(numa.PREFIX):]) <= numa.version(previous["versionName"])
                    for r in rows if r["tag_name"] != tag), "newer or competing version")
        hits = [r for r in rows if r["tag_name"] == tag]
        require(len(hits) <= 1, "ambiguous release")
        refs = self.call(base+"/git/matching-refs/tags/"+tag)
        matches = [r["object"] for r in refs if r["ref"] == "refs/tags/"+tag]
        require(not matches or (len(matches) == 1 and matches[0]["type"] == "commit"), "ambiguous tag")
        return (hits[0] if hits else None, matches[0]["sha"] if matches else None)

    def create(self, spec):
        self.call("repos/"+REPO+"/releases", "POST", spec)

    def upload(self, rid, apk):
        self.call(f"https://uploads.github.com/repos/{REPO}/releases/{int(rid)}/assets?name={NAME}",
                  "POST", asset=apk)

    def publish(self, rid):
        self.call(f"repos/{REPO}/releases/{int(rid)}", "PATCH", dict(draft=False, make_latest="false"))

    def download(self, tag, size):
        url = f"https://github.com/{REPO}/releases/download/{tag}/{NAME}"
        client = urllib.request.build_opener(numa.pull.NoRedirect())
        try:
            client.open(url, timeout=30).close()
        except urllib.error.HTTPError as err:
            require(err.code == 302, "expected public redirect")
            location = err.headers["Location"]
        else:
            raise ValueError("unexpected public URL")
        parts = urllib.parse.urlparse(location)
        require(parts.scheme == "https" and parts.netloc == "release-assets.githubusercontent.com",
                "unexpected asset host")
        h = numa.hashlib.sha256()
        with client.open(location, timeout=120) as f:
            while chunk := f.read(65536):
                size -= len(chunk)
                require(size >= 0, "oversized asset")
                h.update(chunk)
        require(size == 0, "truncated asset")
        return h.hexdigest()
