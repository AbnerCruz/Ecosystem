#!/usr/bin/env python3
"""Prepare or stage a disabled Numa client in an existing Keycloak realm."""
import argparse
import hashlib
import ipaddress
import json
import os
from pathlib import Path
import re
import subprocess
import sys
from urllib.parse import urlsplit

FIELDS = ("Package", "SigningSha256", "Issuer", "Client", "Audience", "AppLinkHost", "CallbackPath")


class Refused(Exception):
    pass


def profile(values):
    if len(values) != len(FIELDS) or any(
        not value or any(c.isspace() or c in "|;'<>$" for c in value) for value in values
    ):
        raise Refused("Missing or malformed public Numa profile")
    package, fingerprint, issuer, client, audience, host, path = values
    match = re.fullmatch(r"https://([a-z0-9.-]+)/realms/([A-Za-z0-9_-]+)", issuer)
    if (not match or not re.fullmatch(r"[0-9A-F]{64}", fingerprint)
            or not valid_host(host) or not valid_host(match[1])
            or not re.fullmatch(r"(/[A-Za-z0-9_-]+)+", path)
            or not re.fullmatch(r"[A-Za-z][A-Za-z0-9_]*(\.[A-Za-z][A-Za-z0-9_]*)+", package)
            or not all(re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9._-]{0,127}", item)
                       for item in (client, audience))):
        raise Refused("Invalid private Numa registration")
    if (package.lower().startswith(("app.urbe.nativepreview", "app.urbe.csharp", "io.ecosystem.hub"))
            or "eco-hub" in (client.lower(), audience.lower()) or path.lower().startswith("/hub/")):
        raise Refused("Expected distinct Numa client, audience, application and HTTPS return")
    return match[2], client, audience, f"https://{host}{path}"


def valid_host(host):
    return len(host) <= 253 and all(
        re.fullmatch(r"[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?", label) for label in host.split(".")
    )


def sync_profile(origin, instance):
    if origin is None and instance is None:
        return None
    if not origin or not instance or not re.fullmatch(r"[A-Za-z0-9._:-]{1,64}", instance):
        raise Refused("Expected the complete public Numa Sync origin and instance")
    try:
        url = urlsplit(origin)
        host = url.hostname or ""
        port = url.port
    except ValueError as error:
        raise Refused("Expected a canonical HTTPS Numa Sync origin") from error
    try:
        ip = ipaddress.ip_address(host)
        authority = f"[{ip.compressed}]" if ip.version == 6 else str(ip)
    except ValueError:
        if not valid_host(host) or host.rsplit(".", 1)[-1].isdigit():
            raise Refused("Expected a canonical HTTPS Numa Sync origin")
        authority = host
    if port not in (None, 443):
        authority += f":{port}"
    if "%" in host or port == 0 or origin != f"https://{authority}/":
        raise Refused("Expected a canonical HTTPS Numa Sync origin")
    return f"{origin}|{instance}"


def read_sync_profile(path, expected):
    """Return the approved (origin, instance) from an exact UTF-8/LF record."""
    raw = path.read_bytes()
    if hashlib.sha256(raw).hexdigest() != expected:
        raise Refused("Numa Sync profile does not match the reviewed SHA-256")
    parts = raw.decode("utf-8").removesuffix("\n").split("|")
    if len(parts) != 2:
        raise Refused("Expected exactly one public Numa Sync profile record")
    origin, instance = parts
    if raw != (sync_profile(origin, instance) + "\n").encode("utf-8"):
        raise Refused("Expected a canonical UTF-8/LF Numa Sync profile record")
    return origin, instance


def mapper(name, kind, **config):
    return {
        "name": name, "protocol": "openid-connect", "protocolMapper": kind,
        "config": {"access.token.claim": "true", "id.token.claim": "false", **config},
    }


def representation(client, audience, redirect):
    return {
        "clientId": client,
        "protocol": "openid-connect",
        "enabled": False,
        "publicClient": True,
        "standardFlowEnabled": True,
        "directAccessGrantsEnabled": False,
        "implicitFlowEnabled": False,
        "serviceAccountsEnabled": False,
        "fullScopeAllowed": False,
        "consentRequired": False,
        "redirectUris": [redirect],
        "webOrigins": [],
        "attributes": {
            "pkce.code.challenge.method": "S256",
            "access.token.header.type.rfc9068": "true",
            "oauth2.device.authorization.grant.enabled": "false",
            "oidc.ciba.grant.enabled": "false",
        },
        "defaultClientScopes": ["basic"],
        "optionalClientScopes": [],
        "protocolMappers": [
            mapper("numa-client-id", "oidc-hardcoded-claim-mapper", **{
                "claim.name": "client_id", "claim.value": client, "jsonType.label": "String",
                "userinfo.token.claim": "false",
            }),
            mapper("numa-sync-audience", "oidc-audience-mapper", **{
                "included.custom.audience": audience,
            }),
        ],
    }


