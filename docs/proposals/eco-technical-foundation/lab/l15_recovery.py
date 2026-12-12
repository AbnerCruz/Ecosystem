"""Recovery-readiness test on disposable PostgreSQL and Keycloak; loopback only."""
import hashlib
import json
import os
import socket
from pathlib import Path
import subprocess as sp
import sys
from tempfile import TemporaryDirectory
from time import monotonic, sleep
from urllib.error import URLError
from contextlib import contextmanager

import l05_oidc as o
import l14_oidc_revocation as fixture

if not __debug__:
    raise SystemExit("run without Python optimization")

BIN, KC = (Path(x).resolve() for x in sys.argv[1:])
ENV = {k: v for k, v in os.environ.items() if not k.startswith(("PG", "KC_"))}
ENV.update(PGHOST="127.0.0.1", PGUSER="lab", PGCONNECT_TIMEOUT="3", LC_ALL="C")
SOURCE, TARGET = 17631, 17632


def pg(tool, *args):
    return sp.run([BIN / tool, *map(str, args)], env=ENV, check=True,
                  text=True, capture_output=True, timeout=60).stdout.strip()


def sql(port, db, query):
    return pg("psql", "-XqAt", "-v", "ON_ERROR_STOP=1", "-p", port, "-d", db, "-c", query)


def wait(predicate, seconds):
    limit = monotonic() + seconds
    while monotonic() < limit:
        try:
            r = predicate()
        except (ConnectionError, URLError, TimeoutError):
            r = False
        if r:
            return r
        sleep(.25)
    raise TimeoutError("expected disposable service did not become ready")


@contextmanager
def keycloak(port, log, *, seed=False):
    with log.open("wb") as stream:
        p = sp.Popen([KC / "bin/kc.sh", "start-dev", "--db=postgres",
                      f"--db-url=jdbc:postgresql://127.0.0.1:{port}/lab_idp",
                      "--db-username=lab", "--db-password=synthetic-l15-local-only",
                      "--http-host=127.0.0.1", "--http-port=17610",
                      *(["--import-realm"] if seed else [])],
                     env=ENV, stdout=stream, stderr=sp.STDOUT)
        try:
            def ready():
                if p.poll() is not None:
                    raise RuntimeError("disposable Keycloak stopped")
                if "Listening on: http://127.0.0.1:17610" not in log.read_text(errors="replace"):
                    return False
                assert o.BASE.startswith("http://127.0.0.1:")
                status, _, body = o.req(o.BASE + "/.well-known/openid-configuration")
                return json.loads(body) if status == 200 else False
            yield wait(ready, 95)
        except Exception:
            print(log.read_text(errors="replace")[-3600:], file=sys.stderr)
            raise
        finally:
            p.terminate()
            try:
                p.wait(timeout=15)
            except sp.TimeoutExpired:
                p.kill()
                p.wait(timeout=10)


def freshly_authenticated(config):
    # The helper clears its synthetic browser cookie jar and submits credentials anew.
    # No access/refresh token or cookie is carried from one service to another.
    assert config["issuer"] == o.BASE
    tokens = fixture.login(config)
    status, _, body = o.req(config["jwks_uri"])
    assert status == 200
    jwks = json.loads(body)["keys"]
    claims = o.verify(tokens["access_token"], jwks, o.BASE, fixture.AUDIENCE)
    return claims["sub"]


def archive(port, db, file):
    pg("pg_dump", "-p", port, "-d", db, "-Fc", "-f", file)
    return hashlib.sha256(file.read_bytes()).hexdigest()


def restore(port, db, file, digest):
    assert hashlib.sha256(file.read_bytes()).hexdigest() == digest
    sql(port, "postgres", f"CREATE DATABASE {db}")
    pg("pg_restore", "--exit-on-error", "-p", port, "-d", db, file)


def reconcile_gate(db, required, *, identity_trusted=True, presented_epoch=2):
    """Test oracle, not product service or authenticated recovery manifest."""
    if required is None or not identity_trusted or presented_epoch != 2:
        return "quarantined"
    position = int(sql(TARGET, db, "SELECT max(seq) FROM decisions"))
    if position < required:
        return "quarantined"
    return sql(TARGET, db, "SELECT mode FROM decisions ORDER BY seq DESC LIMIT 1")


