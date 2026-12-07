"""Disposable local PostgreSQL clusters and synthetic files only (Python 3.11+)."""
import hashlib
import os
from pathlib import Path
import shutil
import subprocess as sp
import sys
from tempfile import TemporaryDirectory
from time import monotonic, sleep

if not __debug__:
    raise SystemExit("run without Python optimization")

BIN = Path(sys.argv[1]).resolve()
SOURCE, TARGET = 17623, 17624
ENV = {**os.environ, "PGHOST": "127.0.0.1", "PGUSER": "lab", "PGDATABASE": "postgres",
       "PGCONNECT_TIMEOUT": "3", "LC_ALL": "C"}
for key in ("PGSERVICE", "PGSERVICEFILE", "PGOPTIONS", "PGPASSWORD"):
    ENV.pop(key, None)


def run(tool, *args, capture=True):
    return sp.run([BIN / tool, *map(str, args)], env=ENV, check=True,
                  text=True, capture_output=capture, timeout=30).stdout


def query(port, sql):
    return run("psql", "-XqAt", "-v", "ON_ERROR_STOP=1", "-p", port, "-c", sql).strip()


def wait_for(predicate):
    until = monotonic() + 10
    while monotonic() < until:
        if predicate():
            return
        sleep(.025)
    raise TimeoutError("expected SQL lock was not observed")


def digest(data):
    return hashlib.sha256(data).hexdigest()


def manifest(port):
    return dict(line.split("|") for line in query(
        port, "SELECT id, sha FROM artifacts ORDER BY id").splitlines())


def verify(port, blobs):
    for key in manifest(port).values():
        p = blobs / key
        if not p.is_file() or digest(p.read_bytes()) != key:
            raise ValueError("missing or corrupt referenced blob")


with TemporaryDirectory(prefix="eco-l08-") as tmp:
    home = Path(tmp)
    clusters = []
    try:
        for port in (SOURCE, TARGET):
            data = home / str(port)
            run("initdb", "-D", data, "-U", "lab", "-A", "trust", "--no-locale")
            clusters.append(data)
            run("pg_ctl", "-D", data, "-l", home / f"db-{port}.log", "-w", "-o",
                f"-h 127.0.0.1 -p {port} -c unix_socket_directories='' "
                "-c dynamic_shared_memory_type=mmap", "start")
        print("postgres", query(SOURCE, "SHOW server_version"))
        live = home / "live-objects"
        archive_blobs = home / "archived-objects"
        live.mkdir()
        archive_blobs.mkdir()

        def put(n):
            payload = f"synthetic-document-{n}\n".encode()
            key = digest(payload)
            staging = live / f"staged-{n}"
            with staging.open("xb") as stream:
                stream.write(payload)
                stream.flush()
                os.fsync(stream.fileno())
            staging.rename(live / key)
            fd = os.open(live, os.O_RDONLY | os.O_DIRECTORY)
            try:
                os.fsync(fd)
            finally:
                os.close(fd)
            query(SOURCE, f"INSERT INTO artifacts VALUES ({n},'{key}')")

        query(SOURCE, "CREATE TABLE artifacts(id integer PRIMARY KEY, sha text NOT NULL);"
              "CREATE TABLE hold_dump(id integer PRIMARY KEY)")
        for i in range(1, 9):
            put(i)
        expected = manifest(SOURCE)

        # A separate session holds an ACCESS EXCLUSIVE lock on an unrelated table.
        # pg_dump has started its transaction and selected tables when it waits here.
        cmd = [BIN / "psql", "-XqAt", "-v", "ON_ERROR_STOP=1", "-p", str(SOURCE)]
        with sp.Popen(cmd, env=ENV, stdin=sp.PIPE, stdout=sp.PIPE, text=True) as holder:
            holder.stdin.write("BEGIN; LOCK TABLE hold_dump IN ACCESS EXCLUSIVE MODE; SELECT 'locked';\n")
            holder.stdin.flush()
            assert holder.stdout.readline().strip() == "locked"
            db_dump = home / "test.dump"
            with sp.Popen([BIN / "pg_dump", "-p", str(SOURCE), "-Fc", "-f", db_dump],
                          env=ENV, text=True, stderr=sp.PIPE) as dump:
                try:
                    wait_for(lambda: query(SOURCE, """SELECT count(*) FROM pg_stat_activity
                       JOIN pg_locks USING (pid)
                       WHERE application_name='pg_dump' AND wait_event_type='Lock'
                       AND NOT granted AND relation='hold_dump'::regclass""") == "1")
                    for i in range(9, 17):
                        put(i)
                    assert len(manifest(SOURCE)) == 16 and dump.poll() is None
                finally:
                    holder.stdin.write("COMMIT;\n\\q\n")
                    holder.stdin.flush()
                    holder.wait(timeout=10)
                _, err = dump.communicate(timeout=20)
                if dump.returncode != 0 or err.strip():
                    raise RuntimeError(f"dump rc={dump.returncode}: {err}")

        start = monotonic()
        run("pg_restore", "-p", TARGET, "--exit-on-error", "--single-transaction",
            "--no-owner", "--dbname", "postgres", db_dump)
        assert manifest(TARGET) == expected
        # Immutable originals must remain available until the archive is sealed.
        for key in manifest(TARGET).values():
            shutil.copyfile(live / key, archive_blobs / key)
        verify(TARGET, archive_blobs)
        first = archive_blobs / expected["1"]
        original = first.read_bytes()
        for tamper in ("corrupt", "missing"):
            first.write_bytes(b"corrupt") if tamper == "corrupt" else first.unlink()
            try:
                verify(TARGET, archive_blobs)
            except ValueError:
                print(f"{tamper}: rejected")
            else:
                raise AssertionError(f"{tamper} accepted")
            first.write_bytes(original)
        verify(TARGET, archive_blobs)
        print(f"at snapshot={len(expected)}; writes committed while blocked=8; "
              f"source={len(manifest(SOURCE))}; restored={len(manifest(TARGET))}; "
              f"archive={db_dump.stat().st_size}B; restore+verification={monotonic()-start:.3f}s")
    finally:
        for data in reversed(clusters):
            if (data / "postmaster.pid").exists():
                run("pg_ctl", "-D", data, "-m", "immediate", "-w", "stop")
