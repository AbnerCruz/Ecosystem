#!/usr/bin/env python3
"""Synthetic SQLite caller and PostgreSQL effect authority, on disposable local stores."""
from contextlib import closing
import hashlib
import json
import os
from pathlib import Path
import re
import select
import signal
import sqlite3
import subprocess
import sys

SCHEMA = """
CREATE TABLE grant_state (id int PRIMARY KEY, allowed bool NOT NULL);
CREATE TABLE note (id int PRIMARY KEY, rev int NOT NULL, body text NOT NULL);
CREATE TABLE receipt (op text PRIMARY KEY, fp text NOT NULL, rev int NOT NULL, digest text NOT NULL);
INSERT INTO grant_state VALUES (1,true);
INSERT INTO note VALUES (1,0,'initial');
"""
# Fixture only: one identity/context per disposable database; all effect and
# delivery paths take the same authority row lock used by revocation.
BODY = "second"
EXPECTED = 0
OP = "note_once"


def require(ok, reason):
    if not ok:
        raise RuntimeError(reason)


def pg(sql):
    env = {"PATH": os.defpath, "PGCONNECT_TIMEOUT": "5",
           "PGOPTIONS": "-c statement_timeout=8000 -c lock_timeout=4000"}
    args = [os.environ["LAB_PSQL"], "-XqAtw", "-v", "ON_ERROR_STOP=1",
            "-h", "127.0.0.1", "-p", os.environ["LAB_PORT"], "-U", "lab",
            "-d", os.environ["LAB_DB"]]
    require(re.fullmatch(r"l18_[a-z]+", args[-1]) is not None, "fixture DB required")
    return subprocess.run(args, env=env, input=sql, text=True, check=True,
                          capture_output=True, timeout=10).stdout.strip()


def fingerprint(body, expected):
    value = ["fixture-principal", "fixture-context", "note:1", expected, body]
    return hashlib.sha256(json.dumps(value, separators=(",", ":")).encode()).hexdigest()


def effect(op, body, expected, crash=False, lookup_only=False, rollback=False):
    require(re.fullmatch(r"[a-z_]+", op) and re.fullmatch(r"[a-z]+", body)
            and type(expected) is int and expected >= 0, "fixture arguments only")
    fp = fingerprint(body, expected)
    digest = hashlib.sha256(body.encode()).hexdigest()
    result = pg(rf"""
      BEGIN;
      SELECT allowed AS permit FROM grant_state WHERE id=1 FOR UPDATE \gset
      \if :permit
        SELECT EXISTS(SELECT 1 FROM receipt WHERE op='{op}') AS found \gset
        \if :found
          SELECT CASE WHEN fp <> '{fp}' THEN 'conflict'
                      ELSE 'receipt:' || rev || ':' || digest END
          FROM receipt WHERE op='{op}';
        \else
          \if {str(lookup_only).lower()}
            SELECT 'outcomeUnknown';
          \else
            SELECT EXISTS(SELECT 1 FROM note WHERE id=1 AND rev={expected}) AS matches \gset
            \if :matches
              UPDATE note SET rev=rev+1, body='{body}' WHERE id=1;
              INSERT INTO receipt SELECT '{op}','{fp}',rev,'{digest}' FROM note WHERE id=1;
              SELECT 'receipt:' || rev || ':' || digest FROM receipt WHERE op='{op}';
            \else
              SELECT 'stale';
            \endif
          \endif
        \endif
      \else
        SELECT 'forbidden';
      \endif
      {"ROLLBACK" if rollback else "COMMIT"};
    """)
    if rollback:
        return "aborted"
    if crash:
        require(result == f"receipt:1:{digest}", "fixture did not commit intended effect")
        # Only a test control marker, not a business ACK. Stop before returning the receipt.
        print("after_commit", flush=True)
        sys.stdin.readline()
        raise RuntimeError("expected the supervisor to kill this process")
    return result


def journal(path):
    db = sqlite3.connect(path)
    require(db.execute("PRAGMA journal_mode=WAL").fetchone() == ("wal",), "WAL required")
    db.execute("PRAGMA synchronous=FULL")
    require(db.execute("PRAGMA synchronous").fetchone() == (2,), "FULL required")
    return db


def resume(path, query):
    with closing(journal(path)) as db, db:
        op, body, expected, outcome = db.execute("SELECT * FROM intent").fetchone()
        require(outcome == "pending", "caller should not have received an ACK")
        # No authorization or receipt is assumed merely because SQLite says pending.
        actual = effect(op, body, expected, lookup_only=query)
        db.execute("UPDATE intent SET outcome=?", (actual,))
        print(actual)


def child(*args):
    return [sys.executable, "-B", str(Path(__file__).resolve()), *args]


