"""Offline only. Extend one existing Messages profile by one reviewed pair.
Never writes a profile, issues a grant, starts a service or restores a database.
"""
import argparse
from contextlib import closing
import hashlib
import json
import os
from pathlib import Path
import re
import runpy
import sqlite3
import sys

# Isolated Python excludes the script directory from sys.path. Load this exact sibling.
unique = runpy.run_path(str(Path(__file__).resolve().with_name("policy.py")))["unique"]


class Hold(ValueError):
    pass


def check(ok, reason):
    if not ok:
        raise Hold(reason)


def sha(data):
    return hashlib.sha256(data).hexdigest()


def exact(path):
    check(path.is_absolute() and path.resolve(strict=True) == path and path.is_file()
          and path.stat().st_nlink == 1, "path")


def profile(path, pin):
    exact(path)
    check(0 < path.stat().st_size <= 32768, "size")
    raw = path.read_bytes()
    check(sha(raw) == pin, "pin")
    return json.loads(raw.decode("utf8"), object_pairs_hook=unique)


def inactive(args):
    # Check the active name and the proposed name, including dangling links.
    check(not any(os.path.lexists(str(path) + suffix)
                  for path in (args.profile, args.candidate)
                  for suffix in (".grants", ".worker", ".mai-worker")), "mode")


def pair(args):
    inactive(args)
    old = profile(args.profile, args.before)
    new = profile(args.candidate, args.after)
    extra = new.pop("AdditionalPairs")
    check(set(old) == set("Origin Instance Issuer Client Audience SyncAudience KeyId PublicKey".split())
          and all(type(x) is str and x for x in old.values()) and old == new
          and type(extra) is list and len(extra) == 1 and set(extra[0]) == {"Client", "Audience"}, "delta")
    ids = [old["Client"], old["Audience"], old["SyncAudience"], *extra[0].values()]
    check(all(re.fullmatch(r"[A-Za-z0-9_.:-]{1,256}", x) for x in ids) and len(set(ids)) == 5, "names")
    # This conservative alphabet encodes identically in System.Text.Json and Python.
    return '["' + old["Client"] + '","'


def cold(path):
    exact(path)
    check(all(not os.path.lexists(str(path) + suffix) for suffix in ("-wal", "-shm", "-journal")), "sidecar")


def read(db, schema, tables, pin):
    def rows(query):
        return db.execute(query).fetchall()
    check(rows(f"PRAGMA {schema}.integrity_check") == [("ok",)], "integrity")
    check(set(rows(f"SELECT type,name FROM {schema}.sqlite_schema WHERE type!='index' OR sql IS NOT NULL"))
          == {("table", t) for t in ("settings", *tables)}, "schema")
    check(rows(f"SELECT * FROM {schema}.settings") == [(1, pin)], "settings")
    return [rows(f"SELECT * FROM {schema}.{t} ORDER BY 1,2") for t in tables]


def validate(bindings, decisions, logins, prefix):
    # The initial pilot may only share one active participant. Retain all withdrawals.
    latest = {}
    for subject, rev, enabled, changed in decisions:
        prior = latest.get(subject, (0, 0, 0))
        check(rev == prior[0] + 1 and enabled == 1 - prior[1] and changed >= prior[2], "history")
        latest[subject] = (rev, enabled, changed)
    check(len(latest) == len(bindings) and sum(b[2] for b in bindings) <= 1
          and all(latest[s] == (r, e, t) for s, _, e, t, r in bindings), "binding")
    for subject, sid, token, issued in logins:
        check(subject in latest and token and issued >= 0 and re.fullmatch(r"[A-Za-z0-9_.:-]{1,256}", sid), "login")
    return [(s, prefix + sid + '"]', token, issued) for s, sid, token, issued in logins]


def sync_dir(folder):
    fd = os.open(folder, os.O_DIRECTORY | os.O_RDONLY)
    try:
        os.fsync(fd)
    finally:
        os.close(fd)


def backup(folder, images, hashes):
    folder.mkdir(mode=0o700)
    for image, dest, expected in zip(images, (folder/"policy.db", folder/"sessions.db"), hashes):
        with dest.open("xb") as output:
            output.write(image)
            output.flush()
            os.fsync(output.fileno())
        check(sha(dest.read_bytes()) == expected, "backup")
    sync_dir(folder)
    sync_dir(folder.parent)


def review(args, hashes):
    check(hashes[0] == args.custody, "independent policy")
    return sha(("messages-add-one-v1:" + ":".join([args.before, args.after, *hashes])).encode())


