#!/usr/bin/env python3
"""Laboratório guiado: edição offline na UI Android -> sync real -> UI Linux."""
import argparse
import contextlib
import hashlib
import json
import os
from pathlib import Path
import re
import secrets
import shutil
import socket
import subprocess
import tempfile
import time
import urllib.parse
import urllib.request
import zipfile

PKG = "app.urbe.nativepreview"
NAME = "ProvaA.md"
REMOTE = f"files/e2e-vault/{NAME}"


def cmd(*args, timeout=30, stdin=None, env=None):
    return subprocess.run(args, check=True, timeout=timeout, input=stdin,
                          stdout=subprocess.PIPE, stderr=subprocess.PIPE, env=env).stdout


def sha256(path):
    with path.open("rb") as handle:
        return hashlib.file_digest(handle, "sha256").hexdigest()


ARTIFACTS = ("apk", "desktop", "server")
MANIFEST_FORMAT = "numa.notes-lab-build/1"
PNG = b"\x89PNG\r\n\x1a\n"


def evidence_index(source_sha, artifacts, manifest=None):
    if manifest is None:
        origin = {"status": "operator_reported_only", "source_sha_reported": source_sha}
    else:
        wanted = {"format": MANIFEST_FORMAT, "source_sha": source_sha, "artifacts_sha256": artifacts}
        if manifest != wanted:
            raise ValueError("Manifesto de build não corresponde ao formato, SHA informado ou hashes dos três artefatos.")
        origin = {"status": "matches_unsigned_local_build_manifest", "source_sha_manifest": source_sha}
    return {
        "origin": origin, "artifacts_sha256": artifacts,
        "scope": "lab; notas Android emulador -> Linux; sem IdP, TLS, tabelas ou aparelho",
        "evidence_level": "partial_notes_lab_only", "proof_a_integral": False,
        "automated": [],
        "ui_operator_attestations": [],
        "captures": {"android": [], "linux": {"status": "not_attempted"}},
        "stage": "preflight", "outcome": "incomplete",
    }


def complete_notes_lab(index):
    # No successful path in this scope can approve the umbrella proof.
    index.update({"outcome": "passed_notes_lab_only", "evidence_level": "partial_notes_lab_only",
                  "proof_a_integral": False})

def record_ui_attestation(index, platform, observation):
    index["ui_operator_attestations"].append({
        "platform": platform, "observation": observation,
        "method": "operator_enter_after_prompt_not_automated",
    })


def capture_linux_window(pid, target, display_env, *, isolated=False):
    # Never capture the root window or choose a window by its title. Accept
    # exactly one visible X11 window whose _NET_WM_PID is our launched app.
    if not display_env.get("DISPLAY") or any(not shutil.which(n) for n in ("xprop", "import")):
        return {"status": "unavailable_x11_tools_or_display"}
    try:
        if shutil.which("xdotool"):
            windows = cmd("xdotool", "search", "--onlyvisible", "--pid", str(pid), env=display_env, timeout=5)
            ids = set(w for w in windows.decode("ascii").split() if w.isdecimal() and int(w) > 0)
        elif isolated and shutil.which("xwininfo"):
            # Listing top-level windows is acceptable only on a declared isolated display.
            windows = cmd("xwininfo", "-root", "-children", env=display_env, timeout=5)
            ids = {w.decode("ascii") for w in re.findall(rb"(?m)^\s+(0x[0-9a-f]+)\s+", windows)}
        else:
            return {"status": "unavailable_x11_tools_or_display"}
        verified = [w for w in ids if re.search(rb"_NET_WM_PID\(CARDINAL\) = " + str(pid).encode() + rb"\s*$",
                                               cmd("xprop", "-id", w, "_NET_WM_PID", env=display_env, timeout=5))]
        if len(verified) != 1:
            return {"status": "unavailable_unambiguous_app_window"}
        png = cmd("import", "-window", verified[0], "png:-", env=display_env, timeout=12)
        if not png.startswith(PNG):
            return {"status": "unavailable_invalid_png"}
        target.write_bytes(png)
    except (OSError, UnicodeError, subprocess.SubprocessError):
        return {"status": "unavailable_x11_capture_error"}
    return {"status": "captured_app_window", "file": target.name, "sha256": sha256(target)}

def verify_apk(path):
    with zipfile.ZipFile(path) as apk:
        if not any(name.startswith("lib/x86_64/") and name.endswith(".so") for name in apk.namelist()):
            raise RuntimeError("APK sem x86_64: compile com UrbeEmulatorBuild=true; não use a prévia ARM64.")


