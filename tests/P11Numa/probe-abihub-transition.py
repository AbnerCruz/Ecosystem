#!/usr/bin/env python3
"""Read-only APK identity checks before and after an operator uses AbiHub."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import runpy
import subprocess
import sys
import zipfile

VERIFY = Path(__file__).with_name("verify-apk.py")
CHECK = runpy.run_path(str(VERIFY))
Refused = CHECK["Refused"]
BETA = "app.urbe.csharp"
PUBLIC_BETA = {
    "79": (2000079, "d8beadf0841a2da4ca7c6c9b04baff265cb31c4c9269a1ed32de180adc1464c8"),
    "81": (2000081, "d2a44111cd1c490c176af04f00aebf364bed21cc9e9c61c1c1bd88bcaf8c2e90"),
    "82": (2000082, "b963aaafd3fe6f5fa2b0262e899ff9ad0cba9c0be3d99f639503eb9388599f59"),
}


def digest_argument(value):
    if not re.fullmatch(r"[a-f0-9]{64}", value):
        raise argparse.ArgumentTypeError("Expected a lowercase SHA-256")
    return value


def verify_update_version(badging, baseline_code):
    rows = re.findall(r"^package: (.+)$", badging, re.MULTILINE)
    fields = dict(re.findall(r"(\w+)='([^']*)'", rows[0])) if len(rows) == 1 else {}
    code = fields.get("versionCode", "")
    name = fields.get("versionName", "")
    if (fields.get("name") != BETA or "application-debuggable" in badging.splitlines()
            or not re.fullmatch(r"[1-9][0-9]{0,9}", code)
            or not re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+-beta\.[1-9][0-9]*", name)
            or int(code) <= baseline_code):
        raise Refused("Expected a strictly newer APK in the same beta package and channel")
    return code, name


def installed_path(output, package):
    rows = output.splitlines()
    if len(rows) != 1 or not re.fullmatch(
        rf"package:/data/app/(?:[A-Za-z0-9_~=+.-]+/)*{re.escape(package)}-[A-Za-z0-9_~=+.-]+/base\.apk",
        rows[0],
    ) or any(part in (".", "..") for part in rows[0].split("/")):
        raise Refused("Expected one base APK for this package under Android's installed-app directory")
    return rows[0].removeprefix("package:")


def check_installed(adb_shell, package, digest):
    path = installed_path(adb_shell("pm", "path", package), package)
    # Hash the installed APK on the device; never download APK bytes or private vault data.
    output = adb_shell("sha256sum", path).strip()
    match = re.fullmatch(r"([a-f0-9]{64})[ \t]+\*?" + re.escape(path), output)
    if not match or match[1] != digest:
        raise Refused("Installed APK does not match the reviewed artifact SHA-256")
    if installed_path(adb_shell("pm", "path", package), package) != path:
        raise Refused("Installed APK path changed during the reading")


def verified_domain(shell, package, host):
    # Android can list manual selections separately. Only the package's
    # domain verification state counts, never a browser preference.
    result = shell("pm", "get-app-links", package)
    states = re.findall(r"(?m)^[ \t]*" + re.escape(host) + r":[ \t]+([^\r\n]+)", result)
    if [state.strip() for state in states] != ["verified"]:
        raise Refused("Expected one verified App Link on the device")


def installed_record(args, shell):
    package = verify_numa(args, args.apk, args.numa_sha256, args.version_name, args.version_code)
    _, fields, _ = CHECK["REGISTRATION"]["read_profile"](args.profile, args.profile_sha256)
    hashes = {"NumaAndroid.profile": args.profile_sha256, "NumaSync.profile": args.sync_sha256}
    with zipfile.ZipFile(args.apk) as apk:
        for name, reviewed in hashes.items():
            entries = [e for e in apk.infolist() if e.filename == "assets/numa/" + name]
            if (len(entries) != 1 or not 0 < entries[0].file_size <= 65536
                    or hashlib.sha256(apk.read(entries[0])).hexdigest() != reviewed):
                raise Refused("Signed APK does not contain the reviewed " + name)
    if CHECK["digest"](args.apk) != args.numa_sha256:
        raise Refused("APK changed during inspection")
    check_installed(shell, package, args.numa_sha256)
    verified_domain(shell, package, fields[5])
    check_installed(shell, package, args.numa_sha256)
    return {**hashes, "apk": args.numa_sha256, "assetlinks": args.assetlinks_sha256,
            "package": package, "certificate": fields[1], "verified": fields[5],
            "versionCode": args.version_code, "versionName": args.version_name}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--serial", required=True, help="Explicit serial of an authorized disposable Android device")
    parser.add_argument("--adb", default="adb")
    actions = parser.add_subparsers(dest="action", required=True)
    baseline = actions.add_parser("baseline")
    baseline.add_argument("beta", choices=PUBLIC_BETA)
    update = actions.add_parser("beta-update")
    update.add_argument("prior_beta", choices=PUBLIC_BETA)
    update.add_argument("candidate", type=Path)
    update.add_argument("sha256", type=digest_argument)
    coexist = actions.add_parser("coexist")
    account_update = actions.add_parser("account-update")
    installed = actions.add_parser("account-installed")
    installed.add_argument("--sync-sha256", type=digest_argument, required=True)
    for action in (coexist, account_update, installed):
        if action is not installed:
            action.add_argument("beta_sha256", type=digest_argument, help="Digest confirmed by baseline or beta-update")
        action.add_argument("numa_sha256", type=digest_argument)
        action.add_argument("profile", type=Path)
        action.add_argument("apk", type=Path)
        for option in ("profile-sha256", "version-code", "version-name", "assetlinks",
                       "assetlinks-origin", "assetlinks-sha256"):
            action.add_argument("--" + option, required=True)
    account_update.add_argument("--previous-apk", required=True, type=Path)
    account_update.add_argument("--previous-sha256", required=True, type=digest_argument)
    account_update.add_argument("--previous-version-code", required=True)
    account_update.add_argument("--previous-version-name", required=True)
    for action, names in ((update, ("aapt2", "apksigner")),
                          (coexist, ("aapt2", "apksigner", "apkanalyzer")),
                          (account_update, ("aapt2", "apksigner", "apkanalyzer")),
                          (installed, ("aapt2", "apksigner", "apkanalyzer"))):
        for name in names:
            action.add_argument("--" + name, default=name)
    args = parser.parse_args()
    if not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9._:\[\]-]{0,127}", args.serial):
        raise Refused("An explicit, valid disposable device serial is required")

    def shell(*command):
        result = subprocess.run([args.adb, "-s", args.serial, "shell", *command],
                                capture_output=True, text=True, check=False, timeout=30)
        if result.returncode:
            raise Refused("Cannot read the installed package or APK digest on this device")
        return result.stdout

    if args.action == "account-installed":
        print(json.dumps(installed_record(args, shell), sort_keys=True))
        return
    if args.action == "baseline":
        code, digest = PUBLIC_BETA[args.beta]
        check_installed(shell, BETA, digest)
        print(f"Installed beta: {BETA} versionCode={code} SHA-256={digest}")
    elif args.action == "beta-update":
        code, name = verify_beta_update(args)
        check_installed(shell, BETA, args.sha256)
        print(f"Installed beta update: {BETA} {name} versionCode={code} SHA-256={args.sha256}")
    elif args.action == "account-update":
        check_account_update(args, shell, confirm_abihub_update)
    else:
        package = verify_numa(args, args.apk, args.numa_sha256, args.version_name, args.version_code)
        check_installed(shell, BETA, args.beta_sha256)
        check_installed(shell, package, args.numa_sha256)
        print(f"Both APKs verified: {BETA} SHA-256={args.beta_sha256}; {package} SHA-256={args.numa_sha256}")
    print("Read-only evidence. Installer attribution, consent and vault contents are outside this check.")


def confirm_abihub_update():
    if not sys.stdin.isatty():
        raise Refused("Use an interactive terminal for the operator's AbiHub update")
    try:
        return input("Update through AbiHub with Android consent, then type CONFERIR: ") == "CONFERIR"
    except EOFError:
        return False


def check_account_update(args, adb_shell, confirm):
    codes = (args.previous_version_code, args.version_code)
    if (not all(re.fullmatch(r"[1-9][0-9]{0,9}", code) for code in codes)
            or int(codes[1]) <= int(codes[0]) or args.previous_sha256 == args.numa_sha256):
        raise Refused("Account update requires distinct APKs and a strictly increasing versionCode")

    # The same reviewed profile pins the package and sole certificate for both APKs.
    previous = verify_numa(args, args.previous_apk, args.previous_sha256, args.previous_version_name, codes[0])
    candidate = verify_numa(args, args.apk, args.numa_sha256, args.version_name, codes[1])
    if previous != candidate or candidate == BETA:
        raise Refused("Account update requires the same approved non-beta package")

    check_installed(adb_shell, BETA, args.beta_sha256)
    check_installed(adb_shell, previous, args.previous_sha256)
    if not confirm():
        raise Refused("Operator did not confirm the AbiHub update step")
    check_installed(adb_shell, BETA, args.beta_sha256)
    check_installed(adb_shell, candidate, args.numa_sha256)
    print(f"Installed account update verified: {candidate} {codes[0]} → {codes[1]}, beta preserved")


def verify_beta_update(args):
    candidate = str(args.candidate.resolve(strict=True))
    if CHECK["digest"](args.candidate) != args.sha256:
        raise Refused("Beta candidate does not match the reviewed APK SHA-256")
    version = verify_update_version(CHECK["run"](args.aapt2, "dump", "badging", candidate),
                                    PUBLIC_BETA[args.prior_beta][0])
    beta_pin = CHECK["REPO"] / "apps/urbe/tools/urbe-dev.certificate.sha256"
    signer = CHECK["fingerprint"]("".join(beta_pin.read_text().split()))
    CHECK["verify_signer"](CHECK["run"](args.apksigner, "verify", "--verbose", "--print-certs", candidate), signer)
    if CHECK["digest"](args.candidate) != args.sha256:
        raise Refused("Beta candidate changed during verification")
    return version


def verify_numa(args, apk, digest, version_name, version_code):
    options = ("profile-sha256", "assetlinks", "assetlinks-origin", "assetlinks-sha256",
               "aapt2", "apksigner", "apkanalyzer")
    command = [sys.executable, str(VERIFY), str(args.profile.resolve()), str(apk.resolve()),
               "--version-code", version_code, "--version-name", version_name]
    for name in options:
        command.extend(["--" + name, getattr(args, name.replace("-", "_"))])
    result = subprocess.run(command, capture_output=True, text=True, check=False, timeout=200)
    if result.returncode or result.stdout.strip() != f"Static Numa APK preflight passed (SHA-256 {digest})":
        raise Refused("The production Numa APK did not pass static verification for the expected digest")
    _, fields, _ = CHECK["REGISTRATION"]["read_profile"](args.profile, args.profile_sha256)
    return fields[0]


if __name__ == "__main__":
    try:
        main()
    except Refused as error:
        sys.exit(str(error))
    except (OSError, ValueError, subprocess.SubprocessError, zipfile.BadZipFile):
        sys.exit("Android transition input or tool result unavailable")
