#!/usr/bin/env python3
"""Offline preflight for an unsigned, exact Numa account production APK."""
import argparse
from pathlib import Path
import re
import runpy
import subprocess
import sys
import zipfile
from xml.etree import ElementTree as XML

SIGNED = runpy.run_path(str(Path(__file__).with_name("verify-apk.py")))
Refused = SIGNED["Refused"]
REGISTRATION = SIGNED["REGISTRATION"]
REPO = SIGNED["REPO"]


def verify_archive(path, profile, sync):
    with zipfile.ZipFile(path) as archive:
        names = archive.namelist()
        if len(names) != len(set(names)) or archive.testzip() is not None:
            raise Refused("Invalid or duplicate APK ZIP entries")
        if any(re.match(r"^META-INF/[^/]+\.(SF|RSA|DSA|EC)$", n, re.I) for n in names):
            raise Refused("APK contains a v1 signature")
        # APK Signature Scheme v2/v3 blocks end at the ZIP central directory.
        with path.open("rb") as stream:
            if archive.start_dir >= 16:
                stream.seek(archive.start_dir - 16)
                if stream.read(16) == b"APK Sig Block 42":
                    raise Refused("APK contains an APK signing block")
        if ("AndroidManifest.xml" not in names or "classes.dex" not in names or
                "lib/arm64-v8a/libSkiaSharp.so" not in names):
            raise Refused("APK is missing the Android native client or DEX")
        abis = {n.split("/")[1] for n in names if n.startswith("lib/") and n.endswith(".so")}
        if abis != {"arm64-v8a"}:
            raise Refused("Expected only ARM64 native libraries")
        for record, expected in (("NumaAndroid.profile", profile), ("NumaSync.profile", sync)):
            name = "assets/numa/" + record
            if name not in names or archive.read(name) != expected:
                raise Refused("APK does not contain the reviewed " + record)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("profile", type=Path)
    parser.add_argument("sync_profile", type=Path)
    parser.add_argument("apk", type=Path)
    parser.add_argument("--profile-sha256", required=True)
    parser.add_argument("--sync-sha256", required=True)
    parser.add_argument("--version-name", required=True)
    parser.add_argument("--version-code", required=True)
    parser.add_argument("--aapt2", default="aapt2")
    parser.add_argument("--apkanalyzer", default="apkanalyzer")
    parser.add_argument("--apksigner", default="apksigner")
    args = parser.parse_args()
    raw, fields, _ = REGISTRATION["read_profile"](args.profile, args.profile_sha256)
    REGISTRATION["read_sync_profile"](args.sync_profile, args.sync_sha256)
    package, certificate, issuer, _, _, host, callback = fields
    beta = "".join((REPO / "apps/urbe/tools/urbe-dev.certificate.sha256").read_text().split())
    if SIGNED["fingerprint"](beta) == certificate or issuer.split("/", 3)[2] != host:
        raise Refused("Invalid production Numa profile")
    if not re.fullmatch(r"[1-9][0-9]*", args.version_code) or not re.fullmatch(r"[A-Za-z0-9.+_-]+", args.version_name):
        raise Refused("Expected explicit reviewed version")
    apk = args.apk.resolve(strict=True)
    before = SIGNED["digest"](apk)
    verify_archive(apk, raw, args.sync_profile.read_bytes())
    badging = SIGNED["run"](args.aapt2, "dump", "badging", str(apk))
    lines = re.findall(r"^package: (.+)$", badging, re.MULTILINE)
    actual = dict(re.findall(r"(\w+)='([^']*)'", lines[0])) if len(lines) == 1 else {}
    if any(actual.get(name) != value for name, value in (
            ("name", package), ("versionCode", args.version_code), ("versionName", args.version_name))):
        raise Refused("APK package or version does not match reviewed inputs")
    if re.findall(r"^application-label:'([^']+)'$", badging, re.MULTILINE) != ["Numa"]:
        raise Refused("Expected application label Numa")
    if SIGNED["run"](args.apkanalyzer, "manifest", "debuggable", str(apk)).strip() != "false":
        raise Refused("Expected a non-debuggable Numa APK")
    SIGNED["verify_manifest"](SIGNED["run"](args.apkanalyzer, "manifest", "print", str(apk)), host, callback)
    # No signing is performed. Success here is an unexpected signature; a failed
    # verification alone is not proof of absence, hence the explicit ZIP checks above.
    check = subprocess.run([args.apksigner, "verify", "--verbose", "--print-certs", str(apk)],
                           capture_output=True, text=True, timeout=60)
    if check.returncode == 0:
        raise Refused("Expected an unsigned APK; apksigner verified a signature")
    if SIGNED["digest"](apk) != before:
        raise Refused("APK changed during inspection")
    print(f"Unsigned Numa APK preflight passed (SHA-256 {before})")


if __name__ == "__main__":
    try:
        main()
    except Refused as error:
        sys.exit(str(error))
    except (OSError, ValueError, TypeError, AttributeError, XML.ParseError, subprocess.SubprocessError, zipfile.BadZipFile):
        sys.exit("Numa unsigned APK preflight input or Android inspection unavailable or malformed")
