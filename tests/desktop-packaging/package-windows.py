#!/usr/bin/env python3
"""Build an unsigned Numa Windows x64 lab ZIP. No install or publishing."""
import argparse
import hashlib
import os
from pathlib import Path
import shutil
import stat
import struct
import subprocess
import time
import zipfile


RID = "win-x64"
ASSET = "Numa-Windows-x64.zip"
CHECKSUM = "SHA256SUMS-Windows.txt"
PROJECT = "src/Urbe.Desktop/Urbe.Desktop.csproj"


def run(*args, cwd, capture=False):
    return subprocess.run(args, cwd=cwd, check=True, text=True,
                          stdout=subprocess.PIPE if capture else None).stdout


def require_x64_executable(executable):
    # Microsoft PE format: DOS stub points to COFF signature via e_lfanew.
    # This validates executable architecture, not trust or Windows compatibility.
    message = "o publish não gerou Urbe.exe no formato executável PE x64"
    if not executable.is_file():
        raise ValueError(message)
    with executable.open("rb") as stream:
        dos = stream.read(64)
        if len(dos) != 64 or dos[:2] != b"MZ":
            raise ValueError(message)
        stream.seek(struct.unpack_from("<I", dos, 0x3C)[0])
        coff = stream.read(26)
    if len(coff) != 26 or coff[:4] != b"PE\x00\x00":
        raise ValueError(message)
    machine, = struct.unpack_from("<H", coff, 4)
    characteristics, = struct.unpack_from("<H", coff, 22)
    magic, = struct.unpack_from("<H", coff, 24)
    if not (machine == 0x8664 and magic == 0x20B
            and characteristics & 0x0002 and not characteristics & 0x2000):
        raise ValueError(message)


def deterministic_zip(source, archive, epoch):
    # ZIP stores DOS timestamps without timezone, with a 1980..2107 range and
    # 2-second granularity. Use commit time (UTC), not filesystem mtimes.
    timestamp = time.gmtime(max(315532800, min(epoch, 4354819198)))[:6]
    entries = sorted(source.rglob("*"), key=lambda p: p.relative_to(source).as_posix())
    if any(entry.is_symlink() for entry in entries):
        raise ValueError("o publish contém link simbólico")
    with zipfile.ZipFile(archive, "x") as package:
        for entry in entries:
            if not entry.is_file():
                continue
            info = zipfile.ZipInfo(entry.relative_to(source).as_posix(), timestamp)
            info.create_system = 3  # Stable output on Windows and POSIX.
            info.external_attr = (stat.S_IFREG | 0o644) << 16
            info.compress_type = zipfile.ZIP_DEFLATED
            info.file_size = entry.stat().st_size
            with entry.open("rb") as payload, package.open(info, "w") as output:
                shutil.copyfileobj(payload, output)


def reserve_build_root(build_root, repo):
    if build_root is None:
        raise ValueError("indique uma raiz de build canônica e descartável")
    build_root = Path(build_root).absolute()
    repo = Path(repo).resolve()
    if build_root.resolve() == repo or repo in build_root.resolve().parents:
        raise ValueError("a raiz de build deve ficar fora do checkout")
    if os.path.lexists(build_root):
        raise ValueError(f"a raiz de build já existe: {build_root}")
    if not build_root.parent.is_dir():
        raise ValueError("a pasta que receberá a raiz de build deve existir")
    build_root.mkdir()
    return build_root


def package(destination, checkout=None, build_root=None):
    destination = Path(destination).absolute()
    if os.path.lexists(destination):
        raise ValueError(f"a saída já existe: {destination}")
    if not destination.parent.is_dir():
        raise ValueError("a pasta que receberá a saída deve existir")
    if checkout is None:
        raise ValueError("indique um checkout explícito da candidata do Numa Dinâmico")
    checkout = Path(checkout).resolve()
    repo = Path(run("git", "rev-parse", "--show-toplevel", cwd=checkout, capture=True).strip())
    if checkout != repo:
        raise ValueError("indique a raiz do checkout Git")
    project_root = repo / "apps/urbe/csharp"
    if not (project_root / PROJECT).is_file():
        raise ValueError("projeto desktop do Numa ausente neste checkout")

    def assert_clean():
        if run("git", "status", "--porcelain", "--untracked-files=all",
               cwd=repo, capture=True):
            raise ValueError("use um checkout sem mudanças ou arquivos não rastreados")

    assert_clean()
    commit = run("git", "rev-parse", "HEAD", cwd=repo, capture=True).strip()
    epoch = int(run("git", "show", "-s", "--format=%ct", commit,
                    cwd=repo, capture=True))
    sdk = run("dotnet", "--version", cwd=project_root, capture=True).strip()
    work = reserve_build_root(build_root, repo)
    try:
        build = work / "build"
        published = work / "publish"
        run("dotnet", "publish", PROJECT, "-c", "Release", "-r", RID,
            "--self-contained", "true", "-p:PublishSingleFile=true",
            "--artifacts-path", str(build), "-m:1", "-p:UseSharedCompilation=false",
            "-p:ContinuousIntegrationBuild=true",
            f"-p:PathMap={repo}=/_/%2C{build}=/_build/", "--output", str(published), cwd=project_root)
        require_x64_executable(published / "Urbe.exe")
        assert_clean()
        if run("git", "rev-parse", "HEAD", cwd=repo, capture=True).strip() != commit:
            raise ValueError("o checkout mudou durante o build")
        with (published / "BUILD-INFO.txt").open("x", encoding="utf-8", newline="\n") as info:
            info.write(f"source={commit}\nsdk={sdk}\nrid={RID}\nchannel=local-unsigned\n")
        archive = work / ASSET
        deterministic_zip(published, archive, epoch)
        with archive.open("rb") as stream:
            digest = hashlib.file_digest(stream, "sha256").hexdigest()
        checksum = work / CHECKSUM
        checksum.write_text(f"{digest}  {ASSET}\n", encoding="ascii", newline="\n")
        destination.mkdir()  # Reserve the directory without replacing a prior result.
        shutil.move(archive, destination / ASSET)
        shutil.move(checksum, destination / CHECKSUM)
    finally:
        shutil.rmtree(work, ignore_errors=True)
    print(f"Pacote local sem assinatura: {destination / ASSET}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("destination", type=Path, help="novo diretório de saída")
    parser.add_argument("--checkout", type=Path, required=True,
                        help="raiz Git da candidata a validar, sem mudanças locais")
    parser.add_argument("--build-root", type=Path, required=True,
                        help="caminho externo novo, estável entre builds e removido ao terminar")
    args = parser.parse_args()
    try:
        package(args.destination, args.checkout, args.build_root)
    except (OSError, ValueError, subprocess.CalledProcessError) as error:
        parser.exit(1, f"package-windows: {error}\n")
