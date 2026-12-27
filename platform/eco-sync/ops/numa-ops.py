#!/usr/bin/env python3
"""Pinned Eco Sync staging, offline maintenance and opt-in Unix socket service. No public listener."""
import argparse
from contextlib import nullcontext
from http.client import HTTPConnection, HTTPException
import socket
from urllib.parse import urlsplit
import fcntl
import hashlib
import json
import os
from pathlib import Path
import re
import runpy
import shutil
import stat
import subprocess
import sys
from uuid import uuid4
import tarfile
import tempfile

TOOLS = Path(__file__).resolve().parents[1] / "tools"
PROFILE = TOOLS / "provision-numa-client.py"
BETA = TOOLS.parents[2] / "apps/urbe/tools/urbe-dev.certificate.sha256"
APP = "Ecosystem.Sync.Server"
ARCHIVE = "eco-sync-linux-x64.tar.gz"
NAMES = ("NumaAndroid.profile", "NumaSync.profile", "public.jwks.json", ARCHIVE)
CHILD_ENV = {"PATH": "/usr/bin:/bin", "DOTNET_EnableDiagnostics": "0", "LANG": "C"}
HEX = re.compile("[a-f0-9]{64}")
GEN = re.compile("[A-Za-z0-9._:-]{1,64}")


def ensure(condition, message):
    if not condition:
        raise ValueError(message)


def unique(items):
    result = dict(items)
    ensure(len(items) == len(result), "Campo duplicado")
    return result


def digest(raw):
    return hashlib.sha256(raw).hexdigest()


def private(path):
    attrs = path.lstat()
    ensure(path.is_absolute() and path.resolve() == path and stat.S_ISDIR(attrs.st_mode)
           and attrs.st_uid == os.geteuid() and not attrs.st_mode & 0o077,
           "Diretório privado absoluto do operador exigido")
    return path


def regular(path, limit=65536):
    attrs = path.lstat()
    ensure(stat.S_ISREG(attrs.st_mode) and 0 < attrs.st_size <= limit, "Arquivo ausente, irregular ou grande demais")
    return path


def checked(path, sha):
    raw = regular(path).read_bytes()
    ensure(digest(raw) == sha, "Digest do registro divergente")
    return raw


def inputs(folder, pin):
    private(folder)
    record = json.loads(checked(folder / "review.json", pin), object_pairs_hook=unique)
    ensure(set(record) == {*NAMES, "listen"} and all(HEX.fullmatch(record[name]) for name in NAMES),
           "Revisão incompleta")
    listen = re.fullmatch(r"http://127\.0\.0\.1:([1-9][0-9]{3,4})", record["listen"])
    if record["listen"].startswith("unix:"):
        path = Path(record["listen"][5:])
        ensure(path.is_absolute() and path.resolve() == path and str(path) == record["listen"][5:]
               and len(str(path)) <= 107 and re.fullmatch(r"/[A-Za-z0-9_./-]+[.]sock", str(path)),
               "Caminho de socket Unix inválido")
    else:
        ensure(listen and 1024 <= int(listen[1]) <= 65535, "Forneça uma única porta loopback autorizada")
    android, sync, keys = (regular(folder / name) for name in NAMES[:3])
    subprocess.run([sys.executable, "-I", PROFILE, "release-profile", android, "--sha256",
                    record[android.name], "--beta-certificate", BETA],
                   check=True, stdout=subprocess.DEVNULL, env=CHILD_ENV)
    registration = runpy.run_path(str(PROFILE))
    try:
        _, fields, (_, client, audience, _) = registration["read_profile"](android, record[android.name])
        origin, instance = registration["read_sync_profile"](sync, record[sync.name])
    except registration["Refused"] as error:
        raise ValueError("Perfis recusados") from error
    public_bytes = checked(keys, record[keys.name])
    jwks = json.loads(public_bytes, object_pairs_hook=unique)
    ensure(set(jwks) == {"keys"} and isinstance(jwks["keys"], list) and 1 <= len(jwks["keys"]) <= 16
           and all({"kty", "kid", "n", "e"} <= set(k) <= {"kty", "kid", "n", "e", "alg", "use"}
                   and k["kty"] == "RSA" and k.get("alg", "RS256") == "RS256" and k.get("use", "sig") == "sig"
                   for k in jwks["keys"]), "Somente o conjunto público de verificação é aceito")
    # Feed check and startup the exact bytes pinned above, even across a rotation on disk.
    temporary = os.memfd_create("sync-public-jwks", os.MFD_CLOEXEC)
    try:
        ensure(os.write(temporary, public_bytes) == len(public_bytes), "Cópia incompleta das chaves públicas")
        os.fchmod(temporary, 0o400)
        fd = os.open(f"/proc/self/fd/{temporary}", os.O_RDONLY)
    finally:
        os.close(temporary)
    return record, [fields[2], audience, client, origin, instance], fd


