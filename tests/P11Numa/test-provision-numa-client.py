"""Exercise the operator entry point with a disposable, network-free kcadm substitute."""
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

TOOL = Path(__file__).resolve().parents[2] / "platform/eco-sync/tools/provision-numa-client.py"
PROFILE = ("org.example.numa|" + "1" * 64
           + "|https://account.example/realms/eco|example-numa|example-sync"
           + "|account.example|/numa/account/callback\n")
KCADM = """#!/usr/bin/env python3
from pathlib import Path
import json
import re
import sys

command, route, *options = sys.argv[1:]
assert options[options.index("--server") + 1] == "http://127.0.0.1:17610"
config = Path(options[options.index("--config") + 1])
state = config.with_name("client.json")
if command == "create":
    assert route == "clients" and options[options.index("-f") + 1] == "-"
    assert not state.exists()
    created = json.loads(sys.stdin.read())
    # Observed Keycloak 26.8.3 client GET normalizes this persisted field.
    for mapper in created["protocolMappers"]:
        if mapper["protocolMapper"] == "oidc-audience-mapper":
            mapper["config"].setdefault("userinfo.token.claim", "false")
    state.write_text(json.dumps(created))
    sys.exit(0)
assert command == "get"
if route == "realms/eco":
    result = {"realm": "eco", "defaultSignatureAlgorithm": "RS256",
              "revokeRefreshToken": True, "refreshTokenMaxReuse": 0}
elif route == "clients":
    assert options[options.index("-q") + 1] == "clientId=example-numa"
    result = [{"clientId": "example-numa", "id": "fixture-client"}] if state.exists() else []
elif route == "client-scopes":
    result = [{"id": "basic-scope", "name": "basic"}]
elif route == "client-scopes/basic-scope/protocol-mappers/models":
    basic = config.with_name("basic-mappers.json")
    result = json.loads(basic.read_text()) if basic.exists() else [
        {"protocolMapper": "oidc-sub-mapper", "config": {"claim.name": "sub"}}]
else:
    client = json.loads(state.read_text())
    if route == "clients/fixture-client":
        result = client
    elif route == "clients/fixture-client/default-client-scopes":
        result = [{"name": name} for name in client["defaultClientScopes"]]
    elif route == "clients/fixture-client/optional-client-scopes":
        result = [{"name": name} for name in client["optionalClientScopes"]]
    elif route == "clients/fixture-client/protocol-mappers/models":
        effective = config.with_name("effective-mappers.json")
        result = json.loads(effective.read_text()) if effective.exists() else client["protocolMappers"]
        if not effective.exists():
            # AbstractOIDCProtocolMapper.getEffectiveModel() in Keycloak 26.8.3.
            for mapper in result:
                cfg = mapper["config"]
                if "id.token.claim" in cfg:
                    cfg["userinfo.token.claim"] = str(cfg.get("userinfo.token.claim", cfg["id.token.claim"]) == "true").lower()
                if "access.token.claim" in cfg:
                    cfg["introspection.token.claim"] = str(cfg.get("introspection.token.claim", cfg["access.token.claim"]) == "true").lower()
    else:
        raise AssertionError(route)
# Model the field syntax exercised here, following Keycloak 26.8.3 GetCmd,
# ReturnFields and FilterUtil: omitted child projections return empty objects.
def split_fields(fields):
    depth = start = 0
    for i, ch in enumerate(fields):
        if ch == "(":
            depth += 1
        elif ch == ")":
            depth -= 1
        elif ch == "," and depth == 0:
            yield fields[start:i]
            start = i + 1
    assert depth == 0
    if fields:
        yield fields[start:]

def project(value, fields):
    if isinstance(value, list):
        return [project(item, fields) for item in value]
    if not isinstance(value, dict):
        return value
    selected = {}
    for field in split_fields(fields):
        match = re.fullmatch(r"([A-Za-z][A-Za-z0-9]*|\\*)(?:\\((.*)\\))?", field)
        if not match:
            raise AssertionError(field)
        name, children = match.groups()
        for key in value if name == "*" else [name]:
            if key in value:
                selected[key] = project(value[key], children or "")
    return selected

if "--fields" in options:
    result = project(result, options[options.index("--fields") + 1])
print(json.dumps(result))
"""


