import hashlib
import json
import runpy
import subprocess
import sys
import unittest
from xml.etree import ElementTree
import check_mai_identity as m


class MaiIdentity(unittest.TestCase):
    def proposal(self):
        # Synthetic public projection only, with no user, key, token or real installation.
        app = m.APP / "src/Mai.Android"
        props = ElementTree.parse(app / "MaiAccount.props")
        package = props.findtext("PropertyGroup/ApplicationId")
        client = runpy.run_path(str(m.APP / "deploy/messages/client.py"))["proposal"]()
        client["clientId"] = m.CLIENT
        client["redirectUris"] = [m.REDIRECT]
        for row in client["protocolMappers"]:
            if row["protocolMapper"] == "oidc-audience-mapper":
                row["config"]["included.custom.audience"] = m.AUDIENCE
            else:
                row["config"]["claim.value"] = m.CLIENT
        pin = hashlib.sha256(b"synthetic approval test only").hexdigest().upper()
        instance = "ins_" + pin[:20].lower()
        target = dict(namespace="android_app", package_name=package,
                      sha256_cert_fingerprints=[bytes.fromhex(pin).hex(":").upper()])
        return dict(installation=dict(Package=package, CertificateSha256=pin, Instance=instance),
                    messages=dict(Origin=m.ORIGIN, Issuer=m.ISSUER, Client=m.CLIENT,
                                  Audience=m.AUDIENCE, Instance=instance),
                    client=client, assetlinks=[dict(target=target,
                        relation=["delegate_permission/common.handle_all_urls"])])

    def test_native_contract_and_disabled_proposal(self):
        app = m.APP / "src"
        profile = (app / "Mai.Client/MaiApp.cs").read_text()
        for field, value in (("Host", m.ORIGIN[8:-1]), ("Client", m.CLIENT), ("Audience", m.AUDIENCE)):
            self.assertIn(f'const string {field} = "{value}";', profile)
        for field, value in (("Issuer", m.ISSUER), ("Callback", m.REDIRECT)):
            self.assertIn(f'const string {field} = "https://" + Host + "/{value[len(m.ORIGIN):]}";', profile)
        self.assertIn('DataHost = MaiProfile.Host, DataPath = "/mai/account/callback"',
                      (app / "Mai.Android/MainActivity.cs").read_text())
        self.assertIn(f'AccountPackage = "{m.PACKAGE}";',
                      (app / "Mai.Android/DeviceAccount.cs").read_text())
        m.check(self.proposal())

    def test_existing_proposal_cannot_register_mai(self):
        candidate = self.proposal()
        candidate["client"] = runpy.run_path(str(m.APP / "deploy/messages/client.py"))["proposal"]()
        with self.assertRaisesRegex(ValueError, "client claims"):
            m.check(candidate)

    def test_mismatched_inputs(self):
        # Same issuer, different registered redirect. Only the Mai callback is valid here.
        other = runpy.run_path(str(m.APP / "deploy/messages/client.py"))["proposal"]()
        for section, name, value in [
                ("messages", "Client", "eco-numa-mensagens"),
                ("messages", "Instance", "ins_" + "0"*20),
                ("messages", "Audience", "eco-sync-numa"),
                ("installation", "Package", "invalid.local.mai.preview"),
                ("installation", "CertificateSha256", "A"*64),
                ("client", "redirectUris", other["redirectUris"]),
                ("client", "enabled", True),
                ("client", "publicClient", False),
                ("client", "attributes", {}),
                ("client", "optionalClientScopes", ["offline_access"])]:
            with self.subTest(section=section, field=name):
                doc = self.proposal()
                doc[section][name] = value
                with self.assertRaises(ValueError):
                    m.check(doc)
        with self.assertRaises(ValueError):
            json.loads('{"client":null,"client":null}', object_pairs_hook=m.unique)

    def test_mai_client_matches_review_but_is_not_an_installation(self):
        tool = m.APP / "deploy/messages/mai_client.py"
        client = runpy.run_path(str(tool))["proposal"]()
        candidate = self.proposal()
        candidate["client"] = client
        m.check(candidate)
        with self.assertRaisesRegex(ValueError, "public projection"):
            m.check(client)
        self.assertFalse(client["enabled"])
        self.assertTrue(client["publicClient"] and client["standardFlowEnabled"])
        self.assertEqual(client["clientId"], m.CLIENT)
        self.assertEqual(client["redirectUris"], [m.REDIRECT])
        self.assertEqual(client["attributes"]["pkce.code.challenge.method"], "S256")
        self.assertEqual(client["attributes"]["access.token.lifespan"], "300")
        self.assertEqual(client["optionalClientScopes"], [])
        self.assertEqual(client["webOrigins"], [])
        self.assertNotIn("numa", json.dumps(client).lower())
        maps = m.mappers(client["protocolMappers"])
        self.assertEqual(maps["oidc-hardcoded-claim-mapper"][1]["claim.value"], m.CLIENT)
        self.assertEqual(maps["oidc-audience-mapper"][1]["included.custom.audience"], m.AUDIENCE)

    def test_mai_proposal_refuses_drift_in_public_fields(self):
        tool = runpy.run_path(str(m.APP / "deploy/messages/mai_client.py"))
        client = tool["proposal"]()
        for change in ({"enabled": True}, {"publicClient": False}, {"redirectUris": ["*"]},
                       {"optionalClientScopes": ["offline_access"]}, {"attributes": {}},
                       {"protocolMappers": []}, {"extra": "unsupported"}):
            with self.subTest(change=change), self.assertRaises(ValueError):
                tool["validate"](dict(client, **change))

    def test_mai_proposal_cli_emits_only_the_disabled_client(self):
        tool = m.APP / "deploy/messages/mai_client.py"
        def invoke(*args):
            return subprocess.run([sys.executable, "-ISB", str(tool), *args], capture_output=True,
                                  text=True, stdin=subprocess.DEVNULL, timeout=10)
        printed = invoke()
        self.assertEqual(printed.returncode, 0, printed.stderr)
        self.assertEqual(json.loads(printed.stdout, object_pairs_hook=m.unique), runpy.run_path(str(tool))["proposal"]())
        rejected = invoke("--enable")
        self.assertNotEqual(rejected.returncode, 0)
        self.assertEqual(rejected.stdout, "")