def wait_for(label, predicate, seconds=60):
    until = time.monotonic() + seconds
    while time.monotonic() < until:
        if predicate():
            return
        time.sleep(0.5)
    raise RuntimeError("Não observado: " + label)


def ask(instruction):
    input("\n" + instruction + "\nConfirme com Enter só depois de observar; Ctrl+C para interromper. ")


def port_for_local_server():
    with socket.socket() as reserved:
        reserved.bind(("127.0.0.1", 0))
        return reserved.getsockname()[1]


def terminate(process):
    if process and process.poll() is None:
        process.terminate()
        try:
            process.wait(timeout=10)
        except subprocess.TimeoutExpired:
            process.kill()
            process.wait()


def assert_records(records, baseline, offline, *, after, original=None):
    # A prefix typed offline can create a legitimate queued intermediate revision.
    # Keep the observed baseline fixed; do not replace it with a later body that
    # happens to contain the baseline marker. Before reconnect, no revision of
    # this record may advance. After reconnect, the full edit must be the latest
    # revision of that record and must occur only once in the complete history.
    def key(row):
        return row.get("recordId"), row.get("revision")

    base_marked = [d for d in records if baseline in (d.get("body") or "")]
    initial = [d for d in base_marked if offline not in (d.get("body") or "")
               and d.get("author") == "android-lab"]
    if not initial or len({d.get("recordId") for d in base_marked}) != 1:
        raise RuntimeError("Servidor não confirmou uma identidade inicial com autoria android-lab.")
    anchor = original if original is not None else key(initial[-1])
    if not all(anchor) or anchor not in [key(d) for d in initial]:
        raise RuntimeError("A revisão inicial observada não existe mais no histórico da mesma nota.")
    history = [d for d in records if d.get("recordId") == anchor[0]]
    edits = [d for d in records if offline in (d.get("body") or "")]
    if not after:
        if edits:
            raise RuntimeError("Servidor já tinha a edição antes da reconexão: controle offline falhou.")
        if key(history[-1]) != anchor:
            raise RuntimeError("Houve revisão da nota inicial antes de reconectar, ainda sem o marcador completo.")
        return anchor
    if original is None or len(edits) != 1 or edits[0].get("author") != "android-lab":
        raise RuntimeError("Edição ausente, duplicada ou sem autoria android-lab.")
    new_key = key(edits[0])
    if new_key[0] != anchor[0] or not new_key[1] or new_key[1] == anchor[1] or edits[0] is not history[-1]:
        raise RuntimeError("Edição não é a revisão mais recente e nova da mesma nota.")
    return new_key