def main():
    for port in (SOURCE, TARGET, 17610):
        with socket.socket() as guard:
            guard.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
            guard.bind(("127.0.0.1", port))
    with TemporaryDirectory(prefix="eco-l15-recovery-") as tmp:
        root = Path(tmp)
        realm = KC / "data/import/eco-lab.json"
        assert not realm.exists(), "use only a freshly extracted Keycloak archive"
        realm.parent.mkdir(parents=True, exist_ok=True)
        fixture.realm(realm)
        clusters = []
        try:
            for port in (SOURCE, TARGET):
                datadir = root / str(port)
                pg("initdb", "-D", datadir, "-U", "lab", "-A", "trust", "--no-locale")
                clusters.append(datadir)
                pg("pg_ctl", "-D", datadir, "-l", root / f"db-{port}.log", "-w",
                   "-o", f"-h 127.0.0.1 -p {port} -c unix_socket_directories='' "
                   "-c dynamic_shared_memory_type=mmap", "start")
            assert "17.12" in sql(SOURCE, "postgres", "SHOW server_version")
            system_id = "SELECT system_identifier FROM pg_control_system()"
            assert sql(SOURCE, "postgres", system_id) != sql(TARGET, "postgres", system_id)
            sql(SOURCE, "postgres", "CREATE DATABASE lab_idp")
            sql(SOURCE, "postgres", "CREATE DATABASE authority")
            sql(SOURCE, "authority",
                "CREATE TABLE decisions(seq int PRIMARY KEY, mode text NOT NULL);"
                "INSERT INTO decisions VALUES (1,'eligible')")
            # Independent minimum in the fixture, never included in either dump.
            # In production this needs authenticated evidence in another failure domain.
            minimum = root / "independent-checkpoint"
            older = root / "older.dump"
            newer = root / "newer.dump"
            old_hash = archive(SOURCE, "authority", older)
            sql(SOURCE, "authority", "INSERT INTO decisions VALUES(2,'revoked')")
            minimum.write_text("2\n")
            new_hash = archive(SOURCE, "authority", newer)
            with keycloak(SOURCE, root / "keycloak-source.log", seed=True) as config:
                original = freshly_authenticated(config)
            id_archive = root / "identity.dump"
            identity_hash = archive(SOURCE, "lab_idp", id_archive)
            pg("pg_ctl", "-D", root / str(SOURCE), "-m", "fast", "-w", "stop")
            clusters.remove(root / str(SOURCE))

            restore(TARGET, "lab_idp", id_archive, identity_hash)
            # Do not reimport the realm; the second service consumes only the archive.
            realm.unlink()
            restore(TARGET, "old_authority", older, old_hash)
            restore(TARGET, "new_authority", newer, new_hash)
            required = int(minimum.read_text())
            with keycloak(TARGET, root / "keycloak-restored.log") as config:
                assert freshly_authenticated(config) == original
                assert reconcile_gate("old_authority", required) == "quarantined"
                assert reconcile_gate("new_authority", required) == "revoked"
            print("PASS fresh OIDC login on restored Keycloak/PostgreSQL preserved fixture subject")
            print("PASS valid older archive quarantined despite fresh identity; current decision remains revoked")
            assert reconcile_gate("new_authority", None) == "quarantined"
            assert reconcile_gate("new_authority", required, identity_trusted=False) == "quarantined"
            assert reconcile_gate("new_authority", required, presented_epoch=1) == "quarantined"
            print("PASS missing checkpoint, untrusted identity and prior epoch all fail closed")
            pg("pg_ctl", "-D", root / str(TARGET), "-l", root / f"db-{TARGET}.log", "-m", "fast", "-w", "restart")
            assert reconcile_gate("old_authority", int(minimum.read_text())) == "quarantined"
            assert reconcile_gate("new_authority", int(minimum.read_text())) == "revoked"
            print("PASS the restored database restart does not clear quarantine or revocation")
            sql(TARGET, "new_authority", "INSERT INTO decisions VALUES(3,'eligible')")
            assert reconcile_gate("new_authority", 3) == "eligible"
            print("PASS explicit authoritative decision in current epoch allows positive control")
        finally:
            realm.unlink(missing_ok=True)
            for data in reversed(clusters):
                pg("pg_ctl", "-D", data, "-m", "immediate", "-w", "stop")


if __name__ == "__main__":
    main()
