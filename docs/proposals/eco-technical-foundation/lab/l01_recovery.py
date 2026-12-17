"""Isolated synthetic probe, not Eco product code. Run with Python 3.9+ on Linux."""
import hashlib
import os
from pathlib import Path
import sqlite3
import subprocess
import sys
import tempfile
import time

TOKEN = "demo-operation"
DATA = b'eco synthetic draft revision 1\n'
digest = lambda data: hashlib.sha256(data).hexdigest()


def connect(path):
    db = sqlite3.connect(str(path), timeout=5)
    db.execute("PRAGMA journal_mode=WAL")
    db.execute("PRAGMA synchronous=FULL")
    db.execute("PRAGMA foreign_keys=ON")
    return db


def prepare(root):
    (root / "blobs").mkdir(parents=True)
    with connect(root / "index.sqlite") as db:
        db.executescript("""
        CREATE TABLE revision (id TEXT PRIMARY KEY, hash TEXT NOT NULL);
        CREATE TABLE receipt (id TEXT PRIMARY KEY, hash TEXT NOT NULL);
        CREATE TABLE outbox (id TEXT PRIMARY KEY, revision TEXT NOT NULL REFERENCES revision(id));
        """)


def commit_file(root, payload):
    key = digest(payload)
    with (root / "blobs" / ".upload").open("wb") as f:
        f.write(payload)
        f.flush()
        os.fsync(f.fileno())
    os.replace(root / "blobs" / ".upload", root / "blobs" / key)
    fd = os.open(root / "blobs", os.O_DIRECTORY)
    try:
        os.fsync(fd)
    finally:
        os.close(fd)
    return key


def apply(root, key, payload, stage=None):
    checksum = commit_file(root, payload)
    db = connect(root / "index.sqlite")
    try:
        db.execute("BEGIN IMMEDIATE")
        prior = db.execute("SELECT hash FROM receipt WHERE id=?", (key,)).fetchone()
        if prior:
            if prior != (checksum,):
                raise ValueError("idempotency key reused for different input")
            return "replay"
        db.execute("INSERT INTO revision VALUES (?,?)", (key, checksum))
        db.execute("INSERT INTO receipt VALUES (?,?)", (key, checksum))
        db.execute("INSERT INTO outbox VALUES (?,?)", (key, key))
        if stage == "before":
            print(stage, flush=True)
            time.sleep(30)
        db.commit()
        if stage == "after":
            print(stage, flush=True)
            time.sleep(30)
        return "committed"
    finally:
        db.close()


def state(db):
    return tuple(db.execute(f"SELECT count(*) FROM {table}").fetchone()[0]
                 for table in ("revision", "receipt", "outbox"))


def restore_check(snapshot):
    db = connect(snapshot / "index.sqlite")
    try:
        assert db.execute("PRAGMA integrity_check").fetchone() == ("ok",)
        assert not list(db.execute("PRAGMA foreign_key_check"))
        for (checksum,) in db.execute("SELECT hash FROM revision"):
            if not (snapshot / "blobs" / checksum).is_file():
                return False
            if digest((snapshot / "blobs" / checksum).read_bytes()) != checksum:
                return False
        return state(db) == (1, 1, 1)
    finally:
        db.close()


def interrupt(root, stage):
    import selectors
    with subprocess.Popen([sys.executable, __file__, "child", str(root), stage],
                          stdout=subprocess.PIPE, text=True) as p:
        with selectors.DefaultSelector() as selector:
            selector.register(p.stdout, selectors.EVENT_READ)
            try:
                assert selector.select(10), "child did not reach deterministic checkpoint"
                assert p.stdout.readline().strip() == stage
            finally:
                p.kill()
                assert p.wait(timeout=5) == -9


def main():
    print(f"python={sys.version.split()[0]} sqlite={sqlite3.sqlite_version}")
    with tempfile.TemporaryDirectory(prefix="eco-l01-") as tmp:
        for stage, expected in [("before", (0, 0, 0)), ("after", (1, 1, 1))]:
            root = Path(tmp) / stage
            prepare(root)
            interrupt(root, stage)
            with connect(root / "index.sqlite") as db:
                assert state(db) == expected
            result = apply(root, TOKEN, DATA)
            assert result == ("committed" if stage == "before" else "replay")
            try:
                apply(root, TOKEN, b"another revision")
                raise AssertionError("duplicate key with mismatched payload accepted")
            except ValueError:
                pass
            with connect(root / "index.sqlite") as db:
                assert state(db) == (1, 1, 1)
            print(f"SIGKILL {stage}: observed={expected}; retry={result}; effects=(1,1,1)")
        snap = Path(tmp) / "snapshot"
        (snap / "blobs").mkdir(parents=True)
        src = connect(root / "index.sqlite")
        dst = sqlite3.connect(snap / "index.sqlite")
        try:
            src.backup(dst)
            for (checksum,) in dst.execute("SELECT hash FROM revision"):
                (snap / "blobs" / checksum).write_bytes((root / "blobs" / checksum).read_bytes())
        finally:
            dst.close()
            src.close()
        assert restore_check(snap)
        blob = snap / "blobs" / digest(DATA)
        blob.write_bytes(b"corrupted file")
        assert not restore_check(snap)
        blob.unlink()
        assert not restore_check(snap)
        print("SQLite backup + referenced blobs: restore valid; corruption and missing blob denied")


if __name__ == "__main__":
    if len(sys.argv) > 1 and sys.argv[1] == "child":
        apply(Path(sys.argv[2]), TOKEN, DATA, sys.argv[3])
    else:
        main()
