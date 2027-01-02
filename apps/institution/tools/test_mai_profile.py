"""Synthetic comparisons only, with no account, signing material or network."""
import copy
import io
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

import mai_profile as proposal
import mai_package
import mai_runner
import test_mai_identity


def _preview(native, review):
    """Recover the pinned preview in memory, before substituting synthetic domain pins."""
    if review is None:
        proposal.require(hashlib.sha256(native).hexdigest() == proposal.ORIGINAL, "unexpected preview")
        return native
    profile = json.loads(review, object_pairs_hook=proposal.identity["unique"])
    replies = proposal.matches(native, profile, mai_replies=True)
    proposal.require(replies or proposal.matches(native, profile), "unreviewed native profile")
    before = native.replace(proposal._block(profile["installation"], mai_replies=replies), proposal.OFF)
    proposal.require(proposal.source(before, profile, mai_replies=replies) == native, "unexpected account delta")
    return before


class Review(unittest.TestCase):
    def setUp(self):
        self.root = proposal.APP / "src/Mai.Android"
        self.native = (self.root / "DeviceAccount.cs").read_bytes()
        review = self.root / "Account.review.json"
        self.before = _preview(self.native, review.read_bytes() if review.exists() else None)
        self.info = test_mai_identity.MaiIdentity().proposal()["installation"]
        self.pins = ["1"*64, "2"*64]
        self.links = [proposal.link("invalid.local.fixture" + str(i), v) for i,v in enumerate(self.pins)]
        self.enterContext(patch.object(proposal, "DOMAIN_LINKS", proposal.link_digest(self.links)))
        self.input = dict(installation=self.info, assetlinks=self.links)
        self.profile = proposal.propose(self.input)

    def test_preview_fixture_requires_an_exact_reviewed_delta(self):
        enabled = proposal.source(self.before, self.profile)
        review = json.dumps(self.profile).encode()
        self.assertEqual(_preview(self.before, None), self.before)
        self.assertEqual(_preview(enabled, review), self.before)
        for source, record in [
                (self.before+b" ", None), (enabled, None), (enabled+b" ", review),
                (enabled, review.replace(self.info["Instance"].encode(), b"ins_"+b"1"*20)),
                (enabled, b'{"client":{},'+review[1:]), (self.before, review)]:
            with self.assertRaises(ValueError):
                _preview(source, record)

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
        self.assertEqual(self.native, (self.root/"DeviceAccount.cs").read_bytes())
        self.assertFalse(proposal.matches(self.before, self.profile))

    def test_replies_are_an_explicit_source_only_delta(self):
        original = copy.deepcopy(self.profile)
        standard = proposal.source(self.before, self.profile)
        replies = proposal.source(self.before, self.profile, mai_replies=True)
        self.assertEqual(replies.count(b", MaiReplies: true"), 1)
        self.assertEqual(replies.replace(b", MaiReplies: true", b""), standard)
        self.assertIn(b'MaiReplies: true);\n#else\n' + proposal.OFF + b'#endif', replies)
        self.assertEqual(self.profile, original)
        self.assertFalse(proposal.matches(replies, original))
        self.assertTrue(proposal.matches(replies, original, mai_replies=True))
        self.assertEqual(_preview(replies, json.dumps(original).encode()), self.before)
        for value in (1, "true", None):
            with self.subTest(value=value), self.assertRaises(ValueError):
                proposal.source(self.before, original, mai_replies=value)
        with self.assertRaises(ValueError):
            proposal.source(self.before, dict(original, installation=dict(self.info, MaiReplies=True)))
        with self.assertRaises(ValueError):
            proposal.source(self.before, dict(original, client=dict(original["client"], enabled=True)),
                            mai_replies=True)

    def test_replies_require_the_exact_reviewed_native_hash(self):
        standard = proposal.source(self.before, self.profile)
        replies = proposal.source(self.before, self.profile, mai_replies=True)
        changed = replies.replace(b"MaiReplies: true", b"Management: null, MaiReplies: true")
        with tempfile.TemporaryDirectory() as tmp, patch.object(mai_runner, "APP", Path(tmp)):
            root = Path(tmp)
            (root/"Account.review.json").write_text(json.dumps(self.profile))
            delegate = mai_runner.Admission.__new__(mai_runner.Admission)
            (root/"DeviceAccount.cs").write_bytes(replies)
            delegate.doc = {"native_sha256": mai_runner.sha(replies), "installation": self.info}
            self.assertEqual(delegate.effective_installation(), self.info)
            for raw, reviewed in [(standard, replies), (replies, standard), (changed, changed)]:
                (root/"DeviceAccount.cs").write_bytes(raw)
                delegate.doc["native_sha256"] = mai_runner.sha(reviewed)
                with self.assertRaises(ValueError):
                    delegate.effective_installation()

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
        # Exercise source generation against a pristine preview even on an enrolled checkout.
        tmp = Path(self.enterContext(tempfile.TemporaryDirectory()))
        app = tmp / "apps/institution"
        for rel in ("apps/institution/deploy/messages/mai_client.py",
                    "apps/institution/tools/check_mai_identity.py",
                    "platform/eco-sync/tools/provision-numa-client.py"):
            (tmp/rel).parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(proposal.APP.parents[1]/rel, tmp/rel)
        preview = app / "src/Mai.Android/DeviceAccount.cs"
        preview.parent.mkdir(parents=True)
        preview.write_bytes(self.before)

        def invoke(mode, data):
            return subprocess.run([sys.executable, "-ISB", proposal.__file__, *mode.split()],
                          input=data, capture_output=True, timeout=15)
        raw = json.dumps(self.input).encode()
        # Synthetic domain pins are local to this test process. The unmodified
        # CLI must reject those same fixtures outside the test.
        review = json.dumps(self.profile).encode()
        for mode, data in [("profile", raw), ("source", review), ("source --mai-replies", review)]:
            with patch.object(proposal, "APP", app), \
                    patch.object(sys, "stdin", io.TextIOWrapper(io.BytesIO(data))), \
                    patch.object(sys, "stdout", io.TextIOWrapper(io.BytesIO())):
                proposal.main(mode.split())
                sys.stdout.flush()
                emitted = sys.stdout.buffer.getvalue()
            if mode == "profile":
                self.assertEqual(json.loads(emitted), self.profile)
            else:
                self.assertEqual(emitted, proposal.source(self.before, self.profile,
                                                          mai_replies=mode == "source --mai-replies"))
            refused = invoke(mode, data)
            self.assertNotEqual(refused.returncode, 0)
            self.assertFalse(refused.stdout)
        for mode, bad in [("profile", b"{}"),("source", raw),("deploy",raw),
                          ("profile --mai-replies", raw), ("source --mai-replies --mai-replies", review),
                          ("profile",b'{"assetlinks":[],'+raw[1:]),("profile", b"X"*262145)]:
            result = invoke(mode,bad)
            self.assertNotEqual(result.returncode, 0)
            self.assertFalse(result.stdout)
            self.assertNotIn(self.info["Instance"].encode(),result.stderr)
        self.assertEqual(preview.read_bytes(), self.before)
        self.assertEqual((self.root/"DeviceAccount.cs").read_bytes(), self.native)

    def messages(self):
        example = "-----BEGIN PUBLIC KEY-----\nVEVTVA==\n-----END PUBLIC KEY-----\n"
        messages = self.profile["messages"]
        return dict(Origin=messages["Origin"], Instance=self.info["Instance"], Issuer=messages["Issuer"],
                    Client="eco-numa-mensagens", Audience="abi-mensagens-numa-v1",
                    SyncAudience="separate-sync", KeyId="fixture", PublicKey=example)

    def paired(self, base, review):
        return proposal.messages_candidate(base, hashlib.sha256(base).hexdigest(), review,
                                           hashlib.sha256(review).hexdigest())

    def test_paired_profile_consumed_by_isolated_transition_plan(self):
        base = self.messages()
        old = json.dumps(base).encode()
        review = json.dumps(self.profile).encode()
        new = self.paired(old, review)
        pair = dict(Client="eco-mai-mensagens", Audience="abi-mensagens-mai-v1")
        self.assertEqual(json.loads(new), dict(base, AdditionalPairs=[pair]))
        self.assertEqual(new, self.paired(old, review))
        scripts = proposal.APP/"deploy/messages"
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp).resolve()
            (root/"admin").mkdir()
            (root/"cache").mkdir()
            before, after, sessions = root/"admin/one", root/"admin/two", root/"cache/logins"
            before.write_bytes(old)
            after.write_bytes(new)
            digest = lambda path: hashlib.sha256(path.read_bytes()).hexdigest()
            for op in ("init-policy","init-sessions"):
                subprocess.run([sys.executable, "-ISB", str(scripts/"policy.py"), op, str(before),
                                digest(before), "--sessions", str(sessions)], check=True,
                                capture_output=True, timeout=10)
            policy = Path(str(before)+".policy")
            files = [before, after, policy, sessions]
            initial = list(map(digest, files))
            result = subprocess.run([sys.executable, "-ISB", str(scripts/"transition.py"), "plan",
                     "--profile", str(before), "--candidate", str(after), "--sessions", str(sessions),
                     "--before", digest(before), "--after", digest(after), "--custody", digest(policy)],
                     check=True, capture_output=True, timeout=10)
            self.assertRegex(result.stdout, rb"^[0-9a-f]{64}\n$")
            self.assertEqual(initial, list(map(digest, files)))

    def test_refuse_changed_base_wrong_instance_or_unreviewed_pair(self):
        base = self.messages()
        old = json.dumps(base).encode()
        review = json.dumps(self.profile).encode()
        for change in [dict(Instance="ins_"+"0"*20), dict(Issuer="https://wrong.invalid"),
                       dict(Client="different"), dict(Audience="other"),
                       dict(AdditionalPairs=[]), dict(SyncAudience="eco-mai-mensagens"),
                       dict(KeyId=""), dict(PublicKey="not an issuer projection")]:
            with self.subTest(field=list(change)), self.assertRaises(ValueError):
                self.paired(json.dumps(dict(base, **change)).encode(), review)
        mismatch = dict(self.profile, client=dict(self.profile["client"], enabled=True))
        for wrong in [json.dumps(mismatch).encode(), review.replace(b'"messages":', b'"messages": {}, "messages":')]:
            with self.assertRaises(ValueError):
                self.paired(old, wrong)
        for before, account in [(old+b" ",review), (old,review+b" ")]:
            with self.assertRaisesRegex(ValueError,"digest"):
                proposal.messages_candidate(before, hashlib.sha256(old).hexdigest(),
                                            account, hashlib.sha256(review).hexdigest())
        with self.assertRaises(ValueError):
            self.paired(old + b" "*32768, review)
