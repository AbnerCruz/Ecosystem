"""Approved Numa package, profiles and pinned static checks."""
import hashlib
import json
import os
import re
import subprocess
import sys
import time
import approval
import pull
import sign
from pathlib import Path
CERT = "043ecc64a4b8a71f60dab70392c8f49c236dc6a2f2111e0d26afc221e1c94a2e"
PACKAGE = "com.abicruz.numa"
PREFIX = "urbe-account-v"
IDENTITY = "2ba420acde86012691932e9821efe3c01a60fe5c0eabb31579e27b66cacc41f6"
SYNC = "b2d0f4a81ade37860ccc83d72d44e5bbd510f6ebd0f8f4c85b0b14447899fbcf"
FIELDS = ("source", "versionName", "versionCode", "package", "signer_sha256",
          "run_id", "attempt", "artifact_id", "zip_sha256", "envelope_sha256",
          "apk_sha256", "transfer_cert_sha256", "return_cert_sha256",
          "identityProfileSha256", "syncProfileSha256")


def require(ok, label):
    if not ok:
        raise ValueError(label)


def seal(data):
    return hashlib.sha256(json.dumps(data, sort_keys=True, separators=(",", ":")).encode()).hexdigest()


def record(path, data):
    with path.open("xb") as f:
        f.write(json.dumps(data, sort_keys=True).encode()+b"\n")
        f.flush()
        os.fsync(f.fileno())


def version(v):
    require(re.fullmatch(r"(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)", v), "version")
    return tuple(map(int, v.split(".")))


def pinned_verifiers(repo):
    # Never execute scripts supplied in the archive or arbitrary future product changes.
    for name, sha in {
        "tests/P11Numa/verify-apk.py": "4383db7fc9933b6c892be55efc229a3f7a406db7a537b5c1e23605162257f6d0",
        "tests/P11Numa/verify-unsigned-apk.py": "cb7563cd1e03d952d55ae21aaa95d75be065d1b9c9a78a66a30002e804c9b674",
        "platform/eco-sync/tools/provision-numa-client.py": "09e28a25332584bcc1331f7cc7708127f7cc2594e789325b38698fb3bb450cf7",
        "apps/urbe/tools/urbe-dev.certificate.sha256": "3fd2e4803df05a4b75680bbe9ece2b3cb61511c0ac666ed0aff33d0c0b19a088",
        "docs/architecture/numa-account-candidate/NumaAndroid.profile": IDENTITY,
        "docs/architecture/numa-account-candidate/NumaSync.profile": SYNC,
    }.items():
        path = repo/name
        require(path.resolve(strict=True) == path and sign.digest(path) == sha, "unreviewed verifier or profile")


def static(cfg, apk, a):
    repo = Path(cfg["trusted_checkout"])
    pinned_verifiers(repo)
    require(subprocess.check_output(["git","-C",repo,"rev-parse","HEAD"],text=True).strip() == a["source"]
            and not subprocess.check_output(["git","-C",repo,"status","--porcelain"]), "verifier revision")
    subprocess.run([sys.executable,"-B","-I",repo/"tests/P11Numa/verify-apk.py",
                    repo/"docs/architecture/numa-account-candidate/NumaAndroid.profile", apk,
                    "--profile-sha256",IDENTITY,"--version-code",a["versionCode"],
                    "--version-name",a["versionName"],"--assetlinks",cfg["assetlinks"],
                    "--assetlinks-sha256",cfg["assetlinks_sha256"],
                    "--assetlinks-origin","https://conta.abicruz.com.br",
                    "--aapt2",cfg["aapt2"],"--apkanalyzer",cfg["apkanalyzer"],"--apksigner",cfg["apksigner"]],
                   check=True, timeout=180)
