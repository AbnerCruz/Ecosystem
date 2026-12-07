"""Disposable loopback PostgreSQL cursor experiment, synthetic data only."""
from contextlib import contextmanager
from pathlib import Path
from tempfile import TemporaryDirectory
from time import monotonic, sleep
import os
import subprocess as sp
import sys

if not __debug__:
    raise SystemExit("run without Python optimization")
binary = Path(sys.argv[1]).resolve()
port = 17625
env = {k: v for k, v in os.environ.items() if not k.startswith("PG")}
env.update(PGHOST="127.0.0.1", PGPORT=str(port), PGUSER="lab",
           PGDATABASE="postgres", PGCONNECT_TIMEOUT="3", LC_ALL="C")


def run(name, *args):
    result = sp.run([binary / name, *map(str, args)], env=env, text=True,
                    capture_output=True, timeout=25)
    if result.returncode:
        raise RuntimeError(f"{name} rc={result.returncode}: {result.stderr}")
    return result.stdout.strip()


def query(sql):
    return run("psql", "-XqAt", "-v", "ON_ERROR_STOP=1", "-c", sql)


@contextmanager
def session(name):
    s = sp.Popen([binary / "psql", "-XqAt", "-v", "ON_ERROR_STOP=1"],
                 env={**env, "PGAPPNAME": name}, stdin=sp.PIPE,
                 stdout=sp.PIPE, text=True)
    try:
        yield s
    finally:
        try:
            s.communicate("\\q\n", timeout=4)
        except sp.TimeoutExpired:
            s.kill()
            s.communicate()
        if s.returncode != 0:
            raise RuntimeError(f"psql session {name} failed: {s.returncode}")


def send(proc, sql):
    proc.stdin.write(sql + "\n")
    proc.stdin.flush()


def until(check):
    deadline = monotonic() + 5
    while monotonic() < deadline:
        if check():
            return
        sleep(.025)
    raise TimeoutError("expected blocked connection")


with TemporaryDirectory(prefix="eco-l11-") as tmp:
    d = Path(tmp)
    data = d / "pg"
    run("initdb", "-D", data, "-U", "lab", "-A", "trust", "--no-locale")
    try:
        run("pg_ctl", "-D", data, "-l", d / "pg.log", "-w", "-o",
            f"-h 127.0.0.1 -p {port} -c unix_socket_directories='' "
            "-c dynamic_shared_memory_type=mmap -c statement_timeout=8000", "start")
        print("postgres", query("SHOW server_version"))
        query("""CREATE TABLE naive(pos bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY, payload text);
          CREATE TABLE counters(stream text PRIMARY KEY, last bigint NOT NULL);
          INSERT INTO counters VALUES('a',0),('b',0);
          CREATE TABLE ordered(stream text, pos bigint, payload text, PRIMARY KEY(stream,pos));
          CREATE FUNCTION append_ordered(s text, body text) RETURNS bigint LANGUAGE sql AS
          $$ WITH n AS (UPDATE counters SET last=last+1 WHERE stream=s RETURNING last)
             INSERT INTO ordered SELECT s,last,body FROM n RETURNING pos $$;""")
        with session("naive_first") as first:
            send(first, "BEGIN; INSERT INTO naive(payload) VALUES ('A') RETURNING pos;")
            assert first.stdout.readline().strip() == "1"
            assert query("INSERT INTO naive(payload) VALUES ('B') RETURNING pos") == "2"
            cursor = query("SELECT max(pos) FROM naive")
            assert cursor == "2"
            send(first, "COMMIT; SELECT 'committed';")
            assert first.stdout.readline().strip() == "committed"
            assert query("SELECT string_agg(payload, '' ORDER BY pos) FROM naive") == "AB"
            assert query(f"SELECT pos FROM naive WHERE pos>{int(cursor)}") == ""
            print("negative control: cursor=2; late commit at 1 missed by > cursor")

        with session("ordered_first") as first, session("ordered_second") as second:
            send(first, "BEGIN; SELECT append_ordered('a','A');")
            assert first.stdout.readline().strip() == "1"
            send(second, "BEGIN; SELECT append_ordered('a','B'); COMMIT; SELECT 'committed';")
            until(lambda: query("""SELECT count(*) FROM pg_stat_activity waiter, pg_stat_activity holder
                       WHERE waiter.application_name='ordered_second' AND waiter.wait_event_type='Lock'
                         AND holder.application_name='ordered_first' AND holder.pid=ANY(pg_blocking_pids(waiter.pid))""") == "1")
            assert query("SELECT count(*) FROM ordered WHERE stream='a'") == "0"
            assert query("SELECT append_ordered('b','C')") == "1"
            send(first, "COMMIT; SELECT 'committed';")
            assert first.stdout.readline().strip() == "committed"
            assert second.stdout.readline().strip() == "2"
            assert second.stdout.readline().strip() == "committed"
            assert query("SELECT pos||':'||payload FROM ordered WHERE stream='a' ORDER BY pos") == "1:A\n2:B"
            assert query("SELECT pos||':'||payload FROM ordered WHERE stream='a' AND pos>1") == "2:B"
            print("stream counter: A/B visible at 1/2; independent stream committed while same-stream writer was blocked")

        assert query("BEGIN; SELECT append_ordered('a','undo'); ROLLBACK;") == "3"
        assert query("SELECT append_ordered('a','D')") == "3"
        assert query("SELECT payload FROM ordered WHERE stream='a' AND pos=3") == "D"
        print("rollback: neither row nor cursor increment leaked")
    finally:
        if (data / "postmaster.pid").exists():
            run("pg_ctl", "-D", data, "-m", "immediate", "-w", "stop")
