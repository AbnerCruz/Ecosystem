#!/usr/bin/env python3
"""Review a pinned Sync/Android handoff. Only enable can change an existing, verified Numa registration."""
import argparse
import hashlib
from http.client import HTTPException, HTTPSConnection
import json
import os
from pathlib import Path
import re
import runpy
import subprocess
import sys
from urllib.parse import urlsplit

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[2]
OPS = runpy.run_path(str(HERE / "numa-ops.py"))
IDP = runpy.run_path(str(OPS["PROFILE"]))
Refused = IDP["Refused"]
ISSUER = "https://conta.abicruz.com.br/realms/eco"
OPTION = "A — Adotar o conjunto para uma instância ativa"
ADR = "docs/adr/0059-cofre-da-conta-abi-no-numa.md"


def require(condition, message):
    if not condition:
        raise Refused(message)


def read_json(raw):
    return json.loads(raw, object_pairs_hook=OPS["unique"])


DIRECT_DEC_0078_SOURCE = "https://github.com/AbnerCruz/Ecosystem/pull/1239#issuecomment-7966865592"


def direct_dec0078(row, name, option, record_text):
    """Accept only the canonical record of this specific direct owner response."""
    if (name != "DEC-0078" or option != OPTION or row.get("decidedAt") != "2026-12-22"
            or row.get("decision") != OPTION + " (confirmada diretamente pelo proprietário no ChatGPT; registro "
                + DIRECT_DEC_0078_SOURCE + ")."):
        return False
    lines = record_text.splitlines()
    if not lines or lines[0] != "# Resposta à DEC-0078 — alternativa A":
        return False
    expected = {
        "- **Autor:**": "- **Autor:** Abner Cruz, proprietário.",
        "- **Momento:**": "- **Momento:** 22/12/2026, 17h36 BRT.",
        "- **Alternativa:**": "- **Alternativa:** A — Adotar o conjunto para uma instância ativa.",
        "- **Resposta selecionada:**": "- **Resposta selecionada:** “Aprovo essa combinação definitiva”.",
        "- **Registro da resposta:**": "- **Registro da resposta:** " + DIRECT_DEC_0078_SOURCE,
    }
    return all([line for line in lines if line.startswith(prefix)] == [value]
               for prefix, value in expected.items())


def decision(entries, name, option):
    rows = [d for d in entries if d["id"] == name]
    record = f"docs/governance/responses/{name}.md"
    path = ROOT / record
    failure = f"{name}: alternativa A sem aceite registrado para esta composição"
    require(len(rows) == 1 and rows[0].get("status") == "decided"
            and rows[0].get("record") == record and path.is_file(), failure)
    row = rows[0]
    if row.get("decision", "").startswith(
            "Alternativa A — " + option + " (escolhida pelo proprietário pelo portal; Issue "):
        return
    # communication.md §9 permits a direct response, but only this exact
    # DEC-0078 source and response have been recorded. Catalog approvals
    # still require the same exact portal option and digest as before.
    require(name == "DEC-0078" and not path.is_symlink()
            and direct_dec0078(row, name, option, path.read_text("utf-8")), failure)


def authority():
    decisions = read_json((ROOT / "docs/governance/decisions.json").read_bytes())["decisions"]
    decision(decisions, "DEC-0078", OPTION)
    require(re.search(r"(?m)^## Status\s+Aceito\b", (ROOT / ADR).read_text("utf-8")),
            "ADR-0059 pendente de aceite")
    catalog = read_json((ROOT / "docs/architecture/hub-android-products.json").read_bytes())
    rows = [p for p in catalog if p["ProductId"] == "urbe"]
    require(len(rows) == 1 and rows[0]["PublicDevelopmentKey"] is False,
            "Catálogo do AbiHub sem identidade privada única para o Numa")
    app = rows[0]
    # Same restricted ASCII tuple and exact portal decision as InstallationPolicy.ApprovalOptionFor.
    package, cert = app["PackageId"], app["CertificateSha256"].replace(":", "").upper()
    channel, approval, source = app["TagPrefix"], app["ApprovalDecision"], app["IdentitySource"]
    require(re.fullmatch(r"[A-Za-z][A-Za-z0-9_]*(\.[A-Za-z][A-Za-z0-9_]*)+", package)
            and re.fullmatch(r"[0-9A-F]{64}", cert) and re.fullmatch(r"DEC-[0-9]{4}", approval)
            and re.fullmatch(r"[A-Za-z0-9._-]+", channel)
            and app["Repository"] == "AbnerCruz/Ecosystem"
            and source == "apps/urbe/csharp/src/Urbe.Android/Urbe.Android.csproj",
            "Origem, canal ou identidade inválida no catálogo")
    identity = ["urbe", package, app["Repository"], channel, cert, approval, source, "private"]
    binding = OPS["digest"](json.dumps(identity, separators=(",", ":")).encode("ascii")).upper()
    option = (f"A — Aprovar urbe, {package}, {app['Repository']}, {channel}, certificado {cert}"
              f" (chave privada); configuração SHA-256 {binding}")
    require(app["ApprovalOption"] == option, "Aprovação divergente da identidade no catálogo")
    decision(decisions, approval, option)
    return package, cert