def drop_before_ack():
    with subprocess.Popen(child("commit"), stdin=subprocess.PIPE,
                          stdout=subprocess.PIPE, text=True) as p:
        try:
            ready, _, _ = select.select([p.stdout], [], [], 12)
            require(ready and p.stdout.readline().strip() == "after_commit",
                    "missing post-COMMIT barrier")
            p.kill()
            tail, _ = p.communicate(timeout=5)
            require(p.returncode == -signal.SIGKILL and not tail, "expected SIGKILL without ACK")
        finally:
            if p.poll() is None:
                p.kill()


def state():
    # Single statement: exact revision, bytes and receipt in one PostgreSQL snapshot.
    return pg("""SELECT n.rev || ':' || n.body || ':' || count(r.op)
                        || ':' || coalesce(min(r.rev)::text, '-')
                        || ':' || coalesce(min(r.digest), '-')
                 FROM note n LEFT JOIN receipt r ON true
                 WHERE n.id=1 GROUP BY n.rev,n.body;""")


def init_intent(path):
    with closing(journal(path)) as db, db:
        db.execute("CREATE TABLE intent(op TEXT, body TEXT, expected INT, outcome TEXT)")
        db.execute("INSERT INTO intent VALUES(?,?,?,'pending')", (OP, BODY, EXPECTED))


def main():
    path = Path(sys.argv[1])
    require(not path.exists(), "require fresh SQLite fixture path")
    pg(SCHEMA)
    digest = hashlib.sha256(BODY.encode()).hexdigest()
    expected_receipt = f"receipt:1:{digest}"
    initial, committed = "0:initial:0:-:-", f"1:{BODY}:1:1:{digest}"
    init_intent(path)
    require(effect(OP, BODY, EXPECTED, rollback=True) == "aborted"
            and state() == initial, "aborted write left a note or receipt")
    print("PASS rollback discarded both edit and receipt")
    require(effect(OP, BODY, EXPECTED, lookup_only=True) == "outcomeUnknown"
            and state() == initial, "lookup without a receipt must not write")
    drop_before_ack()
    require(state() == committed, "missing atomic revision / receipt after kill")
    recovered = subprocess.check_output(child("resume", str(path)), text=True, timeout=15).strip()
    require(recovered == expected_receipt and state() == committed, "retry duplicated effect")
    with closing(journal(path)) as db, db:
        require(db.execute("SELECT outcome FROM intent").fetchone()[0] == expected_receipt,
                "receipt did not persist at caller")
    print("PASS kill after COMMIT before ACK; fresh SQLite caller kept one effect / receipt")
    require(effect(OP, "different", EXPECTED) == "conflict", "changed fingerprint")
    require(effect("other", BODY, EXPECTED) == "stale" and state() == committed, "stale revision")
    print("PASS changed fingerprint conflicts; new ID with stale revision refused")
    pg("TRUNCATE receipt; UPDATE note SET rev=0, body='initial';")
    late_path = path.with_suffix(".late.sqlite")
    init_intent(late_path)
    drop_before_ack()
    require(state() == committed, "late scenario did not commit")
    with closing(journal(late_path)) as db, db:
        require(db.execute("SELECT outcome FROM intent").fetchone()[0] == "pending",
                "caller received information before revocation")
    pg("UPDATE grant_state SET allowed=false;")
    denied = subprocess.check_output(child("resume-denied", str(late_path)), text=True, timeout=15).strip()
    with closing(journal(late_path)) as db, db:
        require(db.execute("SELECT outcome FROM intent").fetchone()[0] == "forbidden",
                "caller persisted information beyond a denial")
    require(denied == "forbidden" and effect(OP, BODY, EXPECTED) == "forbidden"
            and state() == committed, "late revoke leaked result or changed effect")
    print("PASS revoke after commit before initial delivery: lookup/replay denied, effect retained")
    pg("TRUNCATE receipt; UPDATE note SET rev=0, body='initial';")
    require(effect(OP, BODY, EXPECTED) == "forbidden" and state() == initial, "early revoke wrote")
    print("PASS revoke before effect: zero effects and receipts")
    pg("UPDATE grant_state SET allowed=true;")
    require(effect(OP, BODY, EXPECTED) == expected_receipt and state() == committed,
            "authorized fresh control")
    print("PASS authorized control; lookup without receipt returns outcomeUnknown")


if __name__ == "__main__":
    if sys.argv[1] == "commit":
        print(effect(OP, BODY, EXPECTED, crash=True))
    elif sys.argv[1] == "resume":
        resume(sys.argv[2], query=True)
        # A second identical submission must resolve once, not merely return a read.
        require(effect(OP, BODY, EXPECTED) == f"receipt:1:{hashlib.sha256(BODY.encode()).hexdigest()}",
                "authorized identical resubmission")
    elif sys.argv[1] == "resume-denied":
        resume(sys.argv[2], query=True)
    else:
        main()
