"""Synthetic comparisons only, with no account, signing material or network."""
import copy
import io
import hashlib
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

import mai_profile as proposal
import mai_package
import mai_runner
import test_mai_identity


class Review(unittest.TestCase):
    def setUp(self):
        self.root = proposal.APP / "src/Mai.Android"
        self.before = (self.root / "DeviceAccount.cs").read_bytes()
        self.info = test_mai_identity.MaiIdentity().proposal()["installation"]
        self.pins = ["1"*64, "2"*64]
        self.links = [proposal.link("invalid.local.fixture" + str(i), v) for i,v in enumerate(self.pins)]
        self.enterContext(patch.object(proposal, "DOMAIN_LINKS", proposal.link_digest(self.links)))
        self.input = dict(installation=self.info, assetlinks=self.links)
        self.profile = proposal.propose(self.input)

    def test_only_adds_mai_and_preserves_the_preview(self):
        installed = self.profile["installation"]
        self.assertEqual(self.profile["assetlinks"][:-1], self.links)
        self.assertEqual(len(self.links), 2)
        self.assertFalse(self.profile["client"]["enabled"])
        self.assertEqual(self.profile["messages"]["Instance"], self.info["Instance"])
        self.assertEqual(self.profile["client"]["clientId"], "eco-mai-mensagens")
        mai_package.identity["check"](self.profile)
        updated = proposal.source(self.before, self.profile)
        self.assertTrue(proposal.matches(updated, self.profile))
        self.assertIn(b"#if MAI_ACCOUNT_EDITION\n    internal const bool LinkEnabled = true;", updated)
        self.assertIn(b"#else\n" + proposal.OFF + b"#endif", updated)
        self.assertNotIn(b"MaiReplies: true", updated)
        self.assertEqual(self.before, (self.root/"DeviceAccount.cs").read_bytes())
        self.assertFalse(proposal.matches(self.before, self.profile))

    def test_domain_order_and_canonical_encoding(self):
        rev = [dict(reversed(list(r.items()))) for r in reversed(self.links)]
        doc = proposal.propose(dict(self.input, assetlinks=rev))
        self.assertEqual(doc["assetlinks"][:-1], rev)
        self.assertEqual(proposal.link_digest(rev), proposal.link_digest(self.links))

    def test_require_existing_link_set(self):
        for rows in [self.links[:1], self.links*2, self.links[::-1][:1]*2, self.profile["assetlinks"]]:
            with self.subTest(rows=rows), self.assertRaises(ValueError):
                proposal.propose(dict(self.input, assetlinks=rows))
        bad = copy.deepcopy(self.links)
        bad[0]["target"]["sha256_cert_fingerprints"] = [self.info["CertificateSha256"]]
        with self.assertRaises(ValueError):
            proposal.propose(dict(self.input, assetlinks=bad))

    def test_exclusive_signer_and_exact_instance(self):
        for field, value in [("Package","io.ecosystem.institution"),("Instance","ins_"+"0"*20),
                             ("Instance",'";'),("CertificateSha256","0"*64),
                             ("CertificateSha256","Z"*64),
                             *(("CertificateSha256", x.upper()) for x in self.pins)]:
            with self.subTest(field=field, value=value), self.assertRaises(ValueError):
                proposal.propose(dict(self.input, installation=dict(self.info, **{field:value})))
        with self.assertRaises(ValueError):
            proposal.propose(dict(self.input, extra=True))

    def test_no_changed_source_or_unreviewed_addition(self):
        with self.assertRaises(ValueError):
            proposal.source(self.before+b" ", self.profile)
        with self.assertRaises(ValueError):
            proposal.source(self.before, dict(self.profile, assetlinks=self.profile["assetlinks"][-1:]))
        with self.assertRaises(ValueError):
            proposal.source(self.before, dict(self.profile, client=dict(self.profile["client"], enabled=True)))

    def test_independent_observation_is_not_a_substring_test(self):
        observed = proposal.source(self.before, self.profile)
        with tempfile.TemporaryDirectory() as tmp, patch.object(mai_runner, "APP", Path(tmp)):
            root = Path(tmp)
            (root/"Account.review.json").write_text(json.dumps(self.profile))
            delegate = mai_runner.Admission.__new__(mai_runner.Admission)
            for raw, admitted in [(observed, True), (self.before, False),
                                  (observed.replace(self.info["Instance"].encode(), b"ins_"+b"1"*20),False),
                                  (observed.replace(self.info["CertificateSha256"].encode(), b"E"*64),False),
                                  (observed.replace(b"LinkEnabled = false;", b"LinkEnabled = true;"),False),
                                  (self.before+b"\n// LinkEnabled = true;\n", False)]:
                (root/"DeviceAccount.cs").write_bytes(raw)
                delegate.doc = {"native_sha256":hashlib.sha256(raw).hexdigest(),"installation":self.info}
                if admitted:
                    self.assertEqual(delegate.effective_installation(), self.info)
                else:
                    with self.assertRaises(ValueError):
                        delegate.effective_installation()

    def test_cli_no_write_no_credentials(self):
        def invoke(mode, data):
            return subprocess.run([sys.executable, "-ISB", proposal.__file__, mode],
                          input=data, capture_output=True, timeout=15)
        raw = json.dumps(self.input).encode()
        # Synthetic domain pins are local to this test process. The unmodified
        # CLI must reject those same fixtures outside the test.
        for mode, data in [("profile", raw), ("source", json.dumps(self.profile).encode())]:
            with patch.object(sys, "stdin", io.TextIOWrapper(io.BytesIO(data))), \
                    patch.object(sys, "stdout", io.TextIOWrapper(io.BytesIO())):
                proposal.main([mode])
                sys.stdout.flush()
                emitted = sys.stdout.buffer.getvalue()
            if mode == "profile":
                self.assertEqual(json.loads(emitted), self.profile)
            else:
                self.assertEqual(emitted, proposal.source(self.before, self.profile))
            refused = invoke(mode, data)
            self.assertNotEqual(refused.returncode, 0)
            self.assertFalse(refused.stdout)
        for mode, bad in [("profile", b"{}"),("source", raw),("deploy",raw),
                          ("profile",b'{"assetlinks":[],'+raw[1:]),("profile", b"X"*262145)]:
            result = invoke(mode,bad)
            self.assertNotEqual(result.returncode, 0)
            self.assertFalse(result.stdout)
            self.assertNotIn(self.info["Instance"].encode(),result.stderr)