def sync_directory(path):
    fd = os.open(path, os.O_RDONLY | os.O_DIRECTORY)
    try:
        os.fsync(fd)
    finally:
        os.close(fd)


def sync_store(data, namespace):
    db = private(data / namespace)
    for name in ("authorization.db", "history.db"):
        with regular(db / name, (1 << 63) - 1).open("rb") as f:
            os.fsync(f.fileno())
    sync_directory(db)
    sync_directory(data)


def stage(folder, root, archive_sha):
    """Verify the pinned archive first. Never merge files into an existing release."""
    target = root / ("bin-" + archive_sha)
    existing = target.exists()
    if existing:
        private(target)
    with regular(folder / ARCHIVE, 256 << 20).open("rb") as payload:
        ensure(hashlib.file_digest(payload, "sha256").hexdigest() == archive_sha, "Arquivo de serviço divergente")
        payload.seek(0)
        # A running service has a read-only installation except for the selected data slot.
        work = nullcontext() if existing else tempfile.TemporaryDirectory(dir=root)
        with work as scratch, tarfile.open(fileobj=payload, mode="r|gz") as tar:
            slot = target if existing else Path(scratch) / "bin"
            if not existing:
                slot.mkdir()
            seen = set()
            for entry in tar:
                if entry.isdir() and entry.name in (".", "./"):
                    continue
                name = entry.name.removeprefix("./")
                ensure(entry.isfile() and re.fullmatch("[A-Za-z0-9][A-Za-z0-9._+-]*", name)
                       and name not in seen, "Membro de pacote inválido")
                seen.add(name)
                path = slot / name
                with tar.extractfile(entry) as incoming:
                    if existing:
                        with regular(path, 256 << 20).open("rb") as current:
                            ensure(hashlib.file_digest(current, "sha256").digest()
                                   == hashlib.file_digest(incoming, "sha256").digest(), "Instalação divergente")
                    else:
                        with path.open("xb") as out:
                            shutil.copyfileobj(incoming, out)
                            os.fchmod(out.fileno(), 0o700 if name == APP else 0o600)
                            out.flush()
                            os.fsync(out.fileno())
            ensure({APP, "libcoreclr.so", "libhostfxr.so", "libe_sqlite3.so"} <= seen
                   and seen == {item.name for item in slot.iterdir()}
                   and os.access(slot / APP, os.X_OK), "Conjunto de execução incompleto ou alterado")
            if not existing:
                sync_directory(slot)
                slot.rename(target)
                sync_directory(root)
    return target / APP


def write_state(root, state):
    with tempfile.TemporaryDirectory(dir=root) as tmp:
        path = Path(tmp) / "next"
        with path.open("x") as f:
            json.dump(state, f, sort_keys=True)
            f.flush()
            os.fsync(f.fileno())
        sync_directory(root)
        path.replace(root / "current.json")
        sync_directory(root)


def run(binary, *arguments, inherit=()):
    subprocess.run([binary, *arguments], env=CHILD_ENV, cwd=binary.parent, check=True, pass_fds=inherit)


def verify_socket(path):
    target = Path(path)
    parent = target.parent.stat()
    entry = target.lstat()
    ensure(target.resolve() == target and parent.st_uid in (0, os.geteuid()) and not parent.st_mode & 0o022
           and stat.S_ISSOCK(entry.st_mode) and entry.st_uid == os.geteuid()
           and stat.S_IMODE(entry.st_mode) in (0o600, 0o660), "Socket fora do perímetro autorizado")


def inherited_socket(path):
    ensure(os.environ.get("LISTEN_PID") == str(os.getpid()) and os.environ.get("LISTEN_FDS") == "1",
           "É necessário um único socket do gerenciador")
    verify_socket(path)
    with socket.socket(fileno=os.dup(3)) as listener:
        ensure(listener.family == socket.AF_UNIX and listener.type == socket.SOCK_STREAM
               and listener.getsockopt(socket.SOL_SOCKET, socket.SO_ACCEPTCONN)
               and listener.getsockname() == path, "Descritor de serviço divergente")
    os.set_inheritable(3, True)
    return {"LISTEN_PID": str(os.getpid()), "LISTEN_FDS": "1"}