def read_profile(path, expected):
    raw = path.read_bytes()
    if hashlib.sha256(raw).hexdigest() != expected:
        raise Refused("Numa profile does not match the reviewed SHA-256")
    entries = raw.decode("utf-8").splitlines()
    if len(entries) != 1:
        raise Refused("Expected exactly one public profile record")
    fields = entries[0].split("|")
    return raw, fields, profile(fields)


def inspect_client(args, realm, expected, *, existing_id=None):
    """Stage disabled, or inspect only the specific registration selected by the operator."""
    admin = urlsplit(args.admin_origin)
    if (admin.scheme not in ("http", "https")
            or not re.fullmatch(r"(?:127[.]0[.]0[.]1|\[::1\])(?::[0-9]{1,5})?", admin.netloc)
            or admin.path or admin.query or admin.fragment or admin.port == 0):
        raise Refused("Administrative origin must be explicit loopback")
    if args.kcadm.name != "kcadm.sh" or not args.kcadm.is_absolute() or not args.admin_config.is_absolute():
        raise Refused("Provide absolute paths for official kcadm.sh and its preauthorized config")

    def invoke(command, endpoint, *options, payload=None):
        result = subprocess.run(
            [str(args.kcadm), command, endpoint, "--config", str(args.admin_config),
             "--server", args.admin_origin, *options],
            input=None if payload is None else json.dumps(payload), text=True,
            capture_output=True, timeout=30, check=False,
        )
        if result.returncode:
            raise Refused(f"Keycloak administrative {command} failed ({result.returncode})")
        if command == "get":
            return json.loads(result.stdout)
        return None

    policy = {
        "realm": realm, "defaultSignatureAlgorithm": "RS256",
        "revokeRefreshToken": True, "refreshTokenMaxReuse": 0,
    }
    found_policy = invoke("get", f"realms/{realm}", "--fields", ",".join(policy))
    if any(found_policy.get(key) != value for key, value in policy.items()):
        raise Refused("Existing realm does not match the reviewed signing and refresh-rotation policy")

    def query(path, *options):
        return invoke("get", path, "-r", realm, *options)

    client = expected["clientId"]

    def lookup():
        clients = query("clients", "-q", f"clientId={client}", "--fields", "id,clientId")
        if len(clients) > 1 or any(row.get("clientId") != client for row in clients):
            raise Refused("Ambiguous Numa client lookup")
        return clients

    # Check the shared built-in scope in read-only mode. It supplies sub and
    # must not add an audience or replace the dedicated access-token client_id.
    scopes = query("client-scopes", "--fields", "id,name")
    basic = [scope["id"] for scope in scopes if scope.get("name") == "basic"]
    if len(basic) != 1 or not safe_id(basic[0]):
        raise Refused("Expected the existing basic OIDC scope")
    # kcadm 26.8.3 filters fields locally. A selected object without an
    # explicit child projection becomes {}, not the server representation.
    mappers = query(f"client-scopes/{basic[0]}/protocol-mappers/models", "--fields", "protocolMapper,config(*)")
    if (not any(m.get("protocolMapper") == "oidc-sub-mapper" for m in mappers)
            or any("audience" in m.get("protocolMapper", "")
                   or m.get("config", {}).get("claim.name") in ("aud", "client_id") for m in mappers)):
        raise Refused("Unexpected subject, audience or client ID mappers in the basic scope")

    clients = lookup()
    created = not clients
    if existing_id is not None and (not safe_id(existing_id) or not clients
                                    or clients[0].get("id") != existing_id):
        raise Refused("The reviewed Numa registration is absent or has changed")
    if created:
        invoke("create", "clients", "-r", realm, "-f", "-", payload=expected)
        clients = lookup()
    if len(clients) != 1 or not safe_id(clients[0].get("id")):
        raise Refused("Expected one identifiable Numa client after staging")
    endpoint = f"clients/{clients[0]['id']}"
    excluded = {"protocolMappers", "defaultClientScopes", "optionalClientScopes"}
    keys = {key: value for key, value in expected.items() if key not in excluded}
    actual = query(endpoint, "--fields", ",".join("attributes(*)" if key == "attributes" else key for key in keys))
    if existing_id is not None:
        keys.pop("enabled")
        if type(actual.get("enabled")) is not bool:
            raise Refused("Missing Numa activation state")
    attributes = keys.pop("attributes")
    for key, value in keys.items():
        if actual.get(key) != value:
            raise Refused(f"Staged Numa client differs in {key}; no update attempted")
    if any(actual.get("attributes", {}).get(key) != value for key, value in attributes.items()):
        raise Refused("Staged Numa client differs in managed attributes; no update attempted")
    for ending, names in (("default-client-scopes", ["basic"]), ("optional-client-scopes", [])):
        if sorted(row["name"] for row in query(f"{endpoint}/{ending}", "--fields", "name")) != names:
            raise Refused(f"Unexpected {ending}; no update attempted")
    mapper_fields = "name,protocol,protocolMapper,config(*)"
    expected_mappers = sorted([
        m | {"config": m["config"] | {"userinfo.token.claim": "false"}}
        if m["protocolMapper"] == "oidc-audience-mapper" else m
        for m in expected["protocolMappers"]
    ], key=lambda m: m["name"])
    # In a real Keycloak 26.8.3 realm the client GET materializes the false
    # UserInfo default on the audience mapper. Its separate mapper endpoint
    # calls getEffectiveModel(), adding the true access-token introspection
    # default. Verify both exact shapes, not a filtered/normalized response.
    stored = query(endpoint, "--fields", f"protocolMappers({mapper_fields})")
    if sorted(stored.get("protocolMappers", []), key=lambda m: m["name"]) != expected_mappers:
        raise Refused("Unexpected Numa token mappers; no update attempted")
    effective_expected = [
        m | {"config": m["config"] | {"introspection.token.claim": "true"}}
        for m in expected_mappers
    ]
    mappers = query(f"{endpoint}/protocol-mappers/models", "--fields", mapper_fields)
    if sorted(mappers, key=lambda m: m["name"]) != effective_expected:
        raise Refused("Unexpected Numa effective token mappers; no update attempted")
    if existing_id is None:
        print("Disabled Numa client staged" if created else "Disabled Numa client already matches")
        print("Registration ID: " + clients[0]["id"])
        return

    def set_enabled(value):
        # kcadm's standard merge updates just this attribute on the pinned UUID.
        invoke("update", endpoint, "-r", realm, "-s", "enabled=" + ("true" if value else "false"))

    return actual["enabled"], set_enabled


