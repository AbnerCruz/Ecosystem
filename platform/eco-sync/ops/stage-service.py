#!/usr/bin/env python3
"""Offline, unprivileged service preparation. Never install a unit, change an account or start a listener."""
import argparse
from contextlib import contextmanager
import fcntl
import json
import os
from pathlib import Path
import re
import runpy
import subprocess
import sys
import tempfile

OPS = Path(__file__).resolve().with_name("numa-ops.py")
ops = runpy.run_path(str(OPS))
ensure, private = ops["ensure"], ops["private"]
SOCKET = "/run/eco-sync.sock"


@contextmanager
def locked(path):
    fd = os.open(private(path), os.O_DIRECTORY | os.O_RDONLY)
    try:
        fcntl.flock(fd, fcntl.LOCK_EX | fcntl.LOCK_NB)
        yield
    finally:
        os.close(fd)


def units(command, writable, group):
    return {
        "eco-sync.socket": f"""[Unit]
Description=Eco Sync for Numa, private edge socket
PartOf=eco-sync.service

[Socket]
ListenStream={SOCKET}
SocketUser=eco-sync
SocketGroup={group}
SocketMode=0660
Backlog=32
Accept=no
RemoveOnStop=yes
Service=eco-sync.service
""",
        "eco-sync.service": f"""[Unit]
Description=Eco Sync for Numa
Requires=eco-sync.socket
After=eco-sync.socket
StartLimitIntervalSec=120
StartLimitBurst=3

[Service]
Type=exec
User=eco-sync
Group=eco-sync
Sockets=eco-sync.socket
ExecStart={command} run-service
ExecStartPost={command} health
UMask=0077
ProtectSystem=strict
ReadWritePaths={writable}
ProtectHome=yes
PrivateTmp=yes
PrivateDevices=yes
PrivateNetwork=yes
RestrictAddressFamilies=AF_UNIX
NoNewPrivileges=yes
CapabilityBoundingSet=
RestrictSUIDSGID=yes
ProtectKernelTunables=yes
ProtectKernelModules=yes
ProtectControlGroups=yes
LimitCORE=0
LimitNOFILE=1024
TasksMax=96
CPUQuota=50%
MemoryHigh=384M
MemoryMax=512M
MemorySwapMax=0
TimeoutStartSec=60
TimeoutStopSec=30
Restart=on-failure
RestartSec=10

[Install]
WantedBy=multi-user.target
""",
    }


def stage(opt):
    ensure(os.geteuid() != 0, "Prepare como conta dedicada sem privilégios")
    ensure(re.fullmatch(r"[a-z_][a-z0-9_-]{0,30}", opt.edge_group)
           and opt.edge_group not in {"root", "eco-sync", "users", "nogroup", "nobody"},
           "É necessário um grupo exclusivo do proxy autorizado")
    for path in (OPS, private(opt.root), private(opt.kit), opt.units):
        ensure(path.is_absolute() and path.resolve() == path and re.fullmatch(r"/[a-zA-Z0-9./_-]+", str(path)),
               "Caminho absoluto de instalação inválido")
    dirs = [opt.kit, opt.root, opt.units]
    ensure(all(not a.is_relative_to(b) for i, a in enumerate(dirs) for j, b in enumerate(dirs) if i != j),
           "Diretórios de revisão, operação e saída precisam ser distintos")
    record = json.loads(ops["checked"](opt.kit / "review.json", opt.pin), object_pairs_hook=ops["unique"])
    ensure(record.get("listen") == "unix:" + SOCKET, "Exigido o socket privado de serviço")
    args = [str(OPS)]
    if opt.selector_sha256 is not None:
        ensure(ops["HEX"].fullmatch(opt.selector_sha256), "Pin do seletor inválido")
        args += ["--selector-sha256", opt.selector_sha256]
    args += [str(opt.root), str(opt.kit), opt.pin]

    def offline(*action):
        subprocess.run([sys.executable, "-I", *args, *action], check=True)

    if opt.prepare_and_migrate is not None:
        offline("prepare", opt.prepare_and_migrate)
        offline("migrate")
    offline("check")
    with locked(opt.root):
        install = private(opt.root / "install")
        marker = install / "current.json"
        if os.path.lexists(opt.root / "recovered"):
            ensure(opt.selector_sha256 is not None, "Pin independente exigido")
        raw = ops["checked"](marker, opt.selector_sha256) if opt.selector_sha256 else ops["regular"](marker).read_bytes()
        state = json.loads(raw, object_pairs_hook=ops["unique"])
        ensure(state["current"] == opt.pin and re.fullmatch("data-[0-9a-f]{32}", state["slot"]),
               "A revisão ativa mudou durante a preparação")
        selected = private(install / state["slot"])
        rendered = units(" ".join(["/usr/bin/python3", "-I", *args]), selected, opt.edge_group)
        if not opt.units.exists():
            with tempfile.TemporaryDirectory(dir=opt.units.parent) as tmp:
                pending = Path(tmp) / "units"
                pending.mkdir(mode=0o700)
                for name, content in rendered.items():
                    (pending / name).write_text(content, encoding="ascii")
                pending.rename(opt.units)
        ensure({p.name for p in private(opt.units).iterdir()} == set(rendered) and all(
            ops["regular"](opt.units / name).read_bytes() == text.encode("ascii") for name, text in rendered.items()),
            "Saída divergente, preserve as unidades anteriores e use um diretório novo")
    print("Unidades preparadas sem instalação, abertura de portas ou concessões.")


if __name__ == "__main__":
    os.umask(0o077)
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path)
    parser.add_argument("kit", type=Path)
    parser.add_argument("pin")
    parser.add_argument("--edge-group", required=True, help="reviewed, dedicated group of the existing TLS edge")
    parser.add_argument("--selector-sha256", help="independent selector pin after host recovery")
    parser.add_argument("--units", type=Path, required=True, help="new or byte-identical private staging directory")
    parser.add_argument("--prepare-and-migrate", metavar="GENERATION", help="explicit initial preparation and migration only")
    try:
        stage(parser.parse_args())
    except (ValueError, OSError, AttributeError, KeyError, TypeError, subprocess.CalledProcessError):
        sys.exit("Preparação recusada. Confira os insumos, a parada para manutenção e a revisão vigente.")