def stored_client_fixture(client):
    """The exact persisted mapper shape observed in Keycloak 26.8.3."""
    stored = json.loads(json.dumps(client))
    for mapper in stored["protocolMappers"]:
        if mapper["protocolMapper"] == "oidc-audience-mapper":
            mapper["config"]["userinfo.token.claim"] = "false"
    return stored


class ProvisionNuma(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.profile = self.root / "NumaAndroid.profile"
        self.profile.write_text(PROFILE)
        self.digest = hashlib.sha256(self.profile.read_bytes()).hexdigest()
        self.kcadm = self.root / "kcadm.sh"
        self.kcadm.write_text(KCADM)
        self.kcadm.chmod(0o700)
        self.state = self.root / "client.json"

    def run_tool(self, mode, digest=None, origin="http://127.0.0.1:17610"):
        args = [sys.executable, str(TOOL), mode, str(self.profile), "--sha256", digest or self.digest]
        if mode == "stage-disabled":
            args.extend(["--kcadm", str(self.kcadm), "--admin-origin", origin,
                         "--admin-config", str(self.root / "synthetic.config")])
        return subprocess.run(args, text=True, capture_output=True, timeout=10)

    def test_render_and_stage_use_exact_profile_then_repeat_without_write(self):
        rendered = self.run_tool("render")
        self.assertEqual(0, rendered.returncode, rendered.stderr)
        self.assertFalse(self.state.exists())
        config = json.loads(rendered.stdout)
        self.assertEqual(["https://account.example/numa/account/callback"], config["redirectUris"])
        self.assertEqual("S256", config["attributes"]["pkce.code.challenge.method"])
        self.assertEqual("true", config["attributes"]["access.token.header.type.rfc9068"])
        self.assertFalse(config["enabled"])
        self.assertTrue(config["publicClient"])
        self.assertNotIn("secret", config)
        self.assertEqual([], config["optionalClientScopes"])
        id_mapper, audience_mapper = config["protocolMappers"]
        self.assertEqual("example-numa", id_mapper["config"]["claim.value"])
        self.assertEqual("example-sync", audience_mapper["config"]["included.custom.audience"])
        self.assertTrue(all(m["config"]["access.token.claim"] == "true" for m in (id_mapper, audience_mapper)))
        first = self.run_tool("stage-disabled")
        self.assertEqual(0, first.returncode, first.stderr)
        initial = self.state.stat()
        repeat = self.run_tool("stage-disabled")
        self.assertEqual(0, repeat.returncode, repeat.stderr)
        self.assertIn("already matches", repeat.stdout)
        self.assertEqual(initial.st_mtime_ns, self.state.stat().st_mtime_ns)
        self.assertEqual(stored_client_fixture(config), json.loads(self.state.read_text()))

    def test_drift_in_existing_client_is_never_modified(self):
        config = stored_client_fixture(json.loads(self.run_tool("render").stdout))
        for field, value in (("enabled", True), ("optionalClientScopes", ["offline_access"]),
                             ("redirectUris", ["https://account.example/*"]), ("protocolMappers", [])):
            with self.subTest(field=field):
                drifted = config | {field: value}
                original = json.dumps(drifted)
                self.state.write_text(original)
                result = self.run_tool("stage-disabled")
                self.assertNotEqual(0, result.returncode)
                self.assertIn("no update attempted", result.stderr)
                self.assertEqual(original, self.state.read_text())

    def test_projected_managed_attributes_and_mapper_configuration_still_reject_drift(self):
        self.assertEqual(0, self.run_tool("stage-disabled").returncode)
        expected = json.loads(self.state.read_text())
        for key in expected["attributes"]:
            for value in (None, "not-expected"):
                with self.subTest(attribute=key, value=value):
                    drifted = json.loads(json.dumps(expected))
                    if value is None:
                        drifted["attributes"].pop(key)
                    else:
                        drifted["attributes"][key] = value
                    original = json.dumps(drifted)
                    self.state.write_text(original)
                    result = self.run_tool("stage-disabled")
                    self.assertNotEqual(0, result.returncode)
                    self.assertIn("managed attributes; no update attempted", result.stderr)
                    self.assertEqual(original, self.state.read_text())
        for mapper_index in range(len(expected["protocolMappers"])):
            with self.subTest(mapper=mapper_index):
                drifted = json.loads(json.dumps(expected))
                drifted["protocolMappers"][mapper_index]["config"]["access.token.claim"] = "false"
                original = json.dumps(drifted)
                self.state.write_text(original)
                result = self.run_tool("stage-disabled")
                self.assertNotEqual(0, result.returncode)
                self.assertIn("Unexpected Numa token mappers; no update attempted", result.stderr)
                self.assertEqual(original, self.state.read_text())

    def test_stored_and_effective_mappers_are_both_exact(self):
        self.assertEqual(0, self.run_tool("stage-disabled").returncode)
        expected = json.loads(self.state.read_text())
        # A normalization at the effective endpoint must not hide raw drift.
        for key, value in (("introspection.token.claim", "false"),
                           ("userinfo.token.claim", "invalid"),
                           ("userinfo.token.claim", None),
                           ("unexpected.config", "true")):
            with self.subTest(stored=key, value=value):
                drifted = json.loads(json.dumps(expected))
                if value is None:
                    drifted["protocolMappers"][1]["config"].pop(key)
                else:
                    drifted["protocolMappers"][1]["config"][key] = value
                original = json.dumps(drifted)
                self.state.write_text(original)
                result = self.run_tool("stage-disabled")
                self.assertNotEqual(0, result.returncode)
                self.assertIn("Unexpected Numa token mappers; no update attempted", result.stderr)
                self.assertEqual(original, self.state.read_text())
        original = json.dumps(expected)
        self.state.write_text(original)
        effective = self.root / "effective-mappers.json"
        actual = json.loads(json.dumps(expected["protocolMappers"]))
        for mapper in actual:
            mapper["config"].update({"userinfo.token.claim": "false", "introspection.token.claim": "true"})
        for key, value in (("introspection.token.claim", "false"),
                           ("userinfo.token.claim", "true"),
                           ("introspection.token.claim", None),
                           ("unexpected.config", "false")):
            with self.subTest(effective=key, value=value):
                drifted = json.loads(json.dumps(actual))
                if value is None:
                    drifted[1]["config"].pop(key)
                else:
                    drifted[1]["config"][key] = value
                effective.write_text(json.dumps(drifted))
                result = self.run_tool("stage-disabled")
                self.assertNotEqual(0, result.returncode)
                self.assertIn("Unexpected Numa effective token mappers; no update attempted", result.stderr)
                self.assertEqual(original, self.state.read_text())

    def test_projected_basic_scope_config_rejects_cross_audience_or_client_id(self):
        self.assertEqual(0, self.run_tool("stage-disabled").returncode)
        original = self.state.read_text()
        basic = self.root / "basic-mappers.json"
        for claim in ("aud", "client_id"):
            with self.subTest(claim=claim):
                basic.write_text(json.dumps([
                    {"protocolMapper": "oidc-sub-mapper", "config": {"claim.name": "sub"}},
                    {"protocolMapper": "oidc-hardcoded-claim-mapper", "config": {"claim.name": claim}},
                ]))
                result = self.run_tool("stage-disabled")
                self.assertNotEqual(0, result.returncode)
                self.assertIn("Unexpected subject, audience or client ID mappers", result.stderr)
                self.assertEqual(original, self.state.read_text())

    def test_release_profile_requires_the_reviewed_bytes_and_independent_signer(self):
        beta = TOOL.parents[3] / "apps/urbe/tools/urbe-dev.certificate.sha256"
        beta_certificate = "".join(beta.read_text().split()).replace(":", "")

        def release(profile, approve=True):
            self.profile.write_text(profile)
            digest = hashlib.sha256(self.profile.read_bytes()).hexdigest() if approve else "0" * 64
            return subprocess.run([sys.executable, str(TOOL), "release-profile", str(self.profile),
                                   "--sha256", digest, "--beta-certificate", str(beta)],
                                  text=True, capture_output=True, timeout=10)

        good = release(PROFILE)
        self.assertEqual(0, good.returncode, good.stderr)
        self.assertEqual(PROFILE, good.stdout)
        for result in (release(PROFILE, approve=False),
                       release(PROFILE.replace("1" * 64, beta_certificate)),
                       release(PROFILE.replace("|account.example|", "|unrelated.example|"))):
            self.assertNotEqual(0, result.returncode)
            self.assertEqual("", result.stdout)

    def test_disabled_staging_rejects_beta_and_foreign_callback_before_admin(self):
        beta = TOOL.parents[3] / "apps/urbe/tools/urbe-dev.certificate.sha256"
        fingerprint = "".join(beta.read_text().split()).replace(":", "").upper()
        for profile in (PROFILE.replace("1" * 64, fingerprint),
                        PROFILE.replace("|account.example|", "|unrelated.example|")):
            with self.subTest(profile=profile):
                self.profile.write_text(profile)
                result = self.run_tool("stage-disabled", digest=hashlib.sha256(self.profile.read_bytes()).hexdigest())
                self.assertNotEqual(0, result.returncode)
                self.assertFalse(self.state.exists())

    def test_rejects_unreviewed_input_and_nonlocal_admin_before_writing(self):
        self.assertNotEqual(0, self.run_tool("stage-disabled", digest="0" * 64).returncode)
        self.assertNotEqual(0, self.run_tool("stage-disabled", origin="https://account.example").returncode)
        for entry in (PROFILE.replace("example-numa", "eco-hub"),
                      PROFILE.replace("org.example.numa", "app.urbe.nativepreview.p25check"),
                      PROFILE.replace("/numa/account/callback", "/numa/account/*")):
            with self.subTest(entry=entry):
                self.profile.write_text(entry)
                digest = hashlib.sha256(self.profile.read_bytes()).hexdigest()
                self.assertNotEqual(0, self.run_tool("stage-disabled", digest=digest).returncode)
        self.assertFalse(self.state.exists())


class SyncProfile(unittest.TestCase):
    def test_release_sync_uses_only_exact_pinned_file(self):
        with tempfile.TemporaryDirectory() as work:
            path = Path(work) / "NumaSync.profile"

            def invoke(raw, expected=None):
                path.write_bytes(raw)
                return subprocess.run([sys.executable, str(TOOL), "release-sync-profile", str(path),
                                       "--sha256", expected or hashlib.sha256(raw).hexdigest()],
                                      env=os.environ | {"NUMA_SYNC_ORIGIN": "https://other.example/",
                                                        "NUMA_SYNC_INSTANCE": "other"},
                                      capture_output=True, timeout=10)

            approved = b"https://sync.example/|node:1\n"
            exact = invoke(approved)
            self.assertEqual(0, exact.returncode, exact.stderr)
            self.assertEqual(approved, exact.stdout)
            for result in (invoke(approved, "0" * 64), invoke(approved.rstrip()), invoke(approved + b"\n"),
                           invoke(approved.replace(b"|node:1", b"|")),
                           invoke(approved.replace(b"node:1", b"node|1")),
                           invoke(approved.replace(b"example/", b"example/path"))):
                self.assertNotEqual(0, result.returncode)
                self.assertEqual(b"", result.stdout)

    def test_optional_pair_and_strict_single_line(self):
        def invoke(origin=None, instance=None):
            env = {key: value for key, value in os.environ.items() if key not in
                   ("NUMA_SYNC_ORIGIN", "NUMA_SYNC_INSTANCE")}
            for key, value in (("NUMA_SYNC_ORIGIN", origin), ("NUMA_SYNC_INSTANCE", instance)):
                if value is not None:
                    env[key] = value
            return subprocess.run([sys.executable, str(TOOL), "sync-profile-from-env"],
                                  env=env, text=True, capture_output=True, timeout=10)

        origin = "https://sync.example/"
        identity_only = invoke()
        self.assertEqual((0, ""), (identity_only.returncode, identity_only.stdout))
        complete = invoke(origin, "install_1:node-2")
        self.assertEqual((0, origin + "|install_1:node-2\n"), (complete.returncode, complete.stdout))
        for given_origin, instance in (
            (origin, None), (None, "instance"), ("", ""), (origin, "instance|extra"),
            (origin, "instance\nmore"), (origin, "á"), (origin, "a" * 65),
            ("https://user@sync.example/", "instance"), ("https://sync.example", "instance"),
            ("https://sync.example/path", "instance"), ("https://sync.example/?q=1", "instance"),
            ("https://sync.example/#fragment", "instance"), ("https://Sync.example/", "instance"),
            ("http://sync.example/", "instance"), ("https://sync.example:443/", "instance"),
            ("https://[fe80::1%zone]/", "instance"),
        ):
            with self.subTest(origin=given_origin, instance=instance):
                result = invoke(given_origin, instance)
                self.assertNotEqual(0, result.returncode)
                self.assertEqual("", result.stdout)


if __name__ == "__main__":
    unittest.main()
