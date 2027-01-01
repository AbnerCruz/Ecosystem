"""Only synthetic, temporary stores created by the real policy CLI."""
from contextlib import closing
import json
from pathlib import Path
import sqlite3
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch
from types import SimpleNamespace

import transition as m


def sql(path, query):
    with closing(sqlite3.connect(path)) as db:
        result = db.execute(query).fetchall()
        db.commit()
        return result


class Transition(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = d = Path(tmp.name).resolve()
        (d/"admin").mkdir()
        (d/"cache").mkdir()
        self.p, self.s = d/"admin/p.policy", d/"cache/s"
        profile, candidate = d/"admin/p", d/"admin/next"
        old = dict(Origin="https://unit.invalid/", Instance="ins_lab", Issuer="https://unit.invalid/realms/eco",
                   Client="first", Audience="first-aud", SyncAudience="sync", KeyId="lab", PublicKey="metadata-only")
        profile.write_text(json.dumps(old))
        candidate.write_text(json.dumps(dict(old, AdditionalPairs=[dict(Client="other", Audience="second-aud")])))
        self.a = a = SimpleNamespace(profile=profile, candidate=candidate, sessions=self.s,
            before=m.sha(profile.read_bytes()), after=m.sha(candidate.read_bytes()),
            operation="plan", offline=True, backup=d/"backup")
        for op in ("init-policy", "init-sessions", "grant", "revoke", "grant"):
            departed = op == "revoke" or op == "grant" and not sql(self.p, "SELECT * FROM bindings")
            name = "departed" if departed else "current"
            subprocess.run([sys.executable, "-B", str(Path(m.__file__).with_name("policy.py")), op,
                str(profile), a.before, "--sessions", str(self.s)], check=True, stdout=subprocess.DEVNULL,
                input=json.dumps(dict(subject=name, participant="p-"+name, revision=int(op=="revoke"))).encode())
        sql(self.s, "INSERT INTO logins VALUES ('current','same.sid-1','newest',100),('departed','sid','old',90)")
        a.custody = m.sha(self.p.read_bytes())
        self.initial = (a.custody, m.sha(self.s.read_bytes()))
        a.confirm = m.transition(a)
        self.assertEqual(self.initial, (m.sha(self.p.read_bytes()), m.sha(self.s.read_bytes())))
        self.assertFalse(a.backup.exists())
        a.operation = "apply"

    def test_isolated_entrypoint_uses_local_policy(self):
        a = self.a
        # Even a same-named module in the working directory must not be imported.
        (self.root/"policy.py").write_text('raise RuntimeError("unexpected policy")')
        result = subprocess.run([sys.executable, "-ISB", str(Path(m.__file__).resolve()), "plan",
             "--profile", str(a.profile), "--candidate", str(a.candidate), "--sessions", str(a.sessions),
             "--before", a.before, "--after", a.after, "--custody", a.custody],
             cwd=self.root, capture_output=True, timeout=10)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(result.stdout.decode().strip(), a.confirm)
        self.assertEqual(self.initial, (m.sha(self.p.read_bytes()), m.sha(self.s.read_bytes())))
        self.assertFalse(a.backup.exists())

    def test_all_worker_or_grants_sidecars_stop_plan_and_apply(self):
        a = self.a
        for profile in (a.profile, a.candidate):
            for suffix in (".grants", ".worker", ".mai-worker"):
                path = Path(str(profile) + suffix)
                for dangling in (True, False):
                    path.symlink_to("absent") if dangling else path.write_bytes(b"")
                    try:
                        for action in ("plan", "apply"):
                            a.operation = action
                            with self.subTest(path=path, dangling=dangling, action=action), self.assertRaisesRegex(m.Hold,"mode"):
                                m.transition(a)
                    finally:
                        path.unlink()
        self.assertEqual(self.initial, (m.sha(self.p.read_bytes()), m.sha(self.s.read_bytes())))
        self.assertFalse(a.backup.exists())

    def test_mai_worker_created_during_backup_rolls_back(self):
        a = self.a
        real = m.backup
        def side_effect(*args):
            real(*args)
            Path(str(a.profile) + ".mai-worker").write_bytes(b"")
        with patch.object(m, "backup", side_effect), self.assertRaisesRegex(m.Hold, "mode"):
            m.transition(a)
        self.assertEqual(self.initial, (m.sha(self.p.read_bytes()), m.sha(self.s.read_bytes())))

    def test_mai_worker_forbids_undo_too(self):
        a = self.a
        m.transition(a)
        paired = m.sha(self.p.read_bytes()), m.sha(self.s.read_bytes())
        a.operation = "undo"
        Path(str(a.candidate) + ".mai-worker").write_bytes(b"")
        with self.assertRaisesRegex(m.Hold,"mode"):
            m.transition(a)
        self.assertEqual(paired, (m.sha(self.p.read_bytes()), m.sha(self.s.read_bytes())))

    def test_preserve_and_undo(self):
        a = self.a
        before = sql(self.p, "SELECT * FROM decisions ORDER BY 1,2")
        m.transition(a)
        self.assertEqual(self.initial, tuple(m.sha((a.backup/f).read_bytes()) for f in ("policy.db","sessions.db")))
        self.assertEqual(before, sql(self.p, "SELECT * FROM decisions ORDER BY 1,2"))
        self.assertEqual(sql(self.p, "SELECT enabled,revision FROM bindings WHERE subject='departed'"), [(0,2)])
        self.assertEqual(sql(self.s, "SELECT session,token,issued FROM logins WHERE subject='current'"),
                         [('["first","same.sid-1"]','newest',100)])
        with self.assertRaises(m.Hold):
            m.transition(a)
        a.operation = "undo"
        m.transition(a)
        for f in self.p, self.s:
            self.assertEqual(sql(f, "SELECT profile FROM settings"), [(a.before,)])
        self.assertEqual(sql(self.s, "SELECT session,token,issued FROM logins WHERE subject='current'"),
                         [("same.sid-1","newest",100)])

    def test_rollback_on_interruption_after_both_updates(self):
        orig = m.read
        def interrupt(db, schema, tables, pin):
            if pin == self.a.after:
                self.assertEqual(db.execute("SELECT profile FROM cache.settings").fetchone()[0],pin)
                raise InterruptedError()
            return orig(db, schema, tables, pin)
        with patch.object(m, "read", interrupt), self.assertRaises(InterruptedError):
            m.transition(self.a)
        self.assertEqual(self.initial, (m.sha(self.p.read_bytes()),m.sha(self.s.read_bytes())))
        self.assertTrue(self.a.backup.exists())

    def test_plan_drift(self):
        sql(self.s, "UPDATE logins SET issued=101 WHERE subject='current'")
        with self.assertRaisesRegex(m.Hold,"review"):
            m.transition(self.a)
        self.assertFalse(self.a.backup.exists())

    def test_never_restore_over_new_decisions_or_sessions(self):
        m.transition(self.a)
        self.a.operation="undo"
        sql(self.s, "UPDATE logins SET issued=101 WHERE subject='current'")
        with self.assertRaisesRegex(m.Hold,"sessions changed"):
            m.transition(self.a)
        sql(self.p, "UPDATE bindings SET enabled=0,revision=2 WHERE subject='current'")
        sql(self.p, "INSERT INTO decisions VALUES ('current',2,0,2000000000)")
        with self.assertRaisesRegex(m.Hold,"policy changed"):
            m.transition(self.a)
        self.assertEqual(sql(self.p, "SELECT sum(enabled) FROM bindings"),[(0,)])

    def test_custody_and_exact_addition(self):
        custody = self.a.custody
        self.a.custody="0"*64
        with self.assertRaisesRegex(m.Hold,"independent policy"):
            m.transition(self.a)
        self.a.custody=custody
        self.a.candidate.write_text(self.a.candidate.read_text().replace("first-aud","changed"))
        self.a.after=m.sha(self.a.candidate.read_bytes())
        with self.assertRaisesRegex(m.Hold,"delta"):
            m.transition(self.a)


if __name__ == "__main__":
    unittest.main()
