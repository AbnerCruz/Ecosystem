#!/usr/bin/env python3
"""Read-only APK identity checks before and after an operator uses AbiHub."""
import argparse
from pathlib import Path
import re
import runpy
import subprocess
import sys

VERIFY = Path(__file__).with_name("verify-apk.py")
CHECK = runpy.run_path(str(VERIFY))
Refused = CHECK["Refused"]
BETA = "app.urbe.csharp"
PUBLIC_BETA = {
    "79": (2000079, "d8beadf0841a2da4ca7c6c9b04baff265cb31c4c9269a1ed32de180adc1464c8"),
    "81": (2000081, "d2a44111cd1c490c176af04f00aebf364bed21cc9e9c61c1c1bd88bcaf8c2e90"),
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
    coexist.add_argument("beta_sha256", type=digest_argument, help="Digest confirmed by baseline or beta-update")
    coexist.add_argument("numa_sha256", type=digest_argument)
    coexist.add_argument("profile", type=Path)
    coexist.add_argument("apk", type=Path)
    for option in ("profile-sha256", "version-code", "version-name", "assetlinks",
                   "assetlinks-origin", "assetlinks-sha256"):
        coexist.add_argument("--" + option, required=True)
    for action, names in ((update, ("aapt2", "apksigner")),
                          (coexist, ("aapt2", "apksigner", "apkanalyzer"))):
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

    if args.action == "baseline":
        code, digest = PUBLIC_BETA[args.beta]
        check_installed(shell, BETA, digest)
        print(f"Installed beta: {BETA} versionCode={code} SHA-256={digest}")
    elif args.action == "beta-update":
        code, name = verify_beta_update(args)
        check_installed(shell, BETA, args.sha256)
        print(f"Installed beta update: {BETA} {name} versionCode={code} SHA-256={args.sha256}")
    else:
        package = verify_numa(args)
        check_installed(shell, BETA, args.beta_sha256)
        check_installed(shell, package, args.numa_sha256)
        print(f"Both APKs verified: {BETA} SHA-256={args.beta_sha256}; {package} SHA-256={args.numa_sha256}")
    print("Read-only evidence. Installer attribution, consent and vault contents are outside this check.")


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


def verify_numa(args):
    options = ("profile-sha256", "version-code", "version-name", "assetlinks",
               "assetlinks-origin", "assetlinks-sha256", "aapt2", "apksigner", "apkanalyzer")
    command = [sys.executable, str(VERIFY), str(args.profile.resolve()), str(args.apk.resolve())]
    for name in options:
        command.extend(["--" + name, getattr(args, name.replace("-", "_"))])
    result = subprocess.run(command, capture_output=True, text=True, check=False, timeout=200)
    if result.returncode or result.stdout.strip() != f"Static Numa APK preflight passed (SHA-256 {args.numa_sha256})":
        raise Refused("The production Numa APK did not pass static verification for the expected digest")
    _, fields, _ = CHECK["REGISTRATION"]["read_profile"](args.profile, args.profile_sha256)
    return fields[0]


if __name__ == "__main__":
    try:
        main()
    except Refused as error:
        sys.exit(str(error))
    except (OSError, ValueError, subprocess.SubprocessError):
        sys.exit("Android transition input or tool result unavailable")
