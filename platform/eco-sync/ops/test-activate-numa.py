"""Exercise offline review and the registration command with a disposable kcadm, never a real realm."""
from argparse import Namespace
import hashlib
import json
from pathlib import Path
import runpy
import tempfile
import unittest
from unittest.mock import patch

HERE = Path(__file__).parent
TOOL = runpy.run_path(str(HERE / "activate-numa.py"))
REG = TOOL["IDP"]
SAMPLE = runpy.run_path(str(TOOL["ROOT"] / "tests/P11Numa/test-provision-numa-client.py"))
Refused = TOOL["Refused"]
# Accept only updates to the previously selected UUID and report a journal of the changed fields.
KCADM = SAMPLE["KCADM"].replace('assert command == "get"', '''
if command == "update":
    assert route == "clients/fixture-client"
    assert options[-4:-1] == ["-r", "eco", "-s"]
    assert options[-1] in ("enabled=true", "enabled=false")
    with state.with_name("changes").open("a") as stream:
        print(options[-1], file=stream)
    enabled = options[-1] == "enabled=true"
    client = json.loads(state.read_text())
    state.write_text(json.dumps(client | {"enabled": enabled}))
    sys.exit(1 if enabled and state.with_name("interrupt").exists() else 0)
assert command == "get"
''')


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


