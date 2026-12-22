#!/usr/bin/env python3
"""Static, offline preflight for an existing Numa APK and operator-captured DAL."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import runpy
import subprocess
import sys
from xml.etree import ElementTree as XML

REPO = Path(__file__).resolve().parents[2]
PLATFORM = REPO / "platform/eco-sync/tools/provision-numa-client.py"
REGISTRATION = runpy.run_path(str(PLATFORM))
Refused = REGISTRATION["Refused"]
ANDROID = "{http://schemas.android.com/apk/res/android}"
VIEW = "android.intent.action.VIEW"
DEFAULT = "android.intent.category.DEFAULT"
BROWSABLE = "android.intent.category.BROWSABLE"


def run(tool, *args):
    result = subprocess.run([tool, *args], check=False, capture_output=True, text=True, timeout=60)
    if result.returncode:
        raise Refused(f"Android inspection tool failed ({Path(tool).name})")
    return result.stdout


def digest(path):
    with path.open("rb") as content:
        return hashlib.file_digest(content, "sha256").hexdigest()


def fingerprint(text):
    if not re.fullmatch(r"[0-9A-Fa-f]{64}|(?:[0-9A-Fa-f]{2}:){31}[0-9A-Fa-f]{2}", text):
        raise Refused("Invalid public certificate fingerprint")
    return text.replace(":", "").upper()


def verify_signer(output, expected):
    counts = re.findall(r"^Number of signers: ([0-9]+)$", output, re.MULTILINE)
    rows = re.findall(r"^([^\r\n]+) certificate SHA-256 digest: ([^\r\n]+)$", output, re.MULTILINE)
    if counts != ["1"] or len(rows) != 1 or rows[0][0] not in ("Signer", "Signer #1", "V3.0 Signer:"):
        raise Refused("Expected exactly one recognized APK signer")
    if fingerprint(rows[0][1]) != expected:
        raise Refused("APK certificate does not match the reviewed Numa profile")


def verify_manifest(xml, host, path):
    root = XML.fromstring(xml)
    permission = {ANDROID + "name": "android.permission.ACCESS_NETWORK_STATE"}
    grants = [item for item in root.findall("uses-permission")
              if item.get(ANDROID + "name") == permission[ANDROID + "name"]]
    if len(grants) != 1 or grants[0].attrib != permission:
        raise Refused("Manifest requires unrestricted ACCESS_NETWORK_STATE for Numa account reconnection")
    receiver = "urbe.androidhost.NumaReturnActivity"
    activities = root.findall("application/activity")
    matching = []
    for activity in activities:
        for intent in activity.findall("intent-filter"):
            actions = [node.get(ANDROID + "name") for node in intent.findall("action")]
            categories = [node.get(ANDROID + "name") for node in intent.findall("category")]
            data = intent.findall("data")
            is_receiver = activity.get(ANDROID + "name") == receiver
            if is_receiver or VIEW in actions and BROWSABLE in categories and any(
                node.get(ANDROID + "host") in (host, "*") for node in data
            ):
                matching.append((activity, intent, actions, categories, data))
    if len(matching) != 1:
        raise Refused("Expected one unambiguous Numa callback intent filter")
    activity, intent, actions, categories, data = matching[0]
    expected_data = {ANDROID + name: value for name, value in (("scheme", "https"), ("host", host), ("path", path))}
    if (activity.get(ANDROID + "name") != receiver or activity.get(ANDROID + "exported") != "true"
            or intent.get(ANDROID + "autoVerify") != "true" or actions != [VIEW]
            or sorted(categories) != sorted((DEFAULT, BROWSABLE))
            or len(data) != 1 or data[0].attrib != expected_data):
        raise Refused("Manifest does not declare the exact verified Numa HTTPS callback")


def verify_dal(raw, package, certificate):
    statements = json.loads(raw)
    if not isinstance(statements, list):
        raise Refused("Expected a Digital Asset Links statement array")
    matches = []
    for statement in statements:
        target = statement.get("target", {})
        if (target.get("namespace") == "android_app" and target.get("package_name") == package
                and "delegate_permission/common.handle_all_urls" in statement.get("relation", [])):
            matches.append(target)
    if len(matches) != 1:
        raise Refused("Expected one matching Numa Digital Asset Links statement")
    fingerprints = matches[0].get("sha256_cert_fingerprints", [])
    if not isinstance(fingerprints, list) or len(fingerprints) != 1 or fingerprint(fingerprints[0]) != certificate:
        raise Refused("Digital Asset Links certificate does not match the reviewed Numa profile")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("profile", type=Path)
    parser.add_argument("apk", type=Path)
    parser.add_argument("--profile-sha256", required=True)
    parser.add_argument("--version-code", required=True)
    parser.add_argument("--version-name", required=True)
    parser.add_argument("--assetlinks", type=Path, required=True)
    parser.add_argument("--assetlinks-origin", required=True)
    parser.add_argument("--assetlinks-sha256", required=True)
    parser.add_argument("--aapt2", default="aapt2")
    parser.add_argument("--apkanalyzer", default="apkanalyzer")
    parser.add_argument("--apksigner", default="apksigner")
    args = parser.parse_args()
    _, fields, _ = REGISTRATION["read_profile"](args.profile, args.profile_sha256)
    package, certificate, issuer, _, _, host, callback = fields
    beta = "".join((REPO / "apps/urbe/tools/urbe-dev.certificate.sha256").read_text().split())
    if fingerprint(beta) == certificate:
        raise Refused("The beta certificate cannot validate a production Numa APK")
    if issuer.split("/", 3)[2] != host:
        raise Refused("Production App Link and issuer must share the approved HTTPS authority")
    if args.assetlinks_origin != f"https://{host}":
        raise Refused("Captured Digital Asset Links origin does not match the reviewed App Link host")
    dal = args.assetlinks.read_bytes()
    if hashlib.sha256(dal).hexdigest() != args.assetlinks_sha256:
        raise Refused("Captured Digital Asset Links bytes do not match the review")
    verify_dal(dal, package, certificate)

    apk = str(args.apk.resolve(strict=True))
    apk_hash = digest(args.apk)
    if not re.fullmatch(r"[1-9][0-9]*", args.version_code) or not args.version_name:
        raise Refused("Expected explicit reviewed APK version")
    badging = run(args.aapt2, "dump", "badging", apk)
    package_lines = re.findall(r"^package: (.+)$", badging, re.MULTILINE)
    version_fields = dict(re.findall(r"(\w+)='([^']*)'", package_lines[0])) if len(package_lines) == 1 else {}
    if any(version_fields.get(name) != value for name, value in
           (("name", package), ("versionCode", args.version_code), ("versionName", args.version_name))):
        raise Refused("APK package or version does not match the review")
    if run(args.apkanalyzer, "manifest", "debuggable", apk).strip() != "false":
        raise Refused("Expected a non-debuggable Numa APK")
    verify_manifest(run(args.apkanalyzer, "manifest", "print", apk), host, callback)
    verify_signer(run(args.apksigner, "verify", "--verbose", "--print-certs", apk), certificate)
    if digest(args.apk) != apk_hash:
        raise Refused("APK changed during static inspection")
    print(f"Static Numa APK preflight passed (SHA-256 {apk_hash})")


if __name__ == "__main__":
    try:
        main()
    except Refused as error:
        sys.exit(str(error))
    except (OSError, ValueError, TypeError, AttributeError, XML.ParseError, subprocess.SubprocessError):
        sys.exit("Numa APK preflight input or Android inspection result unavailable or malformed")
