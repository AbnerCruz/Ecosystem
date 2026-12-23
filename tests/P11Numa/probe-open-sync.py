#!/usr/bin/env python3
"""Observe two authorized synthetic Android clients. No taps, APK writes or network controls."""
import argparse
from pathlib import Path
import re
import runpy
import sqlite3
from contextlib import closing
import subprocess
import sys
import time
from xml.etree import ElementTree as ET

probe = runpy.run_path(str(Path(__file__).with_name("probe-abihub-transition.py")))
Refused = probe["Refused"]


def require(condition, reason):
    if not condition:
        raise Refused(reason)


def observe(args, markers):
    _, profile, _ = probe["CHECK"]["REGISTRATION"]["read_profile"](args.profile, args.profile_sha256)
    package, _, _, _, _, host, _ = profile
    serials = (args.a, args.b)
    require(args.a != args.b and all(re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9._:\[\]-]{0,127}", s)
                                    for s in serials), "Use two distinct authorized devices")

    def device(serial):
        def adb(*parts):
            out = subprocess.run([args.adb, "-s", serial, *parts], capture_output=True, timeout=12)
            require(out.returncode == 0, "Android observation unavailable")
            return out.stdout.decode("utf-8").strip()

        def shell(*parts):
            return adb("shell", *parts)

        probe["check_installed"](shell, package, args.apk_sha256)
        links = shell("pm", "get-app-links", package)
        require(re.search(r"(?m)^[ \t]*" + re.escape(host) + r":[ \t]+verified[ \t\r]*$", links),
                "Expected a verified App Link on the device")
        pid = shell("pidof", package)
        require(pid.isdecimal(), "Start the reviewed app before observing")

        def screen():
            require(shell("pidof", package) == pid, "Process changed during the journey")
            raw = adb("exec-out", "uiautomator", "dump", "/dev/tty")
            end = raw.find("</hierarchy>")
            require(end >= 0, "Accessibility hierarchy unavailable")
            tree = ET.fromstring(raw[:end + len("</hierarchy>")])
            fields = {node.get(k, "") for node in tree.iter("node")
                      if node.get("package") == package for k in ("text", "content-desc")}
            require(any(fields), "The reviewed app is not observable in the foreground")
            return fields

        return screen

    screens = [device(serial) for serial in serials]
    base, first, second = markers
    sent = "Sincronizado"

    def expect(left, right, seconds):
        end = time.monotonic() + seconds
        while time.monotonic() < end:
            a, b = [screen() for screen in screens]
            if left <= a and right <= b:
                return
            time.sleep(1)
        raise Refused("The expected marker and save status were not both observable in time")

    expect({first, "Salvo aqui · aguardando conexão"}, {base, sent}, 18)
    print("A pending, B unchanged. Restore network outside A now. Do not touch A.", flush=True)
    expect({first, sent}, {first, sent}, 90)
    print("Both show the first revision. Edit only B with the return marker now.", flush=True)
    expect({second, sent}, {second, sent}, 120)
    print("Both open editors show the return revision. Check the server receipts separately.")


def receipts(snapshot, markers):
    # Use a consistent, closed lab snapshot without WAL. Never open a live service database.
    require(snapshot.is_file() and not any(Path(str(snapshot) + s).exists() for s in ("-wal", "-journal")),
            "Use an isolated SQLite backup with no sidecars")
    with closing(sqlite3.connect(snapshot.resolve().as_uri() + "?mode=ro&immutable=1", uri=True)) as db:
        rows = db.execute("""
            SELECT l.space,l.id,l.seq,l.author,l.body,r.op
              FROM log l LEFT JOIN receipts r
                ON r.space=l.space AND r.record_id=l.id AND r.seq=l.seq
               AND r.author=l.author AND r.revision=l.revision AND r.outcome='accepted'
             WHERE l.type='numa.note' AND l.deleted=0 AND l.body IN (?,?,?)
             ORDER BY l.seq LIMIT 4""", markers).fetchall()
        require(len(rows) == 3 and [r[4] for r in rows] == markers and
                len({(r[0], r[1], r[3]) for r in rows}) == 1 and
                all(r[3] and r[5] for r in rows) and len({r[5] for r in rows}) == 3,
                "Expected one accepted operation per marker for the same note, space and author")
        print("One accepted receipt per revision. HTTP retry counts require a separate transport trace.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--case", required=True, help="Fresh synthetic case, eight lowercase hex digits")
    modes = parser.add_subparsers(dest="mode", required=True)
    phones = modes.add_parser("observe")
    phones.add_argument("--adb", default="adb")
    phones.add_argument("--profile", type=Path, required=True)
    for flag in ("apk-sha256", "profile-sha256"):
        phones.add_argument("--" + flag, type=probe["digest_argument"], required=True)
    for side in ("a", "b"):
        phones.add_argument("--" + side, required=True)
    modes.add_parser("receipts").add_argument("snapshot", type=Path)
    args = parser.parse_args()
    require(re.fullmatch("[a-f0-9]{8}", args.case), "Invalid case id")
    markers = [prefix + args.case for prefix in ("Base-", "Envio-", "Volta-")]
    if args.mode == "observe":
        observe(args, markers)
    else:
        receipts(args.snapshot, markers)


if __name__ == "__main__":
    try:
        main()
    except Refused as error:
        sys.exit(str(error))
    except (OSError, ValueError, subprocess.SubprocessError, ET.ParseError, sqlite3.Error):
        sys.exit("Unable to confirm lab evidence. No device or database content was logged.")
