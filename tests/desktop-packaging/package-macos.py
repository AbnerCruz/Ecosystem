#!/usr/bin/env python3
"""Build an unsealed Numa macOS .app LAB archive; no distribution signature."""
import argparse
import gzip
import hashlib
import os
from pathlib import Path
import plistlib
import shutil
import struct
import subprocess
import tarfile
import tempfile


PROJECT = "src/Urbe.Desktop/Urbe.Desktop.csproj"
BUNDLE = "Numa-Lab.app"
BUNDLE_ID = "org.example.numa.lab"  # Reserved example namespace; not a product ID.
CPU_TYPES = {"arm64": 0x0100000C, "x64": 0x01000007}


def run(*args, cwd, capture=False):
    return subprocess.run(args, cwd=cwd, check=True, text=True,
                          stdout=subprocess.PIPE if capture else None).stdout


def check_apphost(binary, arch):
    """Check a thin Mach-O executable only; report a load command, not trust."""
    error = f"o publish não gerou um Mach-O {arch} executável"
    if not binary.is_file() or binary.is_symlink():
        raise ValueError(error)
    with binary.open("rb") as stream:
        header = stream.read(32)
        if len(header) != 32:
            raise ValueError(error)
        magic, cpu, _, file_type, count, size, _, _ = struct.unpack("<8I", header)
        if (magic != 0xFEEDFACF or cpu != CPU_TYPES[arch] or file_type != 2
                or count == 0 or not 8 * count <= size <= 1024 * 1024):
            raise ValueError(error)
        commands = stream.read(size)
    if len(commands) != size:
        raise ValueError(error)
    signature_command, entry_point = False, False
    offset = 0
    for _ in range(count):
        if offset + 8 > size:
            raise ValueError(error)
        command, command_size = struct.unpack_from("<II", commands, offset)
        if command_size < 8 or command_size % 8 or offset + command_size > size:
            raise ValueError(error)
        signature_command |= command == 0x1D and command_size >= 16  # LC_CODE_SIGNATURE
        entry_point |= command == 0x80000028 and command_size >= 24  # LC_MAIN
        offset += command_size
    if offset != size or not entry_point:
        raise ValueError(error)
    return signature_command


def create_bundle(published, bundle, arch, commit, sdk):
    binary = published / "Urbe"
    sdk_signature = check_apphost(binary, arch)
    # Native .NET runtime is bundled. Keep reader legal notices and provenance
    # (Urbe.Readers.Assets.csproj), not loose code/data in Contents/MacOS.
    # The inherited WebView2 native loader is used only by WindowsStudyWebView
    # (Register returns outside Windows). Fail for any other sidecar, rather
    # than silently claiming a usable bundle after dropping runtime data.
    resource_paths = []
    windows_rid = "win-arm64" if arch == "arm64" else "win-x64"
    windows_loader = f"runtimes/{windows_rid}/native/WebView2Loader.dll"
    for entry in sorted(published.rglob("*")):
        rel = entry.relative_to(published)
        name = rel.as_posix()
        if entry.is_symlink():
            raise ValueError(f"o publish contém link simbólico: {name}")
        if entry.is_dir() or entry == binary:
            continue
        if entry.is_file() and (entry.suffix == ".pdb" or name == windows_loader):
            continue
        if entry.is_file() and (
                name in {"Microsoft.Web.WebView2.Core.xml", "Readers/provenance.json"}
                or rel.parts[0] == "ThirdPartyNotices"
                or (rel.parts[0] == "Readers" and ("LICENSE" in entry.name or "notices" in entry.name))):
            resource_paths.append(rel)
            continue
        raise ValueError(f"o publish deixou um arquivo não previsto: {name}")

    contents = bundle / "Contents"
    executables = contents / "MacOS"
    resources = contents / "Resources"
    executables.mkdir(parents=True)
    resources.mkdir()
    shutil.copyfile(binary, executables / "Urbe")
    (executables / "Urbe").chmod(0o755)
    for rel in resource_paths:
        target = resources / rel
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(published / rel, target)
    with (contents / "Info.plist").open("xb") as info:
        plistlib.dump({
            "CFBundleDisplayName": "Numa Lab",
            "CFBundleExecutable": "Urbe",
            "CFBundleIdentifier": BUNDLE_ID,
            "CFBundleInfoDictionaryVersion": "6.0",
            "CFBundleName": "Numa Lab",
            "CFBundlePackageType": "APPL",
            "CFBundleVersion": "1",  # Local layout revision, not a release.
        }, info)
    (resources / "BUILD-INFO.txt").write_text(
        f"source={commit}\nsdk={sdk}\nrid=osx-{arch}\nchannel=local-lab\n"
        f"sdk_apphost_code_signature_command={'present' if sdk_signature else 'absent'}\n"
        "distribution_signature=none\n",
        encoding="utf-8", newline="\n",
    )