def transition(args):
    prefix = pair(args)
    files = [Path(str(args.profile) + ".policy"), args.sessions]
    dry, undo = args.operation == "plan", args.operation == "undo"
    check(files[0].parent != files[1].parent and files[0].stat().st_dev == files[1].stat().st_dev, "volume")
    for f in files:
        cold(f)
    if not dry:
        check(args.offline and args.confirm and args.backup and args.backup.is_absolute()
              and args.backup.resolve() == args.backup and args.backup.parent.is_dir()
              and args.backup.parent.stat().st_uid == os.geteuid()
              and args.backup.parent.stat().st_mode & 0o077 == 0, "offline")
    mode = "?mode=ro" if dry else "?mode=rw"
    with closing(sqlite3.connect(files[0].as_uri()+mode, uri=True, timeout=0, isolation_level=None)) as db:
        db.execute("PRAGMA trusted_schema=OFF")
        db.execute("ATTACH DATABASE ? AS cache", (files[1].as_uri()+mode,))
        for schema in ("main", "cache"):
            check(db.execute(f"PRAGMA {schema}.journal_mode").fetchone() == ("delete",), "journal")
            if not dry:
                db.execute(f"PRAGMA {schema}.synchronous=FULL")
        # File-backed main + attached DB, DELETE journals and FULL sync enable SQLite super-journaling.
        db.execute("BEGIN" if dry else "BEGIN EXCLUSIVE")
        try:
            current, target = (args.after, args.before) if undo else (args.before, args.after)
            bindings, decisions = read(db, "main", ("bindings", "decisions"), current)
            live, = read(db, "cache", ("logins",), current)
            # Never open/close a second fd on live files under POSIX SQLite locks.
            if undo:
                # A backup is evidence only. Never copy old grants or logins over new ones.
                with closing(sqlite3.connect(":memory:")) as prior:
                    prior.execute("PRAGMA trusted_schema=OFF")
                    images = []
                    for name in ("policy.db", "sessions.db"):
                        source = args.backup/name
                        cold(source)
                        images.append(source.read_bytes())
                    hashes = [sha(image) for image in images]
                    check(review(args, hashes) == args.confirm, "backup review")
                    prior.deserialize(images[0])
                    check(read(prior, "main", ("bindings", "decisions"), args.before) ==
                          [bindings, decisions], "policy changed")
                    prior.deserialize(images[1])
                    logins, = read(prior, "main", ("logins",), args.before)
            else:
                images = [db.serialize(name=name) for name in ("main", "cache")]
                hashes = [sha(image) for image in images]
                logins = live
            plan = review(args, hashes)
            converted = validate(bindings, decisions, logins, prefix)
            if dry:
                check(prefix == pair(args), "review")
                return plan
            check(plan == args.confirm and prefix == pair(args), "review")
            if undo:
                check(converted == live, "sessions changed")
            else:
                backup(args.backup, images, hashes)
            for schema in ("main", "cache"):
                check(db.execute(f"UPDATE {schema}.settings SET profile=? WHERE id=1 AND profile=?",
                                 (target, current)).rowcount == 1, "pin update")
            if undo:
                db.execute("UPDATE cache.logins SET session=substr(session,?,length(session)-?)",
                           (len(prefix)+1, len(prefix)+2))
            else:
                db.execute("UPDATE cache.logins SET session=?||session||?", (prefix, '"]'))
            check(read(db, "main", ("bindings", "decisions"), target) == [bindings, decisions]
                  and read(db, "cache", ("logins",), target) == [logins if undo else converted], "postcondition")
            check(prefix == pair(args), "review")
            db.commit()
            return "DB pair committed. Service must stay offline until the matching profile is verified."
        finally:
            if db.in_transaction:
                db.rollback()


if __name__ == "__main__":
    os.umask(0o077)
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("operation", nargs="?", choices=("plan","apply","undo"), default="plan")
    for field in ("profile", "candidate", "sessions", "before", "after", "custody"):
        parser.add_argument("--"+field, required=True, type=Path if field in ("profile","candidate","sessions") else str)
    parser.add_argument("--backup", type=Path)
    parser.add_argument("--confirm")
    parser.add_argument("--offline", action="store_true")
    try:
        print(transition(parser.parse_args()))
    except Hold as error:
        sys.exit(f"STOP: {error}. Keep offline.")
    except (OSError, sqlite3.Error, ValueError, TypeError, KeyError, AttributeError, RecursionError):
        sys.exit("STOP: verify offline state, custody, profile pins, records and backup. Do not restart.")
