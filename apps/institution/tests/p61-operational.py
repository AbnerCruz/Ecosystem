"""P61: exercise the real portable server through backup and recovery.

Run with a self-contained Institution executable. The probe never binds outside
loopback and keeps every byte in a disposable directory.
"""

import json
from pathlib import Path
import re
import socket
import subprocess
import sys
import tarfile
from tempfile import TemporaryDirectory
import time
from urllib.error import HTTPError, URLError
from urllib.request import ProxyHandler, Request, build_opener


def require(condition, message):
    if not condition:
        raise RuntimeError(message)


def run(command, *, expect=0):
    result = subprocess.run(command, capture_output=True, text=True, timeout=60)
    require(result.returncode == expect,
            f"{command!r}: expected {expect}, got {result.returncode}\n{result.stdout}\n{result.stderr}")
    return result


def main():
    if len(sys.argv) != 2:
        raise SystemExit("usage: python3 p61-operational.py <self-contained institution executable>")
    executable = str(Path(sys.argv[1]).resolve())
    require(Path(executable).is_file(), "server executable does not exist")
    # Run the rollback script with disposable data and stand-ins for host services.
    print(run(["bash", str(Path(__file__).with_name("test-rollback.sh"))]).stdout, end="")
    http = build_opener(ProxyHandler({}))

    with TemporaryDirectory(prefix="institution-p61-") as folder:
        root = Path(folder)
        source = root / "source"
        restored = root / "restored"
        log = root / "server.log"

        with socket.socket() as reservation:
            reservation.bind(("127.0.0.1", 0))
            url = f"http://127.0.0.1:{reservation.getsockname()[1]}"

        process = None

        def call(path, body=None, token=None, expected=200):
            headers = {}
            if body is not None:
                headers["Content-Type"] = "application/json"
            if token:
                headers["Authorization"] = "Bearer " + token
            request = Request(url + path,
                              None if body is None else json.dumps(body).encode(), headers)
            try:
                with http.open(request, timeout=5) as response:
                    status, payload = response.status, response.read()
            except HTTPError as error:
                status, payload = error.code, error.read()
            require(status == expected, f"{path}: expected HTTP {expected}, got {status}")
            return json.loads(payload)

        def start(data):
            nonlocal process
            output = log.open("wb")
            process = subprocess.Popen(
                [executable, "serve", "--data", str(data), "--urls", url],
                stdout=output, stderr=subprocess.STDOUT)
            process._p61_output = output
            deadline = time.monotonic() + 30
            while time.monotonic() < deadline:
                if process.poll() is not None:
                    output.close()
                    raise RuntimeError(f"server exited with {process.returncode}: {log.read_text()}")
                try:
                    live = call("/health")
                    ready = call("/ready")
                    require(live["status"] == "ok" and ready["status"] == "ready",
                            "unexpected health payload")
                    return ready
                except (URLError, TimeoutError, ConnectionError):
                    time.sleep(.2)
            raise RuntimeError("server did not become ready")

        def stop():
            nonlocal process
            if process is None:
                return
            if process.poll() is None:
                process.terminate()
                try:
                    process.wait(timeout=8)
                except subprocess.TimeoutExpired:
                    process.kill()
                    process.wait(timeout=5)
            process._p61_output.close()
            process = None

        try:
            require(start(source)["installed"] is False, "clean server unexpectedly installed")
            deadline = time.monotonic() + 10
            match = None
            while time.monotonic() < deadline and match is None:
                match = re.search(r"install code written to (.+?) \(readable", log.read_text())
                if match is None:
                    time.sleep(.1)
            require(match is not None, "clean install code was not reported")
            code = Path(match.group(1)).read_text().strip()
            owner = call("/api/v1/bootstrap", {
                "install_code": code, "owner_name": "p61-owner", "device_label": "p61-probe"
            })["data"]["token"]
            human = call("/api/v1/commands/principals.create_human", {"name": "preserved"}, owner)["data"]

            backup_result = run([executable, "backup", "--data", str(source)])
            backup = Path(backup_result.stdout.strip().splitlines()[-1]).resolve()
            require(backup.is_file() and backup.is_relative_to((source / "backups").resolve()),
                    "backup was not produced under the data root")
            with tarfile.open(backup, "r:gz") as archive:
                names = archive.getnames()
            require("manifest.json" in names and any(name.endswith("institution.db") for name in names),
                    "backup lacks manifest or database")
            require(not any("secret" in Path(name).name.lower() for name in names),
                    "backup contains a secrets file")
            stop()

            occupied = root / "occupied"
            occupied.mkdir()
            sentinel = occupied / "keep.txt"
            sentinel.write_text("do not overwrite")
            refused = subprocess.run([executable, "restore", str(backup), "--data", str(occupied)],
                                     capture_output=True, text=True, timeout=60)
            require(refused.returncode != 0 and sentinel.read_text() == "do not overwrite",
                    "restore overwrote a non-empty target")

            corrupt = root / "corrupt.tar.gz"
            payload = bytearray(backup.read_bytes())
            payload[len(payload) // 2] ^= 0xFF
            corrupt.write_bytes(payload)
            corrupt_target = root / "corrupt-target"
            refused = subprocess.run([executable, "restore", str(corrupt), "--data", str(corrupt_target)],
                                     capture_output=True, text=True, timeout=60)
            require(refused.returncode != 0 and
                    (not corrupt_target.exists() or not any(corrupt_target.iterdir())),
                    "corrupt restore was accepted or left active state")

            restored_result = run([executable, "restore", str(backup), "--data", str(restored)])
            receipt = json.loads(restored_result.stdout)
            require(receipt["restored"] is True and receipt["dispatch_paused"] is True,
                    "restore receipt did not fail closed")
            require(start(restored)["installed"] is True, "restored instance lost its owner")
            who = call("/api/v1/whoami", token=owner)["data"]
            require(who["is_owner"] is True, "owner token did not survive restore")
            status = call("/api/v1/commands/instance.status", {}, owner)["data"]
            require(status["dispatch_paused"] is True, "restored worker dispatch was not paused")
            tokens = call("/api/v1/commands/tokens.list", {}, owner)["data"]
            require(any(item["principal_id"] == human["id"] for item in tokens),
                    "restored data lost the created principal")
            print("PASS P61 operational: live/ready, online backup, fail-closed restore, identity and paused worker")
        finally:
            stop()


if __name__ == "__main__":
    main()
