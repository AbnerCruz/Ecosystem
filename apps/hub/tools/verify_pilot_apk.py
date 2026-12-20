#!/usr/bin/env python3
"""Offline check of a completed private Hub APK (Python 3.11+, Android SDK on PATH).

Supply --host and --cert-sha256 independently from the approved configuration.
--assetlinks-root contains <host>/.well-known/assetlinks.json from that origin.
This checks the supplied snapshot only. It cannot establish HTTPS provenance,
Android domain verification, the browser return or secure session storage.
"""
import argparse
import hashlib
import json
from pathlib import Path
import re
import subprocess
import xml.etree.ElementTree as ET

PACKAGE = "io.ecosystem.hub.pilot"
ANDROID = "{http://schemas.android.com/apk/res/android}"
RELATION = "delegate_permission/common.handle_all_urls"
DEV_RECORD = Path(__file__).resolve().with_name("hub-dev.keystore.sha256")


class Rejected(Exception):
    pass


def require(condition, reason):
    if not condition:
        raise Rejected(reason)


def development_fingerprint():
    # Only the versioned public SHA-256 record. No default or caller-supplied override.
    try:
        require(not DEV_RECORD.is_symlink() and DEV_RECORD.is_file(), "development_record")
        data = DEV_RECORD.read_bytes()
    except OSError:
        raise Rejected("development_record") from None
    require(re.fullmatch(rb"(?:[A-Fa-f0-9]{2}:){31}[A-Fa-f0-9]{2}(?:\r?\n)?", data),
            "development_record")
    return data.decode("ascii").rstrip("\r\n").replace(":", "").upper()


def android_tool(*args):
    try:
        result = subprocess.run(args, check=True, stdin=subprocess.DEVNULL,
                                stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
                                encoding="utf-8", timeout=90)
        return result.stdout.strip()
    except (OSError, subprocess.SubprocessError, UnicodeError):
        raise Rejected(args[0] + "_failed") from None


def check_signer(apk, pin):
    output = android_tool("apksigner", "verify", "--verbose", "--print-certs", apk)
    counts = re.findall(r"^Number of signers: (\d+)$", output, re.MULTILINE)
    certs = re.findall(r"^Signer #(\d+) certificate SHA-256 digest: (\S+)$",
                       output, re.MULTILINE)
    require(counts == ["1"] and len(certs) == 1 and certs[0][0] == "1", "signer_count")
    require(certs[0][1].upper() == pin, "signer_certificate")


def check_manifest(apk, host):
    package = android_tool("apkanalyzer", "manifest", "application-id", apk)
    require(package == PACKAGE, "application_id")
    root = ET.fromstring(android_tool("apkanalyzer", "manifest", "print", apk))
    require(root.tag == "manifest" and root.get("package") == package, "manifest_package")
    app = root.find("application")
    require(app is not None and app.get(ANDROID + "debuggable", "false") == "false"
            and app.get(ANDROID + "enabled", "true") == "true", "application")
    activities = [a for a in app.findall("activity")
                  if a.get(ANDROID + "name") == PACKAGE + ".AccountReturnActivity"]
    require(len(activities) == 1, "return_activity")
    activity = activities[0]
    require(activity.get(ANDROID + "exported") == "true"
            and activity.get(ANDROID + "enabled", "true") == "true", "return_visibility")
    filters = activity.findall("intent-filter")
    require(len(filters) == 1 and filters[0].get(ANDROID + "autoVerify") == "true", "auto_verify")
    intent = filters[0]
    require([a.get(ANDROID + "name") for a in intent.findall("action")]
            == ["android.intent.action.VIEW"], "view_action")
    require({c.get(ANDROID + "name") for c in intent.findall("category")}
            == {"android.intent.category.DEFAULT", "android.intent.category.BROWSABLE"}, "categories")
    # Android combines all <data> entries within a filter. Match the exact pilot declaration.
    expected = {ANDROID + "scheme": "https", ANDROID + "host": host,
                ANDROID + "path": "/hub/account/callback"}
    require([d.attrib for d in intent.findall("data")] == [expected]
            and intent.find("uri-relative-filter-group") is None, "return_uri")


def unique_fields(pairs):
    fields = dict(pairs)
    require(len(fields) == len(pairs), "ambiguous_assetlinks")
    return fields


def check_association(root, host, pin):
    path = root / host / ".well-known" / "assetlinks.json"
    require(path.is_file(), "missing_assetlinks")
    statements = json.loads(path.read_text(encoding="utf-8"), object_pairs_hook=unique_fields)
    require(isinstance(statements, list), "assetlinks_format")
    expected = ":".join(re.findall("..", pin))
    found = False
    for statement in statements:
        require(isinstance(statement, dict), "assetlinks_format")
        target = statement.get("target", {})
        relations = statement.get("relation", [])
        require(isinstance(target, dict) and isinstance(relations, list), "assetlinks_format")
        if (RELATION in relations and target.get("namespace") == "android_app"
                and target.get("package_name") == PACKAGE):
            # A dynamic rule can exclude the callback. Do not attest rules we cannot evaluate.
            extensions = statement.get("relation_extensions", {})
            require(isinstance(extensions, dict) and RELATION not in extensions,
                    "unsupported_relation_rules")
            pins = target.get("sha256_cert_fingerprints")
            require(isinstance(pins, list) and len(pins) == 1 and isinstance(pins[0], str)
                    and pins[0].upper() == expected, "assetlinks_certificate")
            found = True
    require(found, "assetlinks_relation")


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def verify(args):
    host = args.host
    require(len(host) <= 253 and host.endswith(".ts.net")
            and all(re.fullmatch(r"[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?", part)
                    for part in host.split(".")), "expected_host")
    require(re.fullmatch(r"[A-Fa-f0-9]{64}|(?:[A-Fa-f0-9]{2}:){31}[A-Fa-f0-9]{2}",
                         args.cert_sha256), "expected_certificate")
    pin = args.cert_sha256.replace(":", "").upper()
    require(pin != development_fingerprint(), "development_certificate")
    apk = args.apk.absolute()
    require(apk.is_file(), "missing_apk")
    before = digest(apk)
    check_signer(apk, pin)
    check_manifest(apk, host)
    check_association(args.assetlinks_root, host, pin)
    require(digest(apk) == before, "apk_changed")
    return {"package": PACKAGE, "certificate_sha256": pin, "apk_sha256": before}


class Parser(argparse.ArgumentParser):
    def error(self, message):
        raise Rejected("arguments")


def main():
    parser = Parser(description=__doc__, allow_abbrev=False)
    parser.add_argument("apk", type=Path)
    parser.add_argument("--host", required=True)
    parser.add_argument("--cert-sha256", required=True)
    parser.add_argument("--assetlinks-root", type=Path, required=True)
    report = {"static_match": False, "device_verification": "not_checked"}
    try:
        report.update(verify(parser.parse_args()))
        report["static_match"] = True
    except Rejected as exc:
        report["reason"] = str(exc)
    except (OSError, ValueError, ET.ParseError, RecursionError):
        report["reason"] = "unreadable_evidence"
    print(json.dumps(report, sort_keys=True))
    return 0 if report["static_match"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