def health(path, origin):
    verify_socket(path)
    authority = urlsplit(origin).netloc
    for route, status in (("/health/live", 200), ("/health/ready", 200),
                          ("/eco-sync/v1/info", 200), ("/eco-sync/v1/me/vault", 401)):
        with socket.socket(socket.AF_UNIX, socket.SOCK_STREAM) as channel:
            channel.settimeout(15)
            channel.connect(path)
            http = HTTPConnection(authority, timeout=15)
            http.sock = channel
            try:
                http.request("GET", route,
                             headers={"Host": authority, "X-Forwarded-Proto": "https", "Connection": "close"})
                response = http.getresponse()
                ensure(response.status == status and response.getheader("Cache-Control") == "no-store",
                       "Resposta inesperada no socket do Numa")
                payload = json.loads(response.read(4096), object_pairs_hook=unique)
                if route in ("/health/live", "/health/ready"):
                    ensure(payload == {"status": route.rsplit("/", 1)[1]}, "Sonda operacional inesperada")
                elif route == "/eco-sync/v1/info":
                    ensure(payload.get("contract") == "eco-sync" and payload.get("version") == "1.0",
                           "Contrato inesperado")
                else:
                    ensure(response.getheader("WWW-Authenticate") == "Bearer" and "error" in payload,
                           "Descoberta sem autenticação")
            finally:
                http.close()
    print("Eco Sync 1.0 vivo e pronto no socket privado. Descoberta anônima recusada.")


def isolated(*dirs):
    ensure(all(not a.is_relative_to(b) for i, a in enumerate(dirs) for j, b in enumerate(dirs) if i != j),
           "Separe instalação, kit, cópia, recibo, autoridade e autorização de recuperação")


def file_hash(path):
    with regular(path, (1 << 63) - 1).open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def copy_verified(source, target, sha):
    with regular(source, (1 << 63) - 1).open("rb") as src, target.open("xb") as dst:
        shutil.copyfileobj(src, dst)
        dst.flush()
        os.fsync(dst.fileno())
    ensure(file_hash(target) == sha, "Cópia divergente")


def selector(raw, pair):
    state = json.loads(raw, object_pairs_hook=unique)
    ensure(set(state) == {"profiles", "current", "previous", "slot", "generation", "used", "namespace"}
           and state["profiles"] == pair and HEX.fullmatch(state["current"])
           and (state["previous"] is None or HEX.fullmatch(state["previous"]))
           and re.fullmatch("[0-9A-F]{64}", state["namespace"])
           and re.fullmatch("data-[0-9a-f]{32}", state["slot"]) and isinstance(state["used"], list)
           and state["used"][-1:] == [state["generation"]] and all(GEN.fullmatch(g) for g in state["used"])
           and len(set(state["used"])) == len(state["used"]), "Seletor ou registro de gerações inválido")
    return state


def export_authority(data, state, receipt, target):
    # Exclusive offline lock, numa-check and verify-backup already held/passed.
    # No history or IdP credentials accompany the current authorization snapshot.
    source = data / state["namespace"] / "authorization.db"
    ensure(not os.path.lexists(target), "Destino da autoridade ocupado")
    with tempfile.TemporaryDirectory(dir=target.parent) as tmp:
        pending = Path(tmp) / "checkpoint"
        pending.mkdir()
        sha = file_hash(source)
        copy_verified(source, pending / source.name, sha)
        record = dict(format="numa-authority-1", selector=state, authorizationSha256=sha,
                      receiptSha256=file_hash(receipt))
        with (pending / "checkpoint.json").open("x") as stream:
            json.dump(record, stream, sort_keys=True)
            stream.flush()
            os.fsync(stream.fileno())
        sync_directory(pending)
        pending.rename(target)
        sync_directory(target.parent)
    print("checkpoint_sha256=" + file_hash(target / "checkpoint.json"))


