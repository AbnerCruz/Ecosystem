#!/usr/bin/env python3
"""Branch-local #1153 probe; not invoked by official CI.
Use a disposable Android emulator, boot it, and separately install the exact candidate
(Debug UrbeEmulatorBuild x86_64 or native preview if compatible), with a fresh synthetic
vault opened via UI or the existing debug fixture bootstrap. Do not use a physical device,
shared/profile data, or the release package. Navigate to Notas, dismiss onboarding.
python3 <script> emulator-5554 /path/to/installed.apk NEW_OUTPUT_DIR
The supplied APK must match the installed bytes; record the source SHA and build mode
separately. A change in accessibility output fails closed, not a demonstrated app defect.
"""
import hashlib
import pathlib
import re
import subprocess
import sys
import time
import xml.etree.ElementTree as ET

PACKAGE = "app.urbe.nativepreview"
GIT_HEAD = "42a277e129496346d3289ad74d7ce046cd9fdd02"

def main():
    serial, apk, output = sys.argv[1:]
    if not re.fullmatch(r"emulator-\d+", serial):
        raise SystemExit("Disposable local Android emulator required")
    out = pathlib.Path(output)
    out.mkdir(exist_ok=False)
    def adb(*args):
        return subprocess.run(["adb", "-s", serial, *args], check=True,
                              stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=35).stdout
    def sha(blob):
        return hashlib.sha256(blob).hexdigest()
    paths = adb("shell", "pm", "path", PACKAGE).decode().strip().splitlines()
    if len(paths) != 1 or not paths[0].startswith("package:"):
        raise RuntimeError("Expected one installed preview APK")
    installed = adb("exec-out", "cat", paths[0][len("package:"):])
    digest = sha(pathlib.Path(apk).read_bytes())
    if sha(installed) != digest:
        raise RuntimeError("Installed APK differs from provided file")
    (out / "environment.txt").write_text(
        f"expected_source={GIT_HEAD}\ninstalled_apk_sha256={digest}\n"
        + adb("shell", "getprop", "ro.build.version.sdk").decode()
        + adb("shell", "wm", "size").decode()
        + adb("shell", "wm", "density").decode(), encoding="utf-8")
    remote_xml = "/data/local/tmp/eco-tabela-1153.xml"
    def screen(tag, labels):
        error = "no dump"
        for _ in range(12):
            try:
                adb("shell", "uiautomator", "dump", remote_xml)
                xml = adb("exec-out", "cat", remote_xml)
                (out / f"{tag}.xml").write_bytes(xml)
                nodes = [n for n in ET.fromstring(xml).iter("node")
                         if n.get("package") == PACKAGE]
                matches = {}
                for label in labels:
                    bounds = set()
                    for n in nodes:
                        if label not in (n.get("text"), n.get("content-desc")):
                            continue
                        m = re.fullmatch(r"\[(\d+),(\d+)\]\[(\d+),(\d+)\]", n.get("bounds", ""))
                        if m:
                            x1, y1, x2, y2 = map(int, m.groups())
                            if x2 > x1 and y2 > y1:
                                bounds.add(((x1 + x2)//2, (y1+y2)//2))
                    if len(bounds) == 1:
                        matches[label] = next(iter(bounds))
                    else:
                        error = f"{label}: {len(bounds)} distinct visible bounds"
                if len(matches) == len(labels):
                    (out / f"{tag}.png").write_bytes(adb("exec-out", "screencap", "-p"))
                    return matches
            except (subprocess.SubprocessError, ET.ParseError) as exc:
                error = str(exc)
            time.sleep(1)
        (out / f"{tag}-failed.png").write_bytes(adb("exec-out", "screencap", "-p"))
        raise RuntimeError(f"{tag}: {error}")
    def tap(tag, label, together=()):
        x, y = screen(tag, (label, *together))[label]
        adb("shell", "input", "tap", str(x), str(y))
    tap("01-notas", "Pastas")
    tap("02-pastas", "Nova nota")
    tap("03-criar", "Tabela de dados", ("Nova pasta",))
    screen("04-painel", ("Criar tabela",))
    adb("shell", "input", "keyevent", "KEYCODE_BACK")
    tap("05-voltar", "Nova nota")
    tap("06-criar-de-novo", "Tabela de dados", ("Nova pasta",))
    screen("07-painel-reaberto", ("Criar tabela",))
    print("PASS: menu reached by native Android touch; panel reopened. "
          "Does not prove table creation, persistence, SAF or physical device.")

if __name__ == "__main__":
    main()
