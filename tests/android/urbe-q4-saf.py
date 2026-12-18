"""Assisted probe on a disposable emulator, with the preview already installed.
python3 tests/android/urbe-q4-saf.py emulator-5554 preview.apk backup.zip UniqueRow out
Use an isolated synthetic export with note.md, asset.bin and a unique ASCII cell.
Prepare /sdcard/Documents/Q4Source (active SAF vault, unrelated to the export)
and empty sibling Q4Target. Open Importar in Q4Source. Never use personal data.
The operator navigates DocumentsUI, the probe checks screens and file contents.
"""
import hashlib
import re
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
import zipfile
from pathlib import Path

PKG = "app.urbe.nativepreview"
ROOT = "/sdcard/Documents/"
PENDING = "NUMA-RESTAURACAO-INCOMPLETA.txt"


def require(ok, message):
    if not ok:
        raise RuntimeError(message)


def verify(files, expected):
    require(PENDING not in files, "unfinished restore")
    for name, digest in expected.items():
        require(files.get(name) == digest, "missing or changed: " + name)


def main(serial, apk, archive, marker, output):
    require(re.fullmatch(r"emulator-\d+", serial), "disposable emulator required")
    require(re.fullmatch(r"[A-Za-z0-9]{8,48}", marker), "use a unique ASCII cell")
    out = Path(output)
    out.mkdir(mode=0o700)
    sha = lambda data: hashlib.sha256(data).hexdigest()
    with zipfile.ZipFile(archive) as z:
        expected = {n: sha(z.read(n)) for n in ("note.md", "asset.bin")}
        require(marker.encode() in z.read("urbe-typed-data.snapshot.json"), "cell absent from snapshot")

    def adb(*args):
        return subprocess.check_output(["adb", "-s", serial, *args], timeout=45)

    def tree(relative):
        with tempfile.TemporaryDirectory() as tmp:
            local = Path(tmp) / "copy"
            adb("pull", ROOT + relative, str(local))
            require(local.is_dir(), "folder not found")
            return {p.relative_to(local).as_posix(): sha(p.read_bytes())
                    for p in local.rglob("*") if p.is_file()}

    def screen(stage, prompt, label, tap=False, picker=False):
        input(prompt + " [Enter] ")
        remote = "/data/local/tmp/q4-" + stage + ".xml"
        adb("shell", "uiautomator", "dump", remote)
        xml = adb("exec-out", "cat", remote)
        (out / (stage + ".xml")).write_bytes(xml)
        (out / (stage + ".png")).write_bytes(adb("exec-out", "screencap", "-p"))
        packages = {"com.android.documentsui", "com.google.android.documentsui"} if picker else {PKG}
        nodes = [n for n in ET.fromstring(xml).iter("node") if n.get("package") in packages]
        matches = [n for n in nodes if label in (n.get("text"), n.get("content-desc"))]
        require(matches, stage + " missing " + label)
        if tap:
            require(len(matches) == 1 and matches[0].get("enabled") == "true", "ambiguous or disabled")
            a, b, c, d = map(int, re.findall(r"-?\d+", matches[0].get("bounds")))
            require(0 <= a < c and 0 <= b < d, "invalid bounds")
            adb("shell", "input", "tap", str((a+c)//2), str((b+d)//2))
        return xml.decode()

    require(adb("shell", "getprop", "ro.kernel.qemu").strip() == b"1", "not emulator")
    path = adb("shell", "pm", "path", PKG).decode().strip().removeprefix("package:")
    require(re.fullmatch(r"/data/app/[\w/=+.-]+/base\.apk", path), "single preview APK required")
    digest = sha(Path(apk).read_bytes())
    require(adb("shell", "sha256sum", path).decode().split()[0] == digest, "APK mismatch")
    before = tree("Q4Source")
    require(before and not tree("Q4Target"), "expected populated source and empty destination")
    name = "Q4-" + sha(Path(archive).read_bytes())[:16] + ".zip"
    adb("push", archive, "/sdcard/Download/" + name)
    screen("restore", "Importar em Q4Source", "Restaurar em nova pasta", True)
    screen("zip", "No seletor, mostre " + name, name, True, True)
    screen("parent", "Entre em Documents/Q4Target sem confirmar", "Q4Target", picker=True)
    xml = screen("confirm", "Use esta pasta e permita acesso. Aguarde confirmação no Numa", "Criar cópia", True)
    folder = re.search(r"Numa restaurado [a-f0-9]{10}", xml).group()
    require(folder in screen("done", "Aguarde a cópia", "Cópia criada"), "wrong destination")
    copied = "Q4Target/" + folder
    verify(tree(copied), expected)
    require(tree("Q4Source") == before, "source changed during restore")
    screen("open", "Pasta no dispositivo → entre em " + copied, folder, picker=True)
    screen("row", "Confirme, abra Tabela de dados e mostre a célula", marker)
    adb("shell", "am", "force-stop", PKG)
    adb("shell", "monkey", "-p", PKG, "-c", "android.intent.category.LAUNCHER", "1")
    screen("restart", "Reabra Tabela de dados sem importar novamente", marker)
    verify(tree(copied), expected)
    require(tree("Q4Source") == before, "source changed after reopen")
    print("PASS assisted SAF", serial, digest, name, copied, expected)


if __name__ == "__main__":
    main(*sys.argv[1:])