def checked_registration(args):
    package, cert = authority()
    record, _, keys_fd = OPS["inputs"](args.kit, args.review_sha256)
    os.close(keys_fd)
    require(record["listen"] == "unix:/run/eco-sync.sock", "Socket operacional do Sync divergente")
    with OPS["regular"](args.kit / OPS["ARCHIVE"], 256 << 20).open("rb") as stream:
        require(hashlib.file_digest(stream, "sha256").hexdigest() == record[OPS["ARCHIVE"]],
                "Pacote do serviço divergente")
    raw, profile, (realm, client, audience, redirect) = IDP["read_profile"](
        args.kit / "NumaAndroid.profile", record["NumaAndroid.profile"])
    require(raw == ("|".join(profile) + "\n").encode("utf-8") and profile[:3] == [package, cert, ISSUER],
            "O registro diverge do pacote, certificado ou emissor aprovado")
    evidence = read_json(OPS["checked"](args.device, args.device_sha256))
    expected = {"apk": args.apk_sha256, "assetlinks": args.assetlinks_sha256, "package": package,
                "certificate": cert, "verified": profile[5], "NumaAndroid.profile": record["NumaAndroid.profile"],
                "NumaSync.profile": record["NumaSync.profile"]}
    require(set(evidence) == {*expected, "versionName", "versionCode"}
            and all(evidence[k] == v for k, v in expected.items())
            and re.fullmatch(r"[1-9][0-9]*", evidence["versionCode"])
            and re.fullmatch(r"[A-Za-z0-9.+_-]+", evidence["versionName"]),
            "Recibo do Android não corresponde ao APK, domínio e perfis revisados")
    return realm, IDP["representation"](client, audience, redirect)


def public_read(url, status, *, sync=False):
    # Only URLs assembled from the pinned profiles. No redirects, cookies,
    # administrative credentials or tokens on the public connection.
    endpoint = urlsplit(url)
    require(endpoint.scheme == "https" and endpoint.hostname and not endpoint.username
            and not endpoint.query and not endpoint.fragment, "Origem HTTPS inválida")
    connection = HTTPSConnection(endpoint.hostname, endpoint.port, timeout=12)
    try:
        connection.request("GET", endpoint.path, headers={"Accept": "application/json", "Connection": "close"})
        response = connection.getresponse()
        require(response.status == status, "Resposta inesperada da rota pública")
        if sync:
            require(response.getheader("Cache-Control") == "no-store"
                    and (status != 401 or response.getheader("WWW-Authenticate") == "Bearer"),
                    "Proteções da origem do Sync divergentes")
        data = response.read(256 * 1024 + 1)
        require(0 < len(data) <= 256 * 1024, "Resposta pública ausente ou excessiva")
        return data
    finally:
        connection.close()


