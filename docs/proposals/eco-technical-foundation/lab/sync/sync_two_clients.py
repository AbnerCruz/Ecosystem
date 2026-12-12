#!/usr/bin/env python3
"""T1-T3 only: synthetic, local, three independent SQLite files; no app code."""
import hashlib
import json
import sqlite3
import tempfile
from contextlib import contextmanager
from pathlib import Path


def connect(path):
    db = sqlite3.connect(path, isolation_level=None)
    db.row_factory = sqlite3.Row
    assert db.execute("PRAGMA journal_mode=WAL").fetchone()[0] == "wal"
    db.execute("PRAGMA synchronous=FULL")
    return db


@contextmanager
def txn(db):
    db.execute("BEGIN IMMEDIATE")
    try:
        yield
        db.commit()
    except BaseException:
        db.rollback()
        raise


def digest(value):
    return hashlib.sha256(json.dumps(value, sort_keys=True, separators=(",", ":")).encode()).hexdigest()


def open_server(path):
    db = connect(path)
    db.executescript("""
        CREATE TABLE IF NOT EXISTS revisions(
            seq INTEGER PRIMARY KEY, doc TEXT NOT NULL, rev INTEGER NOT NULL,
            body TEXT, deleted INTEGER NOT NULL CHECK(deleted IN (0,1)),
            UNIQUE(doc,rev), CHECK(deleted=(body IS NULL)));
        CREATE TABLE IF NOT EXISTS receipts(
            client TEXT NOT NULL, op TEXT NOT NULL, fingerprint TEXT NOT NULL,
            response TEXT NOT NULL, PRIMARY KEY(client,op));
    """)
    return db


def open_client(path):
    db = connect(path)
    db.executescript("""
        CREATE TABLE IF NOT EXISTS replica(
            doc TEXT PRIMARY KEY, rev INTEGER NOT NULL, body TEXT, deleted INTEGER NOT NULL);
        CREATE TABLE IF NOT EXISTS outbox(
            op TEXT PRIMARY KEY, doc TEXT NOT NULL, base INTEGER NOT NULL, body TEXT,
            status TEXT NOT NULL DEFAULT 'pending', response TEXT);
        CREATE TABLE IF NOT EXISTS cursor(slot INTEGER PRIMARY KEY CHECK(slot=1), seq INTEGER NOT NULL);
        INSERT OR IGNORE INTO cursor VALUES(1,0);
    """)
    return db


def current(db, doc):
    row = db.execute("SELECT rev,body,deleted FROM replica WHERE doc=?", (doc,)).fetchone()
    return None if row is None else tuple(row)


def write_local(db, op, doc, body):
    # Local UI can project pending content; acknowledged replica stays untouched.
    # One pending edit per doc in this proof; no coalescing or automatic rebase.
    with txn(db):
        assert db.execute("SELECT count(*) FROM outbox WHERE doc=? AND status='pending'",
                          (doc,)).fetchone()[0] == 0
        row = current(db, doc)
        db.execute("INSERT INTO outbox(op,doc,base,body) VALUES(?,?,?,?)",
                   (op, doc, row[0] if row else 0, body))


def pending(db, op):
    row = db.execute("SELECT op,doc,base,body FROM outbox WHERE op=? AND status='pending'", (op,)).fetchone()
    assert row is not None
    return dict(row)


def receive(server, client, command):
    # Identity passed by harness, not an authentication test.
    fp = digest(command)
    with txn(server):
        prior = server.execute("SELECT fingerprint,response FROM receipts WHERE client=? AND op=?",
                               (client,command["op"])).fetchone()
        if prior:
            return json.loads(prior["response"]) if prior["fingerprint"] == fp else {"status": "keyMismatch"}
        prev = server.execute("SELECT rev,body,deleted FROM revisions WHERE doc=? ORDER BY rev DESC LIMIT 1",
                              (command["doc"],)).fetchone()
        rev = prev["rev"] if prev else 0
        if prev and prev["deleted"]:
            response = {"status": "deleted", "rev": rev}
        elif command["base"] != rev:
            response = {"status": "conflict", "rev": rev, "remote": prev["body"] if prev else None}
        else:
            # Server sequence allocated in the same serial SQLite write transaction.
            item = server.execute("INSERT INTO revisions(doc,rev,body,deleted) VALUES(?,?,?,?) RETURNING seq",
                                  (command["doc"],rev+1,command["body"],int(command["body"] is None))).fetchone()
            response = {"status": "accepted", "rev": rev+1, "seq": item["seq"]}
        server.execute("INSERT INTO receipts VALUES(?,?,?,?)",
                       (client,command["op"],fp,json.dumps(response)))
        return response


def acknowledge(db, op, response):
    assert response["status"] in ("accepted", "conflict", "deleted")
    with txn(db):
        db.execute("UPDATE outbox SET status=?, response=? WHERE op=? AND status='pending'",
                   (response["status"],json.dumps(response),op))


def cursor(db):
    return db.execute("SELECT seq FROM cursor WHERE slot=1").fetchone()[0]


class SimulatedDisconnect(Exception):
    pass


def pull(db, server, limit=100, interrupt=False):
    previous = cursor(db)
    rows = server.execute("SELECT seq,doc,rev,body,deleted FROM revisions WHERE seq>? ORDER BY seq LIMIT ?",
                          (previous,limit)).fetchall()
    with txn(db):
        assert cursor(db) == previous
        for row in rows:
            db.execute("""INSERT INTO replica(doc,rev,body,deleted) VALUES(?,?,?,?)
                          ON CONFLICT(doc) DO UPDATE SET rev=excluded.rev, body=excluded.body, deleted=excluded.deleted
                          WHERE excluded.rev > replica.rev""",
                       (row["doc"],row["rev"],row["body"],row["deleted"]))
            db.execute("UPDATE cursor SET seq=? WHERE slot=1", (row["seq"],))
            if interrupt:
                raise SimulatedDisconnect("during local application")
    return len(rows)


