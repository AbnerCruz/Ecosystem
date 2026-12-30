"""Verification only. No signing operation or key."""
import hashlib
import json
import re
import subprocess
import zipfile


def digest(path):
    with path.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()


def check_version(approved, previous):
    if (approved.get("package") != previous.get("package") or
            approved.get("signer_sha256") != previous.get("signer_sha256")):
        raise ValueError("application identity changed")
    code = approved.get("versionCode", "")
    baseline = previous.get("versionCode", "")
    if not re.fullmatch(r"[1-9][0-9]*", code) or not re.fullmatch(r"0|[1-9][0-9]*", baseline):
        raise ValueError("invalid version code")
    if baseline == "0" and previous.get("bootstrap_authorized") is not True:
        raise ValueError("first release baseline not authorized")
    if int(code) <= int(baseline):
        raise ValueError("versionCode must exceed last published release")


def payload(apk):
    """Compare uncompressed entries, excluding only APK signing metadata."""
    with zipfile.ZipFile(apk) as z:
        names = z.namelist()
        if len(names) != len(set(names)) or "AndroidManifest.xml" not in names:
            raise ValueError("ambiguous APK")
        items = []
        for name in sorted(names):
            if re.fullmatch(r"META-INF/(MANIFEST[.]MF|[^/]+[.](SF|RSA|DSA|EC))", name, re.I):
                continue
            with z.open(name) as stream:
                items.append([name, hashlib.file_digest(stream, "sha256").hexdigest()])
        return hashlib.sha256(json.dumps(items, separators=(",", ":")).encode()).hexdigest()


def check_report(report, expected, scheme=None):
    lines = report.splitlines()
    labels = re.findall(r"^(.+) certificate SHA-256 digest: (.*)$", report, re.M)
    allowed = {"Signer", "Signer #1", "V3.0 Signer:"}
    if scheme == 2:  # Build Tools 37, verification restricted to API 24..27
        allowed.add("V2 Signer:")
    if (re.findall(r"^Number of signers: (.*)$", report, re.M) != ["1"]
            or len(labels) != 1 or labels[0][0] not in allowed
            or not re.fullmatch("[a-f0-9]{64}", expected) or labels[0][1].lower() != expected):
        raise ValueError("unexpected signer or certificate")
    if scheme:
        key = f"Verified using v{scheme} scheme (APK Signature Scheme v{scheme}): "
        if [line for line in lines if line.startswith(key)] != [key + "true"]:
            raise ValueError("required APK signature scheme missing")


def inspect(cfg, apk, expected):
    before = digest(apk)
    for bounds, scheme in [((), None), ((24, 27), 2), ((28, 36), 3)]:
        args = ["--min-sdk-version", str(bounds[0]), "--max-sdk-version", str(bounds[1])] if bounds else []
        out = subprocess.check_output([cfg["apksigner"], "verify", "--verbose", "--print-certs",
                                       *args, apk], text=True, timeout=120)
        check_report(out, expected, scheme)
    subprocess.run([cfg["zipalign"], "-c", "-P", "16", "4", apk], check=True, timeout=60)
    if before != digest(apk):
        raise ValueError("signed APK changed during validation")
