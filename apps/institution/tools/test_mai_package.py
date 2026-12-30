"""Synthetic admission only. No command execution, token, artifact or connected authority."""
from dataclasses import replace
import hashlib
import time
import unittest
from unittest.mock import Mock

import mai_package as m
import test_mai_identity


class PackageTests(unittest.TestCase):
    def setUp(self):
        profile = test_mai_identity.MaiIdentity().proposal()
        signer = profile["installation"]["CertificateSha256"].lower()
        h = m.History("first", m.seal("no previous issue"), m.PACKAGE, signer)
        self.plan = m.Plan("a"*40, "b"*40, "1.2.3", 123, signer, m.seal(profile), 42,
                           ".github/workflows/institution-account-fixture.yml", hashlib.sha256(b"definition").hexdigest(), 7, h)
        repo = dict(id=1398477796, full_name="AbnerCruz/Ecosystem")
        self.run = dict(id=35, status="in_progress", event="workflow_dispatch", run_attempt=1,
                        workflow_id=42, head_branch="main", head_sha=self.plan.source, path=self.plan.workflow_path,
                        actor=dict(id=7), triggering_actor=dict(id=7), repository=repo, head_repository=repo)
        a = self.a = Mock()
        a.run.return_value = self.run
        a.profile.return_value = profile
        a.effective_installation.return_value = profile["installation"].copy()
        self.commit = dict(sha=self.plan.source, tree=dict(sha=self.plan.tree))
        self.ref = dict(ref="refs/heads/main", object=dict(type="commit", sha=self.plan.source))
        a.public.side_effect = {"/repos/AbnerCruz/Ecosystem/git/ref/heads/main":self.ref,
                                "/repos/AbnerCruz/Ecosystem/git/commits/"+self.plan.source:self.commit}.__getitem__
        a.definition.return_value = b"definition"
        a.clean_checkout.return_value = (self.plan.source, self.plan.tree)
        self.book = {}

        def claim(slot, decision, plan, rid):
            if slot in self.book:
                return None
            self.book[slot] = m.seal([slot, decision.decision_sha256, decision.plan_sha256, rid])
            return self.book[slot]
        a.claim.side_effect = claim
        self.approve(self.plan)

    def approve(self, plan):
        decision = m.Decision(m.SCOPE, m.seal("fixture only"), m.binding(plan), int(time.time())+60)
        self.a.current.return_value = decision, plan
        self.a.continuity.return_value = plan.history

    def test_disabled_and_absence_is_not_history(self):
        self.assertEqual(m.main(["1.2.3", "123"]), 1)
        self.a.continuity.return_value = None
        self.assertEqual(m.main(["1.2.3", "123"], self.a), 1)
        self.approve(replace(self.plan, history=replace(self.plan.history, proof_sha256="")))
        self.assertEqual(m.main(["1.2.3", "123"], self.a), 1)
        self.a.claim.assert_not_called()

    def test_unreviewed_source_and_profile(self):
        p = self.plan
        for item in (self.ref["object"], self.commit["tree"]):
            old = item["sha"]
            item["sha"] = "e"*40
            with self.assertRaisesRegex(ValueError, "stale"):
                m.admit(p.version, str(p.code), self.a)
            item["sha"] = old
        for method, value in ((self.a.definition, b"other"), (self.a.clean_checkout, None)):
            old = method.return_value
            method.return_value = value
            with self.assertRaisesRegex(ValueError, "stale"):
                m.admit(p.version, str(p.code), self.a)
            method.return_value = old
        self.approve(replace(p, profile_sha256="e"*64))
        with self.assertRaisesRegex(ValueError, "profile"):
            m.admit(p.version, str(p.code), self.a)
        self.a.claim.assert_not_called()

    def test_legacy_package_wrong_certificate_and_disabled_client(self):
        p = self.plan
        self.approve(replace(p, signer_sha256="f"*64, history=replace(p.history, signer_sha256="f"*64)))
        with self.assertRaisesRegex(ValueError, "profile"):
            m.admit(p.version, str(p.code), self.a)
        self.approve(p)
        for effective in (None, dict(self.a.profile.return_value["installation"], Package="io.ecosystem.institution")):
            self.a.effective_installation.return_value = effective
            self.assertEqual(m.main([p.version, str(p.code)], self.a), 1)
        self.a.claim.assert_not_called()

    def test_first_one_claim_even_if_acknowledgement_lost(self):
        p = self.plan
        claim = self.a.claim.side_effect
        def lost(*args):
            claim(*args)
            raise TimeoutError()
        self.a.claim.side_effect = lost
        self.assertEqual(m.main([p.version, str(p.code)], self.a), 1)
        self.assertEqual(len(self.book), 1)
        self.a.claim.side_effect = claim
        self.run["id"] += 1
        with self.assertRaisesRegex(ValueError, "claimed"):
            m.admit(p.version, str(p.code), self.a)
        self.assertEqual(len(self.book), 1)

    def test_first_and_replay(self):
        self.assertEqual(m.main(["1.2.3", "123"], self.a), 0)
        self.assertEqual(m.main(["1.2.3", "123"], self.a), 1)
        self.assertEqual(len(self.book), 1)

    def test_only_confirmed_monotonic_successor(self):
        p = self.plan
        h = replace(p.history, kind="published", version="1.2.2", code=119, signed_sha256=m.seal("previous"))
        for changed in (replace(h, code=123), replace(h, version="1.2.3"),
                        replace(h, signer_sha256="d"*64), replace(h, signed_sha256="")):
            self.approve(replace(p, history=changed))
            with self.assertRaisesRegex(ValueError, "predecessor"):
                m.admit(p.version, str(p.code), self.a)
        self.approve(replace(p, history=h))
        self.assertEqual(m.main(["1.2.3", "123"], self.a), 0)

    def test_expiry_changed_decision_or_run(self):
        p = self.plan
        d, _ = self.a.current.return_value
        for changed in (replace(d, expires=0), replace(d, scope="other"), replace(d, plan_sha256="e"*64)):
            self.a.current.return_value = changed, p
            self.assertEqual(m.main(["1.2.3", "123"], self.a), 1)
        self.approve(p)
        self.run["run_attempt"] = 2
        self.assertEqual(m.main(["1.2.3", "123"], self.a), 1)
        self.run["run_attempt"] = 1
        self.a.current.side_effect = [(d, p), (None, p)]
        self.assertEqual(m.main(["1.2.3", "123"], self.a), 1)
        self.a.claim.assert_not_called()