def main(directory):
    authority_path, ap, bp = (directory/name for name in ("authority.db","a.db","b.db"))
    server, a, b = open_server(authority_path), open_client(ap), open_client(bp)
    for doc, body in (("doc","v1"),("other","independent")):
        write_local(a, "new-"+doc, doc, body)
        result = receive(server,"a",pending(a,"new-"+doc))
        acknowledge(a,"new-"+doc,result)
    assert pull(a,server) == pull(b,server) == 2
    assert current(a,"doc") == current(b,"doc") == (1,"v1",0)
    print("PASS seed: two clients obtain same native contents and cursor=2")

    # No server calls or reads between local write and reopening B.
    write_local(b, "edit-b", "doc", "B offline")
    b.close()
    b = open_client(bp)
    assert pending(b,"edit-b") == {"op":"edit-b","doc":"doc","base":1,"body":"B offline"}
    assert current(b,"doc") == (1,"v1",0)
    print("PASS offline: committed local pending payload/base survive close/reopen")

    write_local(a, "edit-a", "doc", "A online")
    command_a = pending(a,"edit-a")
    original = receive(server,"a",command_a)
    assert original == {"status":"accepted","rev":2,"seq":3}
    # Discard ACK, close BOTH databases and retry reloaded pending mutation.
    a.close()
    server.close()
    a, server = open_client(ap), open_server(authority_path)
    duplicate = receive(server,"a",pending(a,"edit-a"))
    assert duplicate == original
    assert receive(server,"a",dict(command_a,body="different")) == {"status":"keyMismatch"}
    assert server.execute("SELECT count(*) FROM revisions WHERE doc='doc' AND rev=2").fetchone()[0] == 1
    acknowledge(a,"edit-a",duplicate)
    print("PASS retry: lost ACK after durable commit, 1 revision only; changed payload under same key rejected")

    command_b = pending(b,"edit-b")
    conflicting = receive(server,"b",command_b)
    assert conflicting == {"status":"conflict","rev":2,"remote":"A online"}
    acknowledge(b,"edit-b",conflicting)
    assert pull(a,server) == pull(b,server) == 1
    saved = b.execute("SELECT body,status,response FROM outbox WHERE op='edit-b'").fetchone()
    assert saved["body"] == "B offline" and saved["status"] == "conflict"
    assert json.loads(saved["response"])["remote"] == "A online"
    assert current(a,"doc") == current(b,"doc") == (2,"A online",0)
    print("PASS conflict: canonical rev2 unchanged, local alternative and receipt preserved")

    # Deliberate user-equivalent merge, then paged reconnect and atomic failure.
    write_local(b,"resolved","doc","A online + B offline")
    acknowledge(b,"resolved",receive(server,"b",pending(b,"resolved")))
    write_local(b,"other-v2","other","continued")
    acknowledge(b,"other-v2",receive(server,"b",pending(b,"other-v2")))
    try:
        pull(a,server,limit=1,interrupt=True)
    except SimulatedDisconnect:
        pass
    else:
        raise AssertionError("negative control did not interrupt pull")
    a.close()
    a = open_client(ap)
    assert cursor(a) == 3 and current(a,"doc") == (2,"A online",0)
    assert pull(a,server,limit=1) == 1 and cursor(a) == 4
    assert pull(a,server,limit=1) == 1 and cursor(a) == 5
    assert pull(a,server,limit=1) == 0 and pull(b,server) == 2
    assert current(a,"doc") == current(b,"doc") == (3,"A online + B offline",0)
    # The original rejected operation cannot turn into a write or pick up new state.
    # This excludes production redaction rules when grants have changed.
    b.close()
    server.close()
    b,server = open_client(bp),open_server(authority_path)
    assert receive(server,"b",command_b) == conflicting
    assert b.execute("SELECT status FROM outbox WHERE op='edit-b'").fetchone()[0] == "conflict"
    assert server.execute("SELECT count(*) FROM revisions").fetchone()[0] == 5
    assert current(a,"other") == current(b,"other") == (2,"continued",0)
    print("PASS pull: failure rolled back projection+cursor, paged replay converged, original conflict receipt remained stable after rev3/reopen")

    write_local(b,"late","doc","attempt after offline")
    write_local(a,"delete","doc",None)
    deleted = receive(server,"a",pending(a,"delete"))
    assert deleted == {"status":"accepted","rev":4,"seq":6}
    acknowledge(a,"delete",deleted)
    assert pull(a,server) == pull(b,server) == 1
    assert receive(server,"b",pending(b,"late")) == {"status":"deleted","rev":4}
    acknowledge(b,"late",{"status":"deleted","rev":4})
    assert receive(server,"b",{"op":"fresh","doc":"doc","base":4,"body":"attempt at head"}) == {"status":"deleted","rev":4}
    assert current(a,"doc") == current(b,"doc") == (4,None,1)
    assert pull(a,server) == pull(b,server) == 0
    assert cursor(a) == cursor(b) == 6
    assert server.execute("SELECT count(*) FROM revisions").fetchone()[0] == 6
    print("PASS tombstone: stale and head-based ordinary writes rejected, no resurrection or extra event")
    for db in (a,b,server):
        assert db.execute("PRAGMA integrity_check").fetchone()[0] == "ok"
        db.close()


if __name__ == "__main__":
    print(f"Python sqlite3 runtime={sqlite3.sqlite_version}; WAL/FULL; two clients + one authority")
    with tempfile.TemporaryDirectory(prefix="eco-lab-sync-") as directory:
        main(Path(directory))
