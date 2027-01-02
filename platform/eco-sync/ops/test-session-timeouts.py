"""Synthetic projections only. No account, server or credentials."""
import json
from pathlib import Path
import subprocess
import sys
import unittest

TOOL = Path(__file__).with_name("audit-session-timeouts.py")
SAMPLE = dict(realm="eco", ssoSessionIdleTimeout=1800, ssoSessionMaxLifespan=36000,
              clientSessionIdleTimeout=0, clientSessionMaxLifespan=0, rememberMe=False,
              ssoSessionIdleTimeoutRememberMe=0, ssoSessionMaxLifespanRememberMe=0,
              clients=[dict(clientId="eco-hub", attributes={})])


def run(data):
    return subprocess.run([sys.executable, "-I", TOOL], capture_output=True, text=True,
                          input=data if isinstance(data, str) else json.dumps(data), timeout=5)


class SessionTimeouts(unittest.TestCase):
    def test_keycloak_defaults_and_disabled_remember_me(self):
        report = json.loads(run(SAMPLE).stdout)
        self.assertTrue(report["default_sso"])
        self.assertEqual(report["sso_seconds"], {"idle": 1800, "max": 36000})
        self.assertIsNone(report["remember_me_seconds"])
        self.assertEqual(report["clients"]["eco-hub"]["effective_seconds"], report["sso_seconds"])

    def test_selected_client_overrides_realm_client_defaults_but_cannot_outlive_sso(self):
        report = json.loads(run(dict(SAMPLE, rememberMe=True, ssoSessionIdleTimeoutRememberMe=7200,
            ssoSessionMaxLifespanRememberMe=86400, clientSessionIdleTimeout=900, clientSessionMaxLifespan=18000,
            clients=SAMPLE["clients"] + [dict(clientId="eco-numa", attributes={
                "client.session.idle.timeout": "4000", "client.session.max.lifespan": "60000"})])).stdout)
        hub, numa = (report["clients"][name] for name in ("eco-hub", "eco-numa"))
        self.assertEqual(hub["remember_me_seconds"], {"idle": 900, "max": 18000})
        self.assertEqual(numa["effective_seconds"], {"idle": 1800, "max": 36000})
        self.assertEqual(numa["overrides_seconds"], {"idle": 4000, "max": 60000})
        self.assertEqual(numa["remember_me_seconds"], {"idle": 4000, "max": 60000})

    def test_zero_inherits_and_remember_me_does_not_shorten_regular_session(self):
        report = json.loads(run(dict(SAMPLE, rememberMe=True, ssoSessionIdleTimeout=10800,
            ssoSessionIdleTimeoutRememberMe=3600, clientSessionMaxLifespan=5000, clients=[
                dict(clientId="eco-mai-mensagens", attributes={"client.session.max.lifespan": "0"})])).stdout)
        self.assertFalse(report["default_sso"])
        self.assertEqual(report["clients"]["eco-mai-mensagens"]["remember_me_seconds"], {"idle": 10800, "max": 5000})

    def test_reject_incomplete_ambiguous_and_private_input_without_echo(self):
        for case in (dict(SAMPLE, token="SENTINEL"), dict(SAMPLE, realm="master"), dict(SAMPLE, clients=[]),
                     dict(SAMPLE, clients=SAMPLE["clients"] * 2), dict(SAMPLE, ssoSessionIdleTimeout=True),
                     dict(SAMPLE, clients=[dict(clientId="eco-numa", attributes={"secret": "SENTINEL"})]),
                     dict(SAMPLE, clients=[dict(clientId="eco-hub", attributes={"client.session.idle.timeout": "-1"})]),
                     {k: v for k, v in SAMPLE.items() if k != "clientSessionIdleTimeout"},
                     '{"realm":"SENTINEL",' + json.dumps(SAMPLE)[1:]):
            with self.subTest(case=case):
                result = run(case)
                self.assertEqual(result.returncode, 2)
                self.assertEqual(result.stdout, "")
                self.assertNotIn("SENTINEL", result.stderr)


if __name__ == "__main__":
    unittest.main()