def recover_host(destination, folder, pin, record, identity, keys, pair, args):
    # No fallback to a receipt, a backup or a checksum supplied by the lost host.
    # The custodian presents its independently pinned, current, single-use decision.
    ensure(len(args) == 6 and not any(destination.iterdir()), "Recuperação exige raiz vazia")
    backup, receipt, checkpoint, witness, idp = map(Path, args[:5])
    isolated(destination, folder, private(backup.parent), private(receipt.parent), private(checkpoint.parent),
             private(witness.parent), private(idp.parent))
    private(backup)
    private(checkpoint)
    custody = os.open(witness.parent, os.O_RDONLY | os.O_DIRECTORY)
    fcntl.flock(custody, fcntl.LOCK_EX | fcntl.LOCK_NB)
    ensure(witness.name == "current.json" and HEX.fullmatch(args[5]), "Falta decisão da custódia vigente")
    approval = json.loads(checked(witness, args[5]), object_pairs_hook=unique)
    ensure(set(approval) == {"format", "checkpointSha256", "identityReceiptSha256", "nextGeneration"}
           and approval["format"] == "numa-recovery-1" and HEX.fullmatch(approval["checkpointSha256"])
           and HEX.fullmatch(approval["identityReceiptSha256"]),
           "Identidade ou autorização de recuperação divergente")
    identity_record = json.loads(checked(idp, approval["identityReceiptSha256"]), object_pairs_hook=unique)
    ensure(set(identity_record) == {"format", "issuer", "instance", "jwksSha256", "recoverySha256",
                                    "subjectsPreserved", "withdrawalsCurrent"}
           and identity_record["format"] == "numa-identity-continuity-1"
           and identity_record["issuer"] == identity[0] and identity_record["instance"] == identity[4]
           and identity_record["jwksSha256"] == record["public.jwks.json"]
           and HEX.fullmatch(identity_record["recoverySha256"])
           and identity_record["subjectsPreserved"] is True and identity_record["withdrawalsCurrent"] is True,
           "Continuidade da Conta Abi não confirmada pela custódia")
    stamp = approval["checkpointSha256"]
    current = json.loads(checked(checkpoint / "checkpoint.json", stamp), object_pairs_hook=unique)
    ensure(set(current) == {"format", "selector", "authorizationSha256", "receiptSha256"}
           and current["format"] == "numa-authority-1" and file_hash(receipt) == current["receiptSha256"],
           "Recibo ou autoridade de recuperação divergente")
    state = selector(json.dumps(current["selector"]), pair)
    generation = approval["nextGeneration"]
    authority = checkpoint / "authorization.db"
    ensure(state["current"] == pin and GEN.fullmatch(generation) and generation not in state["used"]
           and file_hash(authority) == current["authorizationSha256"]
           and {p.name for p in checkpoint.iterdir()} == {"checkpoint.json", authority.name},
           "Geração, revisão ou base de autorização incompatível")
    # The receipt is bound to the original absolute path. Do not rewrite it or
    # transplant a different namespace. This directory never has a live selector.
    root = destination / "install"
    source = root / state["slot"]
    db = source / state["namespace"]
    ensure(json.loads(regular(receipt).read_bytes(), object_pairs_hook=unique)["sourceDirectory"] == str(db),
           "Recrie o caminho absoluto de origem em volume novo")
    used = witness.parent / ("used-" + stamp)
    reserved = witness.parent / ("generation-" + digest(generation.encode()))
    ensure(not os.path.lexists(used) and not os.path.lexists(reserved), "Autorização consumida")
    with tempfile.TemporaryDirectory(dir=destination) as tmp:
        staged = Path(tmp) / "next"
        staged.mkdir()
        binary = stage(folder, staged, record[ARCHIVE])
        vault = ("numa-vault", source, *identity[:2])
        pending = staged / ("data-" + uuid4().hex)
        pending.mkdir()
        # Rehydrate only under the empty root and only for the original operator command.
        # The temporary pair is never selected or served, even if the process is killed.
        root.mkdir()
        try:
            db.mkdir(parents=True)
            run(binary, *vault, "verify-backup", backup, receipt)
            copy_verified(authority, db / "authorization.db", current["authorizationSha256"])
            history = backup / "eco-sync.db"
            copy_verified(history, db / "history.db", file_hash(history))
            run(binary, "numa-check", source, *identity, state["generation"],
                f"/proc/self/fd/{keys}", record["listen"], inherit=(keys,))
            run(binary, *vault, "restore", backup, receipt, pending, state["generation"], generation)
        finally:
            root.rename(Path(tmp) / "unselected")
        run(binary, "numa-check", pending, *identity, generation,
            f"/proc/self/fd/{keys}", record["listen"], inherit=(keys,))
        sync_store(pending, state["namespace"])
        state.update(generation=generation, used=state["used"] + [generation], slot=pending.name)
        write_state(staged, state)
        seal = file_hash(staged / "current.json")
        # Persist the one-use reservation outside the host before exposing the selector.
        # On interruption never discard the reservation or retry an uncertain decision.
        checked(witness, args[5])
        checked(idp, approval["identityReceiptSha256"])
        reserved.mkdir()
        sync_directory(witness.parent)
        used.mkdir()
        write_state(used, dict(approval=args[5], selectorSha256=seal, generation=generation))
        sync_directory(witness.parent)
        (destination / "recovered").mkdir()
        sync_directory(destination)
        staged.rename(root)
        sync_directory(destination)
    print("Recuperação offline. Serviço parado. Confira o recibo externo antes de iniciar.")
    print("selector_sha256=" + seal)


