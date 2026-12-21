#!/usr/bin/env python3
"""Create and verify the native Numa release set without publishing it."""
import argparse
import hashlib
import json
from pathlib import Path, PurePosixPath
import re
import struct
import sys
import tarfile
import zipfile


SHA256 = re.compile(r"[0-9a-f]{64}")
SOURCE = re.compile(r"[0-9a-f]{40}")


def names(version, manifest=True, linux=True):
    result = {
        f"Urbe-CSharp-{version}-Android.apk",
        f"Urbe-CSharp-{version}-Windows-x64.zip",
        "SHA256SUMS.txt",
        "SHA256SUMS-Windows.txt",
    }
    if linux:
        result.update({
            f"Urbe-CSharp-{version}-Linux-x64.tar.gz",
            "SHA256SUMS-Linux.txt",
        })
    if manifest:
        result.add(f"Urbe-CSharp-{version}-manifest.json")
    return result


def _sha(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def _checksum(directory, checksum, artifact):
    raw = (directory / checksum).read_bytes()
    match = re.fullmatch(rb"([0-9a-f]{64})  ([^\r\n]+)\n", raw)
    if not match or match.group(2).decode("ascii", "strict") != artifact:
        raise ValueError(f"checksum inválido: {checksum}")
    actual = _sha(directory / artifact)
    if match.group(1).decode() != actual:
        raise ValueError(f"SHA-256 divergente: {artifact}")
    return actual


def _require_pe_x64(stream):
    message = "Urbe.exe não é um executável PE x64"
    dos = stream.read(64)
    if len(dos) != 64 or dos[:2] != b"MZ":
        raise ValueError(message)
    offset = struct.unpack_from("<I", dos, 0x3C)[0]
    if offset < 64 or offset > 16 * 1024 * 1024:
        raise ValueError(message)
    if len(stream.read(offset - 64)) != offset - 64:
        raise ValueError(message)
    coff = stream.read(26)
    if len(coff) != 26 or coff[:4] != b"PE\x00\x00":
        raise ValueError(message)
    machine, = struct.unpack_from("<H", coff, 4)
    characteristics, = struct.unpack_from("<H", coff, 22)
    magic, = struct.unpack_from("<H", coff, 24)
    if not (machine == 0x8664 and magic == 0x20B
            and characteristics & 0x0002 and not characteristics & 0x2000):
        raise ValueError(message)


def _zip(directory, name, required, *, executable=False):
    with zipfile.ZipFile(directory / name) as archive:
        members = archive.infolist()
        paths = [PurePosixPath(member.filename) for member in members]
        if (len({str(path) for path in paths}) != len(paths)
                or any(path.is_absolute() or ".." in path.parts
                       or "\\" in member.filename
                       or (path.parts and path.parts[0].endswith(":"))
                       for member, path in zip(members, paths))):
            raise ValueError(f"arquivo ZIP inseguro: {name}")
        matches = [member for member, path in zip(members, paths) if required(path)]
        if len(matches) != 1:
            raise ValueError(f"layout obrigatório ausente: {name}")
        if executable:
            with archive.open(matches[0]) as stream:
                _require_pe_x64(stream)
        if archive.testzip() is not None:
            raise ValueError(f"ZIP corrompido: {name}")


def _tar(directory, name):
    with tarfile.open(directory / name, "r:gz") as archive:
        members = archive.getmembers()
        paths = [PurePosixPath(member.name) for member in members]
        normalized = [str(path).removeprefix("./") for path in paths]
        if (len(set(normalized)) != len(normalized)
                or any(path.is_absolute() or ".." in path.parts
                       or "\\" in member.name
                       or (path.parts and path.parts[0].endswith(":"))
                       for member, path in zip(members, paths))
                or any(not member.isfile() and not member.isdir()
                       for member in members)):
            raise ValueError(f"arquivo TAR inseguro: {name}")
        files = {
            normalized[index]: member for index, member in enumerate(members)
            if member.isfile()
        }
        if "Urbe" not in files or files["Urbe"].mode & 0o111 == 0:
            raise ValueError(f"layout obrigatório ausente: {name}")
        manifest = files.get("MANIFEST.SHA256")
        if manifest is None:
            raise ValueError(f"manifesto interno ausente: {name}")
        stream = archive.extractfile(manifest)
        if stream is None:
            raise ValueError(f"manifesto interno inválido: {name}")
        lines = stream.read().decode("ascii", "strict").splitlines()
        observed = {}
        for line in lines:
            match = re.fullmatch(r"([0-9a-f]{64})  \./(.+)", line)
            if not match or match.group(2) in observed:
                raise ValueError(f"manifesto interno inválido: {name}")
            observed[match.group(2)] = match.group(1)
        expected = set(files) - {"MANIFEST.SHA256"}
        if set(observed) != expected:
            raise ValueError(f"manifesto interno divergente: {name}")
        for path in expected:
            payload = archive.extractfile(files[path])
            if payload is None or hashlib.sha256(payload.read()).hexdigest() != observed[path]:
                raise ValueError(f"SHA-256 interno divergente: {path}")


def _base(directory, version, *, manifest, linux=True):
    directory = Path(directory)
    actual = {path.name for path in directory.iterdir() if path.is_file()}
    expected = names(version, manifest=bool(manifest), linux=linux)
    valid = (actual in (names(version, manifest=False, linux=linux),
                        names(version, manifest=True, linux=linux))
             if manifest is None else actual == expected)
    if not valid:
        raise ValueError(f"conjunto de assets divergente: {sorted(actual)}")
    apk = f"Urbe-CSharp-{version}-Android.apk"
    windows = f"Urbe-CSharp-{version}-Windows-x64.zip"
    linux_archive = f"Urbe-CSharp-{version}-Linux-x64.tar.gz"
    android_hash = _checksum(directory, "SHA256SUMS.txt", apk)
    windows_hash = _checksum(directory, "SHA256SUMS-Windows.txt", windows)
    _zip(directory, apk, lambda path: path.name == "libSkiaSharp.so")
    _zip(directory, windows, lambda path: str(path) == "Urbe.exe", executable=True)
    linux_hash = None
    if linux:
        linux_hash = _checksum(directory, "SHA256SUMS-Linux.txt", linux_archive)
        _tar(directory, linux_archive)
    return directory, apk, windows, android_hash, windows_hash, linux_hash


def _manifest(version, tag, source, certificate, android_hash, windows_hash,
              linux_hash):
    if not SOURCE.fullmatch(source) or not SHA256.fullmatch(certificate):
        raise ValueError("commit ou certificado inválido")
    return {
        "schema_version": 1,
        "product": "numa",
        "release_family": "urbe-csharp",
        "version": version,
        "tag": tag,
        "source_commit": source,
        "artifacts": [
            {
                "name": f"Urbe-CSharp-{version}-Android.apk",
                "platform": "android",
                "sha256": android_hash,
                "package_id": "app.urbe.csharp",
                "signing_certificate_sha256": certificate,
            },
            {
                "name": f"Urbe-CSharp-{version}-Windows-x64.zip",
                "platform": "windows-x64",
                "sha256": windows_hash,
            },
            {
                "name": f"Urbe-CSharp-{version}-Linux-x64.tar.gz",
                "platform": "linux-x64",
                "sha256": linux_hash,
            },
        ],
    }


def write_manifest(directory, version, tag, source, certificate):
    directory, _, _, android_hash, windows_hash, linux_hash = _base(
        directory, version, manifest=None
    )
    document = _manifest(version, tag, source, certificate,
                         android_hash, windows_hash, linux_hash)
    path = directory / f"Urbe-CSharp-{version}-manifest.json"
    path.write_text(json.dumps(document, sort_keys=True, separators=(",", ":")) + "\n",
                    encoding="utf-8", newline="\n")
    return document


def verify_candidate(directory, version, tag, source):
    directory, _, _, android_hash, windows_hash, linux_hash = _base(
        directory, version, manifest=True
    )
    path = directory / f"Urbe-CSharp-{version}-manifest.json"
    try:
        document = json.loads(path.read_text(encoding="utf-8"))
        certificate = document["artifacts"][0]["signing_certificate_sha256"]
    except (KeyError, IndexError, TypeError, ValueError) as error:
        raise ValueError("manifesto inválido") from error
    expected = _manifest(version, tag, source, certificate,
                         android_hash, windows_hash, linux_hash)
    if document != expected:
        raise ValueError("manifesto não corresponde aos assets")
    return document


def _metadata(directory, metadata, version, tag, *, draft, manifest):
    if draft is False and type(metadata) is dict and metadata.get("isDraft") is not False:
        raise ValueError("release esperada como publicada")
    if (type(metadata) is not dict or metadata.get("tagName") != tag
            or metadata.get("isDraft") is not draft
            or metadata.get("isPrerelease") is not ("-" in version)
            or not SOURCE.fullmatch(metadata.get("targetCommitish", ""))):
        raise ValueError("metadados da release divergentes")
    expected = {
        path.name: path.stat().st_size for path in directory.iterdir()
        if path.is_file()
    }
    if set(expected) != names(version, manifest=manifest, linux=True):
        raise ValueError("conjunto local de assets divergente")
    try:
        observed = {item["name"]: item["size"] for item in metadata["assets"]}
    except (KeyError, TypeError) as error:
        raise ValueError("assets remotos inválidos") from error
    if len(observed) != len(metadata["assets"]) or observed != expected:
        raise ValueError("assets remotos divergentes")


def verify_remote(directory, metadata, version, tag, *, expected_source, expected_draft):
    document = verify_candidate(directory, version, tag, expected_source)
    if document["source_commit"] != metadata.get("targetCommitish"):
        raise ValueError("commit da release diverge do manifesto")
    _metadata(Path(directory), metadata, version, tag,
              draft=expected_draft, manifest=True)


def verify_legacy_published(directory, metadata, version, tag):
    directory, _, _, _, _, _ = _base(
        directory, version, manifest=False, linux=False
    )
    expected = {
        path.name: path.stat().st_size for path in directory.iterdir()
        if path.is_file()
    }
    if set(expected) != names(version, manifest=False, linux=False):
        raise ValueError("conjunto local de assets divergente")
    try:
        observed = {item["name"]: item["size"] for item in metadata["assets"]}
    except (KeyError, TypeError) as error:
        raise ValueError("assets remotos inválidos") from error
    if type(metadata) is dict and metadata.get("isDraft") is not False:
        raise ValueError("release esperada como publicada")
    if (type(metadata) is not dict or metadata.get("tagName") != tag
            or metadata.get("isPrerelease") is not ("-" in version)
            or not SOURCE.fullmatch(metadata.get("targetCommitish", ""))
            or len(observed) != len(metadata["assets"])
            or observed != expected):
        raise ValueError("release legada divergente")


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest="command", required=True)
    for command in ("manifest", "candidate", "remote", "legacy"):
        item = sub.add_parser(command)
        item.add_argument("directory", type=Path)
        item.add_argument("version")
        item.add_argument("tag")
        if command in ("manifest", "candidate", "remote"):
            item.add_argument("source")
        if command == "manifest":
            item.add_argument("certificate_file", type=Path)
        if command in ("remote", "legacy"):
            item.add_argument("metadata", type=Path)
        if command == "remote":
            item.add_argument("state", choices=("draft", "published"))
    args = parser.parse_args(argv)
    if args.command == "manifest":
        certificate = re.sub(r"[^0-9A-Fa-f]", "", args.certificate_file.read_text()).lower()
        write_manifest(args.directory, args.version, args.tag, args.source, certificate)
    elif args.command == "candidate":
        verify_candidate(args.directory, args.version, args.tag, args.source)
    else:
        metadata = json.loads(args.metadata.read_text(encoding="utf-8"))
        if args.command == "remote":
            verify_remote(args.directory, metadata, args.version, args.tag,
                          expected_source=args.source,
                          expected_draft=args.state == "draft")
        else:
            verify_legacy_published(args.directory, metadata, args.version, args.tag)


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, zipfile.BadZipFile, json.JSONDecodeError) as error:
        sys.exit(f"verify-native-release: {error}")
