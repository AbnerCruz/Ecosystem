"""Build the platform-owned offline NuGet input. No network, signing or publication."""
import hashlib
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import zipfile

NAME = "Ecosystem.Identity.Client"
VERSION = "0.1.0"
SDK = "10.0.405"
DIGEST = "303a1b3ffc8875e620c210ff2ee5e85f395f4934357ac1079afd4854503b2e81"


PROPS_DIGEST = "9a72b316e998584e0f96a8ad938c738b2182a26ef87e6eb7bc1a38b012c5f1a7"


def pack(destination):
    destination = destination.resolve()
    destination.mkdir(parents=True, exist_ok=True)
    if any(destination.iterdir()):
        raise SystemExit("Expected an empty private feed directory")
    props = Path(__file__).with_name("IdentityPackage.props").read_bytes().replace(b"\r\n", b"\n")
    if hashlib.sha256(props).hexdigest() != PROPS_DIGEST:
        raise SystemExit("Unexpected IdentityPackage.props SHA-256")
    sources = Path(__file__).resolve().parents[1] / "src" / NAME
    with tempfile.TemporaryDirectory() as tmp:
        work = Path(tmp)
        for name in (NAME + ".csproj", "AccountSession.cs", "OidcDiscovery.cs"):
            (work / name).write_bytes((sources / name).read_bytes().replace(b"\r\n", b"\n"))
        (work / "global.json").write_text('{"sdk":{"version":"' + SDK + '","rollForward":"disable"}}')
        config = work / "NuGet.Config"
        config.write_text("<configuration><packageSources><clear/></packageSources></configuration>")
        env = dict(os.environ, DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="true",
                   NUGET_PACKAGES=str(work / "cache"))
        subprocess.run(["dotnet", "pack", NAME + ".csproj", "-c", "Release", "-o", "raw",
                        "--disable-build-servers", "-p:RestoreConfigFile=" + str(config), "-p:NuGetAudit=false",
                        "-p:Version=" + VERSION, "-p:PackageVersion=" + VERSION, "-p:Deterministic=true",
                        "-p:DebugType=None", "-p:IncludeSourceRevisionInInformationalVersion=false",
                        # A temporary directory inside a checkout must not stamp its Git metadata into the nuspec.
                        "-p:EnableSourceControlManagerQueries=false", "-p:RepositoryType=git",
                        "-p:Description=Eco.Identity.Client"], cwd=work, env=env, check=True)
        filename = f"{NAME}.{VERSION}.nupkg"
        # NuGet's ZIP timestamps vary. Keep all package entries, with stable metadata and no compressor dependency.
        artifact = work / filename
        with zipfile.ZipFile(work / "raw" / filename) as raw, zipfile.ZipFile(artifact, "x") as result:
            for name in sorted(raw.namelist()):
                info = zipfile.ZipInfo(name)
                info.create_system = 3
                result.writestr(info, raw.read(name))
        data = artifact.read_bytes()
        digest = hashlib.sha256(data).hexdigest()
        if digest != DIGEST:
            raise SystemExit("Unexpected package SHA-256: " + digest)
        with (destination / filename).open("xb") as output:
            output.write(data)
        with (destination / "IdentityPackage.props").open("xb") as output:
            output.write(props)
        print(digest, filename)
        print(PROPS_DIGEST, "IdentityPackage.props")


if __name__ == "__main__":
    pack(Path(sys.argv[1]))