def routes(args):
    review = read_json(OPS["checked"](args.kit / "review.json", args.review_sha256))
    origin, _ = IDP["read_sync_profile"](args.kit / "NumaSync.profile", review["NumaSync.profile"])
    dal = public_read(ISSUER.split("/realms/")[0] + "/.well-known/assetlinks.json", 200)
    require(OPS["digest"](dal) == args.assetlinks_sha256, "Associação do domínio mudou desde a prova Android")
    doc = read_json(public_read(ISSUER + "/.well-known/openid-configuration", 200))
    protocol = ISSUER + "/protocol/openid-connect/"
    require(doc["issuer"] == ISSUER and "S256" in doc["code_challenge_methods_supported"]
            and all(doc[field] == protocol + suffix for field, suffix in (
                ("authorization_endpoint", "auth"), ("token_endpoint", "token"),
                ("revocation_endpoint", "revoke"), ("jwks_uri", "certs"))),
            "Descoberta OIDC, revogação ou PKCE S256 divergentes")
    # Never follow an arbitrary URI from discovery. Ignore the IdP's encryption keys.
    published = read_json(public_read(protocol + "certs", 200))["keys"]
    reviewed = read_json(OPS["checked"](args.kit / "public.jwks.json", review["public.jwks.json"]))["keys"]

    def signing(keys):
        rows = [(k["kid"], k["n"], k["e"]) for k in keys if k["kty"] == "RSA"
                and k.get("use", "sig") == "sig" and k.get("alg", "RS256") == "RS256"]
        require(rows and len({r[0] for r in rows}) == len(rows), "Chaves de assinatura ambíguas")
        return sorted(rows)

    require(signing(published) == signing(reviewed), "Chaves públicas de assinatura divergentes")
    info = read_json(public_read(origin + "eco-sync/v1/info", 200, sync=True))
    require(info["contract"] == "eco-sync" and info["version"] == "1.0"
            and info["maxBodyBytes"] == 1048576 and info["maxPullLimit"] == 500,
            "Contrato ou limites do Sync divergentes")
    require("error" in read_json(public_read(origin + "eco-sync/v1/me/vault", 401, sync=True)),
            "Descoberta sem autorização não foi recusada")


def enable(args, realm, expected):
    def inspect():
        return IDP["inspect_client"](args, realm, expected, existing_id=args.staged_id)

    enabled, change = inspect()
    if enabled:
        print("Cliente Numa já habilitado e conferido")
        return
    try:
        change(True)
        require(inspect()[0], "Habilitação não confirmada")
    except (Exception, KeyboardInterrupt):
        # Never retarget a replacement client, even if the first update timed out.
        try:
            change(False)
            require(not inspect()[0], "Reversão não confirmada")
        except (Exception, KeyboardInterrupt):
            raise Refused("Estado incerto. Interrompa a operação e confira o UUID no realm.") from None
        raise Refused("Ativação falhou. Cliente conferido desativado.") from None
    print("Cliente Numa habilitado e relido. Nenhuma concessão emitida.")


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    modes = cli.add_subparsers(dest="mode", required=True)
    modes.add_parser("authority")
    for mode in ("check", "check-routes", "enable"):
        cmd = modes.add_parser(mode)
        cmd.add_argument("kit", type=Path)
        cmd.add_argument("device", type=Path)
        for name in ("review", "device", "apk", "assetlinks"):
            cmd.add_argument("--" + name + "-sha256", required=True)
    cmd.add_argument("--staged-id", required=True)
    cmd.add_argument("--kcadm", type=Path, required=True)
    cmd.add_argument("--admin-config", type=Path, required=True)
    cmd.add_argument("--admin-origin", required=True)
    args = cli.parse_args()
    if args.mode == "authority":
        authority()
        print("Decisões de composição e de instalação presentes")
        return
    require(all(OPS["HEX"].fullmatch(pin) for pin in (
        args.review_sha256, args.device_sha256, args.apk_sha256, args.assetlinks_sha256)), "SHA-256 inválido")
    realm, expected = checked_registration(args)
    if args.mode == "check":
        print("Registros conferidos offline. Administração não executada.")
        return
    routes(args)
    if args.mode == "check-routes":
        print("Rotas públicas conferidas. Administração não executada.")
    else:
        enable(args, realm, expected)


if __name__ == "__main__":
    try:
        main()
    except Refused as error:
        sys.exit(str(error))
    except (OSError, ValueError, KeyError, TypeError, AttributeError, HTTPException, subprocess.SubprocessError):
        sys.exit("Kit de operação, registro ou resposta administrativa inválidos ou indisponíveis")