def safe_id(value):
    return isinstance(value, str) and re.fullmatch(r"[0-9A-Za-z_-]+", value)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="mode", required=True)
    commands.add_parser("profile-from-env")
    commands.add_parser("sync-profile-from-env")
    for mode in ("render", "stage-disabled"):
        command = commands.add_parser(mode)
        command.add_argument("profile", type=Path)
        command.add_argument("--sha256", required=True)
    command.add_argument("--kcadm", type=Path, required=True)
    command.add_argument("--admin-config", type=Path, required=True)
    command.add_argument("--admin-origin", required=True)
    command = commands.add_parser("release-profile")
    command.add_argument("profile", type=Path)
    command.add_argument("--sha256", required=True)
    command.add_argument("--beta-certificate", type=Path, required=True)
    command = commands.add_parser("release-sync-profile")
    command.add_argument("profile", type=Path)
    command.add_argument("--sha256", required=True)
    args = parser.parse_args()
    if args.mode == "profile-from-env":
        values = [os.environ.get("Numa" + field, "") for field in FIELDS]
        profile(values)
        print("|".join(values))
        return
    if args.mode == "sync-profile-from-env":
        record = sync_profile(os.environ.get("NUMA_SYNC_ORIGIN"), os.environ.get("NUMA_SYNC_INSTANCE"))
        if record is not None:
            print(record)
        return
    if args.mode == "release-sync-profile":
        origin, instance = read_sync_profile(args.profile, args.sha256)
        sys.stdout.buffer.write(f"{origin}|{instance}\n".encode("utf-8"))
        return
    raw, fields, (realm, client, audience, redirect) = read_profile(args.profile, args.sha256)
    if args.mode in ("release-profile", "stage-disabled"):
        # Even a disabled registration is a write to the existing realm. Check the
        # exact same reviewed bytes before invoking the administrative client.
        beta_file = (args.beta_certificate if args.mode == "release-profile" else
                     Path(__file__).resolve().parents[3] / "apps/urbe/tools/urbe-dev.certificate.sha256")
        beta = "".join(beta_file.read_text(encoding="ascii").split()).replace(":", "").upper()
        if not re.fullmatch(r"[0-9A-F]{64}", beta) or fields[1] == beta:
            raise Refused("An approved production Numa signer distinct from the beta is required")
        if urlsplit(fields[2]).netloc != fields[5]:
            raise Refused("Production Numa App Link and issuer must share the approved HTTPS authority")
        if args.mode == "release-profile":
            sys.stdout.buffer.write(raw)
            return
    expected = representation(client, audience, redirect)
    if args.mode == "render":
        print(json.dumps(expected, indent=2))
    else:
        inspect_client(args, realm, expected)


if __name__ == "__main__":
    try:
        main()
    except Refused as error:
        sys.exit(str(error))
    except (OSError, ValueError, KeyError, TypeError, AttributeError, subprocess.SubprocessError):
        sys.exit("Numa registration input or administrative result unavailable or malformed")
