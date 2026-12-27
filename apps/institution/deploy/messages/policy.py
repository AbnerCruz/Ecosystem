"""Local control plane only. Never accepts or issues a password, bearer or refresh token."""
import argparse
from contextlib import closing
import hashlib
import json
import os
from pathlib import Path
import sqlite3
import sys
import time

def require(test):
    if not test:
        raise ValueError("state refused")

def unique(items):
    require(len(dict(items)) == len(items))
    return dict(items)

def store(path, digest, schema):
    # Exclusive, no replacement, including on accidental operator retries.
    fd = os.open(path, os.O_CREAT | os.O_EXCL | os.O_WRONLY, 0o600)
    os.close(fd)
    with closing(sqlite3.connect(path)) as db:
        db.executescript("BEGIN IMMEDIATE; CREATE TABLE settings(id INTEGER PRIMARY KEY CHECK(id=1),profile TEXT NOT NULL);" + schema)
        db.execute("INSERT INTO settings VALUES(1,?)", (digest,))
        db.commit()

def command():
    os.umask(0o077)
    parser = argparse.ArgumentParser()
    parser.add_argument("operation", choices=("init-policy", "init-sessions", "grant", "revoke"))
    parser.add_argument("profile", type=Path)
    parser.add_argument("pin")
    parser.add_argument("--sessions", type=Path)
    args = parser.parse_args()
    p = args.profile
    require(p.is_absolute() and p.resolve(strict=True) == p and p.stat().st_size <= 32768)
    require(hashlib.sha256(p.read_bytes()).hexdigest() == args.pin)
    policy = Path(str(p) + ".policy")
    if args.operation == "init-sessions":
        target = args.sessions
        require(target and target.is_absolute() and target.parent != p.parent and target.resolve() == target)
        store(target, args.pin, """CREATE TABLE logins(subject TEXT NOT NULL, session TEXT NOT NULL,
            token TEXT NOT NULL UNIQUE, issued INTEGER NOT NULL, PRIMARY KEY(subject,session)) STRICT;""")
    elif args.operation == "init-policy":
        store(policy, args.pin, """CREATE TABLE bindings(subject TEXT PRIMARY KEY, participant TEXT NOT NULL UNIQUE,
            enabled INTEGER NOT NULL CHECK(enabled IN (0,1)), changed INTEGER NOT NULL, revision INTEGER NOT NULL) STRICT;
            CREATE TABLE decisions(subject TEXT NOT NULL, revision INTEGER NOT NULL, enabled INTEGER NOT NULL,
            changed INTEGER NOT NULL, PRIMARY KEY(subject,revision)) STRICT;""")
    else:
        require(policy.resolve(strict=True) == policy)
        # Assignment comes from the operator, never from the request path or body.
        raw = sys.stdin.buffer.read(4097)
        require(len(raw) <= 4096)
        decision = json.loads(raw, object_pairs_hook=unique)
        require(set(decision) == {"subject", "participant", "revision"})
        sub, actor, rev = (decision[k] for k in ("subject", "participant", "revision"))
        require(all(isinstance(s, str) and s.isascii() and 1 <= len(s) <= 256 and
                    all(32 < ord(c) < 127 for c in s) for s in (sub, actor)))
        require(type(rev) is int and 0 <= rev < 2**63 - 1)
        enabled = int(args.operation == "grant")
        with closing(sqlite3.connect(policy.as_uri() + "?mode=rw", uri=True)) as db:
            db.execute("BEGIN IMMEDIATE")
            require(db.execute("SELECT profile FROM settings WHERE id=1").fetchone() == (args.pin,))
            row = db.execute("SELECT participant,enabled,changed,revision FROM bindings WHERE subject=?", (sub,)).fetchone()
            now = int(time.time())
            if row:
                require(row[0] == actor and row[1] != enabled and now >= row[2] and rev == row[3])
                db.execute("UPDATE bindings SET enabled=?,changed=?,revision=? WHERE subject=?", (enabled,now,rev+1,sub))
            else:
                require(enabled and rev == 0)
                db.execute("INSERT INTO bindings VALUES(?,?,1,?,1)", (sub,actor,now))
            db.execute("INSERT INTO decisions VALUES(?,?,?,?)", (sub,rev+1,enabled,now))
            db.commit()
        print("revision", rev+1)
    print("OK", args.operation)

if __name__ == "__main__":
    try:
        command()
    except (ValueError, sqlite3.Error, OSError, TypeError):
        sys.exit("STOP: profile, assignment, storage or revision refused")