def operate(destination, folder, pin, action, args, selector_pin=None):
    ensure(os.geteuid() != 0, "Use a conta de serviço sem privilégios")
    ensure(not any(k.startswith("ECO_SYNC_") and v for k, v in os.environ.items()),
           "Remova a configuração ambiente antes de usar a composição explícita")
    record, identity, keys = inputs(folder, pin)
    service = record["listen"].startswith("unix:")
    running = action in ("run-lab", "run-service")
    if running or action == "health":
        ensure(not args and service == (action != "run-lab"), "Perfil de transporte incorreto")
    lock = os.open(private(destination), os.O_RDONLY | os.O_DIRECTORY)
    # Revoking an existing grant must not require taking the service down. The server
    # serializes these reductions with pushes in the authorization database.
    online = running or action in ("health", "revoke", "grant-revoke")
    fcntl.flock(lock, (fcntl.LOCK_SH if online else fcntl.LOCK_EX) | fcntl.LOCK_NB)
    root = destination / "install"
    pair = [record[name] for name in NAMES[:2]]
    if action == "recover-host":
        ensure(selector_pin is None, "Destino de recuperação deve ser novo")
        recover_host(destination, folder, pin, record, identity, keys, pair, args)
        return
    if action in ("backup", "verify-backup", "select", "rollback", "restore", "export-authority"):
        paths = args[1:] if action in ("select", "rollback") else args[:2]
        ensure(len(paths) == 2, "Forneça a cópia e o recibo")
        backup, receipt = [private(Path(value).parent) for value in paths]
        ensure(backup != receipt and not any(path.is_relative_to(destination) for path in (backup, receipt)),
               "Custódia separada da instalação e do recibo exigida")
    if not root.exists():
        ensure(selector_pin is None and action == "prepare" and len(args) == 1 and GEN.fullmatch(args[0]) and not any(destination.iterdir()),
               "Primeira preparação exige uma raiz vazia e uma geração externa")
        with tempfile.TemporaryDirectory(dir=destination) as tmp:
            staged = Path(tmp) / "next"
            staged.mkdir()
            binary = stage(folder, staged, record[ARCHIVE])
            data = staged / ("data-" + uuid4().hex)
            data.mkdir()
            run(binary, "numa-vault", data, *identity[:2], "prepare")
            namespace, = data.iterdir()
            sync_store(data, namespace.name)
            write_state(staged, dict(profiles=pair, current=pin, previous=None, slot=data.name,
                                     generation=args[0], used=[args[0]], namespace=namespace.name))
            staged.rename(root)
        os.fsync(lock)
        return
    marker = private(root) / "current.json"
    if os.path.lexists(destination / "recovered"):
        ensure(selector_pin is not None, "Exigido o pin do seletor em custódia independente")
    raw = checked(marker, selector_pin) if selector_pin is not None else regular(marker).read_bytes()
    state = selector(raw, pair)
    ensure(pin == state["current"] or action in ("select", "rollback"), "Revisão inativa")
    data = private(root / state["slot"])
    live = private(data / state["namespace"])
    for name in ("authorization.db", "history.db"):
        regular(live / name, (1 << 63) - 1)
    if action == "health":
        health(record["listen"][5:], identity[3])
        return
    if action == "run-service":
        private(root / ("bin-" + record[ARCHIVE]))
    binary = stage(folder, root, record[ARCHIVE])

    def vault(*operation):
        run(binary, "numa-vault", data, *identity[:2], *operation)

    def host(path, generation):
        return [path, *identity, generation, f"/proc/self/fd/{keys}", record["listen"]]

    if action == "prepare":
        ensure(args == [state["generation"]], "A geração da instalação é imutável")
        vault("prepare")
    elif action == "export-authority":
        ensure(len(args) == 3, "Forneça cópia, recibo e novo destino privado")
        target = Path(args[2])
        isolated(destination, folder, backup, receipt, private(target.parent))
        run(binary, "numa-check", *host(data, state["generation"]), inherit=(keys,))
        vault("verify-backup", *args[:2])
        export_authority(data, state, Path(args[1]), target)
    elif action in ("select", "rollback"):
        ensure(len(args) == 3 and args[0] == state["current"] and pin != state["current"],
               "Forneça revisão vigente, cópia e recibo antes de trocar o binário")
        if action == "rollback":
            ensure(pin == state["previous"], "Somente a revisão anterior pode ser restaurada")
        run(binary, "numa-check", *host(data, state["generation"]), inherit=(keys,))
        vault("backup", *args[1:])
        vault("verify-backup", *args[1:])
        state.update(previous=state["current"], current=pin)
        write_state(root, state)
        print("Revisão selecionada offline. Mesma base, geração e revogações.")
    elif action == "restore":
        ensure(len(args) == 3 and GEN.fullmatch(args[2]), "Forneça cópia, recibo e geração inédita")
        ensure(args[2] not in state["used"], "A geração já foi usada")
        # A crash between data rename and pointer replacement leaves an unselected slot.
        # Never trust or remove that slot on retry. Only committed generations are reserved.
        new_data = root / ("data-" + uuid4().hex)
        with tempfile.TemporaryDirectory(dir=root) as tmp:
            pending = Path(tmp) / "next"
            pending.mkdir()
            vault("restore", args[0], args[1], pending, state["generation"], args[2])
            run(binary, "numa-check", *host(pending, args[2]), inherit=(keys,))
            sync_store(pending, state["namespace"])
            pending.rename(new_data)
        state.update(generation=args[2], used=state["used"] + [args[2]], slot=new_data.name)
        write_state(root, state)
        print("Cópia verificada e selecionada offline. Serviço parado. Reconciliação necessária.")
    elif running or action == "check":
        ensure(not args, "Argumentos inesperados")
        if running:
            instance = os.open(root, os.O_RDONLY | os.O_DIRECTORY)
            fcntl.flock(instance, fcntl.LOCK_EX | fcntl.LOCK_NB)
            os.set_inheritable(instance, True)
        values = host(data, state["generation"])
        run(binary, "numa-check", *values, inherit=(keys,))
        if running:
            os.chdir(binary.parent)
            os.set_inheritable(lock, True)
            os.set_inheritable(keys, True)
            transport = inherited_socket(record["listen"][5:]) if service else {}
            mode = "numa-service" if service else "numa-lab"
            os.execve(binary, [binary, mode, *values], CHILD_ENV | transport)
    else:
        if action in ("owner-assign", "grant-rw", "bind"):
            run(binary, "numa-check", *host(data, state["generation"]), inherit=(keys,))
        vault(action, *args)
    os.fsync(lock)
    if selector_pin is not None and action in ("select", "rollback", "restore"):
        print("selector_sha256=" + file_hash(marker))


if __name__ == "__main__":
    os.umask(0o077)
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--selector-sha256", help="selector pin from independent custody after host loss")
    cli.add_argument("root", type=Path, help="absolute, owner-only destination")
    cli.add_argument("folder", type=Path, help="absolute, owner-only reviewed kit")
    cli.add_argument("sha256", help="independently pinned SHA-256 of review.json")
    cli.add_argument("action", choices=["prepare", "migrate", "check", "owner-assign", "grant-rw",
        "grant-revoke", "bind", "revoke", "export-authority", "recover-host", "backup", "verify-backup", "restore", "select", "rollback", "run-lab", "run-service", "health"])
    cli.add_argument("args", nargs=argparse.REMAINDER)
    opt = cli.parse_args()
    try:
        operate(opt.root, opt.folder, opt.sha256, opt.action, opt.args, opt.selector_sha256)
    except BlockingIOError:
        sys.exit("Instância em uso. Pare o processo antes da manutenção.")
    except (ValueError, OSError, KeyError, AttributeError, TypeError, HTTPException, subprocess.CalledProcessError, tarfile.TarError, EOFError):
        sys.exit("Operação recusada. Confira revisão, diretórios, compatibilidade e estado da instância.")