class Activation(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        folder = self.folder = Path(temporary.name)
        tool = folder / "kcadm.sh"
        tool.write_text(KCADM)
        tool.chmod(0o700)
        self.state = folder / "client.json"
        self.changes = folder / "changes"
        self.args = Namespace(kit=folder, device=folder / "android.json", kcadm=tool,
                              admin_config=folder / "synthetic.config", admin_origin="http://127.0.0.1:17610",
                              staged_id="fixture-client", apk_sha256="a" * 64, assetlinks_sha256="b" * 64)
        self.fields = SAMPLE["PROFILE"].strip().split("|")
        self.realm, *identity = REG["profile"](self.fields)
        self.expected = REG["representation"](*identity)
        self.stored_expected = SAMPLE["stored_client_fixture"](self.expected)

    def test_missing_decision_precedes_all_kit_or_admin_operations(self):
        # No dependency on the eventual decision in a real checkout.
        source = self.folder / "docs/governance/decisions.json"
        source.parent.mkdir(parents=True)
        source.write_text('{"decisions":[{"id":"DEC-0078","status":"pending"}]}')
        with patch.dict(TOOL["authority"].__globals__, ROOT=self.folder):
            with self.assertRaisesRegex(Refused, "DEC-0078"):
                TOOL["checked_registration"](self.args)
        self.assertFalse(self.changes.exists())
        self.assertFalse(self.state.exists())

    def test_direct_owner_composition_record_does_not_approve_catalog_or_free_text(self):
        decide = TOOL["decision"]
        source = self.folder / "docs/governance/responses/DEC-0078.md"
        source.parent.mkdir(parents=True)
        link = TOOL["DIRECT_DEC_0078_SOURCE"]
        option = TOOL["OPTION"]
        row = dict(id="DEC-0078", status="decided", decidedAt="2026-12-22",
                   record="docs/governance/responses/DEC-0078.md",
                   decision=option + " (confirmada diretamente pelo proprietário no ChatGPT; registro " + link + ").")
        canonical = (
            "# Resposta à DEC-0078 — alternativa A\n\n"
            "- **Autor:** Abner Cruz, proprietário.\n"
            "- **Momento:** 22/12/2026, 17h36 BRT.\n"
            "- **Alternativa:** A — Adotar o conjunto para uma instância ativa.\n"
            "- **Resposta selecionada:** “Aprovo essa combinação definitiva”.\n"
            "- **Registro da resposta:** " + link + "\n"
        )
        with patch.dict(decide.__globals__, ROOT=self.folder):
            source.write_text(canonical, encoding="utf-8")
            decide([row], "DEC-0078", option)
            for invalid in (
                canonical.replace("Aprovo essa combinação definitiva", "Ainda não aprovo"),
                canonical.replace(link, "https://example.com/unrelated"),
                canonical.replace("Abner Cruz, proprietário", "Agente"),
                canonical + "- **Resposta selecionada:** “Não aprovo”.\n",
                canonical.replace("alternativa A", "alternativa B"),
            ):
                source.write_text(invalid, encoding="utf-8")
                with self.subTest(record=invalid), self.assertRaises(Refused):
                    decide([row], "DEC-0078", option)
            source.write_text(canonical, encoding="utf-8")
            for invalid in (
                row | {"decidedAt": "2026-12-21"},
                row | {"decision": option + " aprovado no chat"},
                row | {"record": "docs/governance/responses/OTHER.md"},
                row | {"status": "pending"},
            ):
                with self.subTest(row=invalid), self.assertRaises(Refused):
                    decide([invalid], "DEC-0078", option)
            other = source.with_name("DEC-0079.md")
            other.write_text(canonical, encoding="utf-8")
            specific = row | {"id": "DEC-0079", "record": "docs/governance/responses/DEC-0079.md"}
            with self.assertRaises(Refused):
                decide([specific], "DEC-0079", option)
            # Existing owner-portal approvals, including the catalog, retain
            # precisely their original checking path.
            portal = specific | {"decision": "Alternativa A — " + option
                                 + " (escolhida pelo proprietário pelo portal; Issue https://github.com/AbnerCruz/Ecosystem/issues/42)."}
            decide([portal], "DEC-0079", option)
        self.assertFalse(self.changes.exists())

    def test_receipt_binds_public_profile_service_apk_and_domain(self):
        folder = self.folder
        (folder / "NumaAndroid.profile").write_text(SAMPLE["PROFILE"])
        (folder / "NumaSync.profile").write_text("https://sync.example/|test-instance\n")
        (folder / "public.jwks.json").write_text('{"keys":[{"kty":"RSA","kid":"fixture","n":"test","e":"AQAB"}]}')
        (folder / TOOL["OPS"]["ARCHIVE"]).write_bytes(b"fixture")
        record = {name: sha(folder / name) for name in TOOL["OPS"]["NAMES"]}
        review = folder / "review.json"
        review.write_text(json.dumps(record | {"listen": "unix:/run/eco-sync.sock"}))
        self.args.review_sha256 = sha(review)
        evidence = {k: record[k] for k in ("NumaAndroid.profile", "NumaSync.profile")}
        evidence.update(apk=self.args.apk_sha256, assetlinks=self.args.assetlinks_sha256,
                        package=self.fields[0], certificate=self.fields[1], verified=self.fields[5],
                        versionCode="10", versionName="1.2.4")
        check = TOOL["checked_registration"]
        with patch.dict(check.__globals__, ISSUER=self.fields[2], authority=lambda: self.fields[:2]):
            self.args.device.write_text(json.dumps(evidence))
            self.args.device_sha256 = sha(self.args.device)
            self.assertEqual((self.realm, self.expected), check(self.args))
            for key in ("apk", "assetlinks", "package", "verified", "certificate",
                        "NumaSync.profile", "NumaAndroid.profile"):
                self.args.device.write_text(json.dumps(evidence | {key: "c" * 64}))
                self.args.device_sha256 = sha(self.args.device)
                with self.subTest(key=key), self.assertRaisesRegex(Refused, "Recibo"):
                    check(self.args)
        self.assertFalse(self.changes.exists())

    def enable(self):
        TOOL["enable"](self.args, self.realm, self.expected)

    def test_public_routes_are_pinned_and_discovery_must_refuse_anonymous_use(self):
        issuer = self.fields[2]
        base = issuer + "/protocol/openid-connect/"
        origin = "https://sync.example/"
        discovered = dict(issuer=issuer, code_challenge_methods_supported=["S256"],
                          authorization_endpoint=base + "auth", token_endpoint=base + "token",
                          revocation_endpoint=base + "revoke", jwks_uri=base + "certs")
        jwks = {"keys": [{"kty": "RSA", "kid": "fixture", "n": "test", "e": "AQAB"}]}
        keys = self.folder / "public.jwks.json"
        keys.write_text(json.dumps(jwks))
        sync = self.folder / "NumaSync.profile"
        sync.write_text(origin + "|instance\n")
        review = self.folder / "review.json"
        review.write_text(json.dumps({keys.name: sha(keys), sync.name: sha(sync)}))
        self.args.review_sha256 = sha(review)
        self.args.assetlinks_sha256 = hashlib.sha256(b"[]").hexdigest()
        metadata = issuer + "/.well-known/openid-configuration"
        info = origin + "eco-sync/v1/info"
        vault = origin + "eco-sync/v1/me/vault"
        routes = {f"https://{self.fields[5]}/.well-known/assetlinks.json": (200, []),
                  metadata: (200, discovered), base + "certs": (200, jwks),
                  info: (200, dict(contract="eco-sync", version="1.0", maxBodyBytes=1048576, maxPullLimit=500)),
                  vault: (401, dict(error="unauthorized"))}
        seen = []

        def read(url, status, *, sync=False):
            seen.append(url)
            code, data = routes[url]
            self.assertEqual(url.startswith(origin), sync)
            TOOL["require"](code == status, "Unexpected response")
            return json.dumps(data).encode()

        check = TOOL["routes"]
        with patch.dict(check.__globals__, ISSUER=issuer, public_read=read):
            check(self.args)
            self.assertEqual(list(routes), seen)
            for route, response in ((metadata, (200, discovered | {"jwks_uri": "https://other.example/"})),
                                    (metadata, (200, discovered | {"code_challenge_methods_supported": ["plain"]})),
                                    (base + "certs", (200, {"keys": []})),
                                    (info, (302, {})), (vault, (200, {}))):
                with self.subTest(route=route), patch.dict(routes, {route: response}), self.assertRaises(Refused):
                    check(self.args)
        self.assertFalse(self.changes.exists())

    def test_only_existing_reviewed_disabled_registration_changes_once(self):
        with self.assertRaisesRegex(Refused, "absent"):
            self.enable()
        self.assertFalse(self.state.exists())
        self.state.write_text(json.dumps(self.stored_expected | {"optionalClientScopes": ["offline_access"]}))
        with self.assertRaisesRegex(Refused, "optional-client-scopes"):
            self.enable()
        self.state.write_text(json.dumps(self.stored_expected))
        self.args.staged_id = "different"
        with self.assertRaisesRegex(Refused, "changed"):
            self.enable()
        self.assertFalse(self.changes.exists())
        self.args.staged_id = "fixture-client"
        self.enable()
        self.enable()
        self.assertEqual(self.stored_expected | {"enabled": True}, json.loads(self.state.read_bytes()))
        self.assertEqual(["enabled=true"], self.changes.read_text().splitlines())

    def test_uncertain_update_disables_only_this_uuid_and_rechecks(self):
        self.state.write_text(json.dumps(self.stored_expected))
        (self.folder / "interrupt").touch()
        with self.assertRaisesRegex(Refused, "conferido desativado"):
            self.enable()
        self.assertEqual(["enabled=true", "enabled=false"], self.changes.read_text().splitlines())
        self.assertEqual(self.stored_expected, json.loads(self.state.read_bytes()))


if __name__ == "__main__":
    unittest.main()