def journey(opts, root, staged):
    data, evidence = root / "private", root / "evidence"
    data.mkdir(mode=0o700)
    evidence.mkdir(mode=0o700)
    base = "Antes" + secrets.token_hex(6)
    offline = "Offline" + secrets.token_hex(8)
    device = lambda *args, **kwargs: cmd(opts.adb, "-s", opts.serial, *args, **kwargs)

    def png(label):
        path = evidence / (label + ".png")
        photo = device("exec-out", "screencap", "-p")
        if not photo.startswith(PNG):
            raise RuntimeError("ADB não retornou uma captura PNG válida.")
        path.write_bytes(photo)
        staged["captures"]["android"].append({"file": path.name, "sha256": sha256(path)})

    def note_android():
        return device("exec-out", "run-as", PKG, "cat", REMOTE).decode("utf-8")

    def note_linux():
        path = vault / NAME
        return path.read_text(encoding="utf-8") if path.exists() else ""

    # Resolve names before starting either endpoint. Reject physical or pre-existing preview installs.
    if not re.fullmatch(r"emulator-\d+", opts.serial):
        raise RuntimeError("Use um emulador descartável explícito (emulator-NNNN), nunca um telefone.")
    if device("shell", "getprop", "ro.kernel.qemu").strip() != b"1":
        raise RuntimeError("O dispositivo selecionado não se identifica como emulador.")
    if device("shell", "getprop", "sys.boot_completed").strip() != b"1":
        raise RuntimeError("Emulador não terminou a inicialização.")
    if b"package:" + PKG.encode() in device("shell", "pm", "list", "packages", PKG).splitlines():
        raise RuntimeError("A prévia já existe neste emulador. Use uma instância limpa, sem apagar dados.")
    verify_apk(opts.apk)

    port = port_for_local_server()
    url = f"http://127.0.0.1:{port}"
    target = f"tcp:{port}"
    space = "prova-a-" + secrets.token_hex(6)
    android_key, linux_key = secrets.token_hex(16), secrets.token_hex(16)
    secrets_json = json.dumps([
        {"token": android_key, "principal": "android-lab", "spaces": {space: "rw"}},
        {"token": linux_key, "principal": "linux-lab", "spaces": {space: "rw"}},
    ])
    # No environment proxies: the test server is strictly local.
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))

    def pull():
        cursor = ""
        records = []
        for _ in range(10):
            params = "?type=numa.note&limit=100" + (
                "&cursor=" + urllib.parse.quote(cursor, safe="") if cursor else ""
            )
            req = urllib.request.Request(f"{url}/eco-sync/v1/spaces/{space}/pull" + params,
                                         headers={"Authorization": "Bearer " + linux_key})
            with opener.open(req, timeout=2) as conn:
                page = json.load(conn)
            records.extend(page["deltas"])
            if not page["hasMore"]:
                return records
            cursor = page["nextCursor"]
        raise RuntimeError("Mais de 1.000 deltas num espaço que deveria ser descartável.")

    def update(stage):
        staged["stage"] = stage
        (evidence / "result.json").write_text(json.dumps(staged, ensure_ascii=False, indent=2) + "\n",
                                              encoding="utf-8")
        print("OK:", stage, flush=True)

    def android_bridge(expected):
        return any(len(line.split()) >= 3 and line.split()[-2:] == [target.encode(), target.encode()]
                   for line in device("reverse", "--list").splitlines()) == expected

    env = dict(os.environ, ECO_SYNC_URL=url, ECO_SYNC_DB=str(data / "sync.db"),
               ECO_SYNC_DEV_TOKENS=secrets_json, DOTNET_CLI_TELEMETRY_OPTOUT="1")
    # Fresh XDG/HOME/fixture. No host credentials or product documents.
    home, vault = data / "home", data / "linux-vault"
    xdg = {"HOME": home, "XDG_CONFIG_HOME": home / "config", "XDG_DATA_HOME": home / "data",
           "XDG_CACHE_HOME": home / "cache", "XDG_STATE_HOME": home / "state"}
    for path in [*xdg.values(), vault, xdg["XDG_CONFIG_HOME"] / "Urbe"]:
        path.mkdir(parents=True, exist_ok=True)
    (xdg["XDG_CONFIG_HOME"] / "Urbe/native-vault.json").write_text(json.dumps({"Folder": str(vault)}))
    (vault / "SoLinux.md").write_text("# Nota inicial apenas do destino\n", encoding="utf-8")
    clean_env = {k: os.environ[k] for k in ["PATH", "DISPLAY", "XAUTHORITY", "LANG", "LC_ALL",
                                          "WAYLAND_DISPLAY", "XDG_RUNTIME_DIR", "FONTCONFIG_FILE"]
                 if k in os.environ}
    clean_env.update({k: str(v) for k, v in xdg.items()})
    installed = have_bridge = False
    server = desktop = None
    try:
        with (data / "server.log").open("wb") as log:
            server = subprocess.Popen([opts.dotnet, str(opts.server)], cwd=data, env=env,
                                      stdout=log, stderr=subprocess.STDOUT)

        def ready():
            if server.poll() is not None:
                raise RuntimeError("Servidor local saiu; leia private/server.log sem divulgar segredos.")
            try:
                with opener.open(url + "/eco-sync/v1/info", timeout=1) as conn:
                    return conn.status == 200 and bool(json.load(conn))
            except OSError:
                return False

        wait_for("servidor real no loopback", ready, seconds=35)
        if pull():
            raise RuntimeError("Espaço de teste não estava vazio.")
        device("reverse", "--no-rebind", target, target)
        have_bridge = True
        wait_for("ponte Android localhost", lambda: android_bridge(True), seconds=5)
        device("install", str(opts.apk), timeout=180)
        installed = True
        device("shell", "run-as", PKG, "mkdir", "-p", "files/e2e-vault")
        # adb run-as apenas prepara e observa os dados sintéticos. A edição investigada é feita na UI.
        device("shell", f'run-as {PKG} sh -c "cat > {REMOTE}"',
               stdin=(f"# Nota de laboratório\n\n{base}\n").encode())
        device("shell", "monkey", "-p", PKG, "-c", "android.intent.category.LAUNCHER", "1")
        with (data / "linux.log").open("wb") as log:
            desktop = subprocess.Popen([str(opts.desktop)], cwd=data, env=clean_env,
                                       stdout=log, stderr=subprocess.STDOUT)

        def insist_alive():
            if desktop.poll() is not None:
                raise RuntimeError("A UI Linux saiu; consulte private/linux.log.")
            device("shell", "pidof", PKG)

        ask(f"Configure a Sincronização nos dois apps na interface, com {url}, espaço {space}."
            f"\nTokens temporários, NÃO copiar para evidências: Android {android_key}; Linux {linux_key}."
            "\nSalve, use Sincronizar agora no Android e depois no Linux."
            "\nVerifique no Linux que a nota ProvaA apareceu. Feche a aba da nota no Linux antes de continuar.")
        record_ui_attestation(staged, "linux", "nota inicial apareceu na interface e a aba foi fechada")
        insist_alive()
        wait_for("Linux recebeu a nota inicial", lambda: base in note_linux())
        original = assert_records(pull(), base, offline, after=False)
        staged["automated"].append("baseline: arquivo do vault Linux + registro do servidor com autoria android-lab")
        update("baseline_comprovada_em_arquivo_e_servidor")

        # Removing an adb reverse listener does not guarantee that already
        # established connections are closed. End this app process first.
        device("shell", "am", "force-stop", PKG)
        device("reverse", "--remove", target)
        have_bridge = False
        wait_for("ponte ao servidor desligada", lambda: android_bridge(False), seconds=5)

        def insist_endpoint_down():
            probe = subprocess.run(
                [opts.adb, "-s", opts.serial, "shell",
                 f"printf 'GET /eco-sync/v1/info HTTP/1.0\r\n\r\n' | toybox nc -w 2 127.0.0.1 {port}"],
                stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=10,
            )
            if probe.returncode == 0 or b"Connection refused" not in probe.stderr:
                raise RuntimeError("Endpoint Android não teve nova conexão recusada; controle offline inválido.")
        insist_endpoint_down()
        component = device("shell", "cmd", "package", "resolve-activity", "--brief", PKG).decode().splitlines()[-1].strip()
        if not component.startswith(PKG + "/"):
            raise RuntimeError("Componente principal Android não resolvido.")
        device("shell", "am", "start", "-n", component)
        staged["automated"].append("isolação: processo Android encerrado antes de remover a ponte e nova conexão local recusada")
        update("ponte_desligada_sem_conexao_anterior")
        ask("Android desconectado do servidor de sync. Abra ProvaA pela lista e edite em Fonte."
            f"\nAcrescente numa linha e salve na UI: {offline}"
            "\nUse Sincronizar agora, verifique que não sincronizou e feche/reabra a nota pela interface.")
        record_ui_attestation(staged, "android", "marcador editado e salvo pela interface, não pelo ADB")
        insist_alive()
        wait_for("edição offline gravada pelo editor Android", lambda: offline in note_android())
        if offline in note_linux():
            raise RuntimeError("Linux já tinha o marcador com a ponte removida.")
        assert_records(pull(), base, offline, after=False, original=original)
        device("shell", "am", "force-stop", PKG)
        insist_endpoint_down()
        device("shell", "am", "start", "-n", component)
        ask("Ainda sem ponte: reabra ProvaA no Android depois de reiniciar o app e confira o marcador.")
        record_ui_attestation(staged, "android", "marcador visível após reiniciar sem ponte")
        insist_alive()
        wait_for("marcador persistiu depois de reabrir Android", lambda: offline in note_android())
        if not android_bridge(False) or offline in note_linux():
            raise RuntimeError("Conectividade ou destino mudaram antes da reconexão prevista.")
        assert_records(pull(), base, offline, after=False, original=original)
        png("01-android-offline-reaberto")
        staged["automated"].append("offline: sem ponte, marcador no arquivo Android após reiniciar, ausente no arquivo Linux e no servidor")
        update("offline_comprovado_no_arquivo_apos_reinicio")

        device("reverse", "--no-rebind", target, target)
        have_bridge = True
        wait_for("ponte reconectada", lambda: android_bridge(True), seconds=5)
        ask("Ponte reconectada. Use Sincronizar agora no Android e depois no Linux."
            f"\nAbra ProvaA no Numa Linux e confira na tela o novo marcador: {offline}"
            "\nNo Android, garanta que a nota editada apareça para a captura.")
        record_ui_attestation(staged, "linux", "marcador novo conferido na nota aberta na interface")
        insist_alive()
        wait_for("Linux recebeu edição após reconexão", lambda: offline in note_linux())
        edit = assert_records(pull(), base, offline, after=True, original=original)
        staged["captures"]["linux"] = capture_linux_window(
            desktop.pid, evidence / "02-linux-app.png", clean_env, isolated=opts.isolated_x11_capture)
        print("Captura Linux:", staged["captures"]["linux"]["status"], flush=True)
        ask("Repita Sincronizar agora nos dois clientes e espere ambos terminarem, sem editar a nota.")
        insist_alive()
        if assert_records(pull(), base, offline, after=True, original=original) != edit:
            raise RuntimeError("Revisão mudou novamente no segundo sync sem edição.")
        if offline not in note_linux():
            raise RuntimeError("Marcador não permaneceu no destino após segundo sync.")
        png("02-android-reconectado")
        complete_notes_lab(staged)
        staged["automated"].append("reconexão: marcador no arquivo Linux e no log do servidor; ID, revisão e autoria verificados, sem duplicata após segundo sync")
        update("nota_confirmada_em_arquivos_e_servidor")
        print("PASS: fatia de notas (emulador + desktop). Não valida login real, tabelas ou aparelho.")
    finally:
        terminate(desktop)
        terminate(server)
        if have_bridge:
            with contextlib.suppress(subprocess.SubprocessError):
                device("reverse", "--remove", target)
        if installed:
            with contextlib.suppress(subprocess.SubprocessError):
                device("uninstall", PKG)
        # Do not print local logs (they remain in private/). Credentials are ephemeral and the authority is gone.


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--apk", type=Path, required=True, help="APK x86_64 depurável, da mesma revisão")
    p.add_argument("--desktop", type=Path, required=True, help="executável Linux publicado da mesma revisão")
    p.add_argument("--server", type=Path, required=True, help="Ecosystem.Sync.Server.dll publicado da mesma revisão")
    p.add_argument("--serial", required=True, help="ADB serial de emulador dedicado e limpo")
    p.add_argument("--source-sha", required=True, help="SHA declarado; só vinculado quando confrontado com manifesto local")
    p.add_argument("--build-manifest", type=Path, help="manifesto local opcional do build-prova-a.sh")
    p.add_argument("--isolated-x11-capture", action="store_true",
                   help="permite xwininfo se DISPLAY for dedicado, sem outras aplicações ou dados")
    p.add_argument("--adb", default="adb")
    p.add_argument("--dotnet", default="dotnet")
    p.add_argument("--output", type=Path, required=True, help="diretório dentro do qual criar a execução")
    opts = p.parse_args()
    if not re.fullmatch(r"[a-f0-9]{40}", opts.source_sha):
        p.error("--source-sha deve ser um SHA completo")
    for name in ("apk", "desktop", "server"):
        path = getattr(opts, name).resolve(strict=True)
        if not path.is_file():
            p.error(f"--{name} precisa apontar para um arquivo")
        setattr(opts, name, path)
    try:
        verify_apk(opts.apk)
        manifest = json.loads(opts.build_manifest.read_text(encoding="utf-8")) if opts.build_manifest else None
        if opts.build_manifest and not isinstance(manifest, dict):
            raise ValueError("Manifesto de build não é um objeto JSON.")
        matrix = evidence_index(opts.source_sha, {n: sha256(getattr(opts, n)) for n in ARTIFACTS}, manifest)
    except (OSError, RuntimeError, ValueError, zipfile.BadZipFile) as error:
        p.error(str(error))
    if not os.isatty(0):
        p.error("o laboratório é guiado; execute num terminal com as duas interfaces visíveis")
    opts.output.mkdir(parents=True, exist_ok=True)
    root = Path(tempfile.mkdtemp(prefix="prova-a-", dir=opts.output)).resolve()
    print("Evidência:", root / "evidence", flush=True)
    try:
        journey(opts, root, matrix)
    except (OSError, RuntimeError, ValueError, subprocess.SubprocessError, KeyboardInterrupt, EOFError) as e:
        # Subprocess exceptions may contain command output/argv: record only status of a failed invocation.
        problem = type(e).__name__ if isinstance(e, subprocess.SubprocessError) else str(e) or type(e).__name__
        matrix.update({"error": problem, "outcome": "incomplete"})
        (root / "evidence" / "result.json").write_text(json.dumps(matrix, ensure_ascii=False, indent=2) + "\n")
        print("INCOMPLETO:", problem)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