def deterministic_tar(bundle, archive, epoch):
    entries = [bundle, *sorted(bundle.rglob("*"))]
    executable = bundle / "Contents/MacOS/Urbe"
    with archive.open("xb") as blob, gzip.GzipFile(
            filename="", mode="wb", fileobj=blob, compresslevel=6, mtime=0) as compressed:
        with tarfile.open(fileobj=compressed, mode="w", format=tarfile.GNU_FORMAT) as package:
            for entry in entries:
                member = package.gettarinfo(entry, arcname=entry.relative_to(bundle.parent).as_posix())
                member.uid = member.gid = 0
                member.uname = member.gname = ""
                member.mtime = epoch
                member.mode = 0o755 if member.isdir() or entry == executable else 0o644
                if member.isfile():
                    with entry.open("rb") as payload:
                        package.addfile(member, payload)
                elif member.isdir():
                    package.addfile(member)
                else:
                    raise ValueError(f"tipo de arquivo inesperado no bundle: {entry.name}")


def package(arch, destination, checkout=None):
    destination = Path(destination).absolute()
    if os.path.lexists(destination):
        raise ValueError(f"a saída já existe: {destination}")
    if not destination.parent.is_dir():
        raise ValueError("a pasta que receberá a saída deve existir")
    if checkout is None:
        raise ValueError("indique um checkout explícito da candidata do Numa Dinâmico")
    checkout = Path(checkout).resolve()
    repo = Path(run("git", "rev-parse", "--show-toplevel", cwd=checkout,
                    capture=True).strip())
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
    epoch = int(run("git", "show", "-s", "--format=%ct", commit, cwd=repo, capture=True))
    sdk = run("dotnet", "--version", cwd=project_root, capture=True).strip()
    with tempfile.TemporaryDirectory(prefix="numa-macos-") as temp:
        work = Path(temp)
        build = work / "build"
        published = work / "publish"
        # Keep the default SDK apphost treatment (may emit an ad-hoc Mach-O
        # signature). Do not use Apple accounts, certificates or signing tools.
        run("dotnet", "publish", PROJECT, "-c", "Release", "-r", f"osx-{arch}",
            "--self-contained", "true", "-p:PublishSingleFile=true",
            "-p:IncludeNativeLibrariesForSelfExtract=true", "--artifacts-path", str(build),
            "-m:1", "-p:UseSharedCompilation=false", "-p:ContinuousIntegrationBuild=true",
            f"-p:PathMap={repo}=/_/%2C{build}=/_build/", "--output", str(published),
            cwd=project_root)
        assert_clean()
        if run("git", "rev-parse", "HEAD", cwd=repo, capture=True).strip() != commit:
            raise ValueError("o checkout mudou durante o build")
        bundle = work / BUNDLE
        create_bundle(published, bundle, arch, commit, sdk)
        archive = work / f"Numa-Lab-macOS-{arch}.tar.gz"
        deterministic_tar(bundle, archive, epoch)
        with archive.open("rb") as stream:
            digest = hashlib.file_digest(stream, "sha256").hexdigest()
        checksum = work / f"SHA256SUMS-macOS-{arch}.txt"
        checksum.write_text(f"{digest}  {archive.name}\n", encoding="ascii", newline="\n")
        destination.mkdir()
        shutil.move(archive, destination / archive.name)
        shutil.move(checksum, destination / checksum.name)
    print(f"Bundle de laboratório sem assinatura de distribuição: {destination / archive.name}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("arch", choices=CPU_TYPES)
    parser.add_argument("destination", type=Path, help="novo diretório de saída")
    parser.add_argument("--checkout", type=Path, required=True,
                        help="raiz Git da candidata a validar, sem mudanças locais")
    args = parser.parse_args()
    try:
        package(args.arch, args.destination, args.checkout)
    except (OSError, ValueError, subprocess.CalledProcessError) as error:
        parser.exit(1, f"package-macos: {error}\n")
