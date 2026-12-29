"""Local regressions for #1288. No network, credential, signing or publication."""
import contextlib
import hashlib
import io
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import Mock, patch
import job
import single
import test_single
import test_chain
from test_single import a, n, dispatch


class Coordinator(unittest.TestCase):
    def setUp(self):
        self.f = f = test_single.Flow()
        f.setUp()
        self.row = f.api["/actions/runs/5"]
        self.row.update(status="queued", conclusion=None)
        self.review = f.rows.pop(a.PROMOTE)
        del f.rows[a.BUILD]
        self.calls = 0

    def plan(self, *changes, trigger=""):
        f = self.f

        def get(path):
            if path == "/actions/runs/5":
                self.calls += 1
                return dict(self.row, **changes[self.calls-1])
            return f.get(path)

        with patch.object(n.time, "sleep") as pause:
            try:
                return dispatch.plan(get, f.sha, 5, f.digest, lambda *_:(None,None), trigger)
            finally:
                self.assertLessEqual(pause.call_count, 2)

    def test_read_again_then_one_plan(self):
        name, args = self.plan({}, dict(status="pending"), dict(status="in_progress"))
        self.assertEqual((name, args["coordinator"], self.calls), (a.BUILD, "5", 3))

    def test_unresolved_state_never_authorizes(self):
        with self.assertRaisesRegex(ValueError, "parent not active"):
            self.plan({}, {}, {})
        self.assertEqual(self.calls, 3)

    def test_invalid_identity_or_terminal_state_never_retried(self):
        for change in (dict(id=6), dict(run_attempt=2), dict(event="push"),
                       dict(head_branch="dev"), dict(head_sha="0"*40), dict(status="waiting"),
                       dict(status="completed"), dict(status="unknown"), dict(conclusion="failure"),
                       dict(head_repository={"id":1}), dict(path=".github/workflows/fake.yml")):
            with self.subTest(change=change):
                self.calls = 0
                with self.assertRaises(ValueError):
                    self.plan(change)
                self.assertEqual(self.calls, 1)

    def test_recheck_after_transition(self):
        for delta in (dict(run_attempt=2), dict(id=7), dict(head_sha="0"*40),
                      dict(event="push"), dict(conclusion="cancelled")):
            with self.subTest(delta=delta), self.assertRaises(ValueError):
                self.calls = 0
                self.plan({}, dict(delta, status="in_progress"))

    def test_event_origin_and_no_replay(self):
        self.row.update(event="workflow_run", display_title="Numa after 9")
        with self.assertRaises(ValueError):
            self.plan({}, trigger="10")
        self.assertEqual(self.calls, 1)
        self.calls = 0
        self.f.rows[a.PROMOTE] = dict(self.review, status="completed", conclusion="failure")
        self.assertIsNone(self.plan({}, dict(status="in_progress"), trigger="9"))


class DispatchOnce(unittest.TestCase):
    def setUp(self):
        self.chain = test_chain.Chain()
        self.chain.setUp()

    def test_stale_main_before_dispatch(self):
        chain = self.chain
        initial = chain.f.get
        reads = []
        def read(path):
            if path == "/git/ref/heads/main":
                reads.append(path)
                if len(reads) == 2:
                    return {"object":{"sha":"a"*40}}
            return initial(path)
        with patch.object(chain.f, "get", read), self.assertRaisesRegex(ValueError, "stale"):
            chain.run_once(5,9)
        self.assertFalse(chain.calls)

    def test_no_second_post_after_ambiguous_dispatch(self):
        chain = self.chain
        initial = chain.response
        posts = []
        def respond(request, timeout):
            if request.get_method() == "POST":
                posts.append(request.get_method())
                raise TimeoutError()
            return initial(request, timeout)
        with patch.object(chain, "response", respond), self.assertRaises(TimeoutError):
            chain.run_once(5,None)
        self.assertEqual(posts, ["POST"])


class Delivery(unittest.TestCase):
    def setUp(self):
        self.secret = "never-print-this"
        self.ticket = dict(expires=600, commitment=hashlib.sha256(self.secret.encode()).hexdigest())
        self.accept = Mock()
        self.reply = Mock(status=404)
        self.reply.getheader.side_effect = {"Content-Length":"0", "Cache-Control":"no-store"}.get
        self.conn = Mock()
        self.conn.getresponse.return_value = self.reply

    def receive(self):
        with patch.object(job.http.client, "HTTPSConnection", return_value=self.conn), \
             patch.object(job.ssl, "create_default_context"), patch.object(job.time, "time", return_value=0), \
             patch.object(job.time, "sleep"):
            return job.fetch("fixture.invalid", self.ticket, self.secret, self.accept)

    def test_empty_404_exhaustion(self):
        with self.assertRaises(job.NoEnvelope):
            self.receive()
        self.assertEqual(self.conn.request.call_count, 36)
        self.assertEqual(self.conn.close.call_count, 36)
        self.accept.assert_not_called()

    def test_ticket_guard_before_get(self):
        self.ticket["expires"] = 20
        with self.assertRaises(job.WindowClosed):
            self.receive()
        self.conn.request.assert_not_called()

    def test_bad_404_and_partial_body_never_retried(self):
        self.reply.getheader.side_effect = {"Content-Length":"1", "Cache-Control":"no-store"}.get
        with self.assertRaises(ValueError):
            self.receive()
        self.assertEqual(self.conn.request.call_count, 1)
        self.reply.status = 200
        self.accept.side_effect = ValueError(self.secret)
        with self.assertRaises(ValueError):
            self.receive()
        self.assertEqual(self.conn.request.call_count, 2)
        self.accept.assert_called_once()

    def test_finish_summary_is_fixed_and_fails_closed(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            work = root/"numa-delivery"
            work.mkdir(mode=0o700)
            ticket = dict(run=8, attempt=1)
            n.record(work/"recipient.json", ticket)
            n.record(work/"session.json", dict(binding=n.seal(ticket), cap=self.secret))
            summary = root/"summary"
            env = dict(GITHUB_RUN_ID="8", GITHUB_JOB="review", RUNNER_TEMP=tmp,
                       APPROVED_RETURN_HOST="fixture.invalid", GITHUB_STEP_SUMMARY=str(summary))
            for failure, code in ((job.NoEnvelope, "NO_ENVELOPE"), (job.WindowClosed, "WINDOW_CLOSED"),
                                  (OSError, "DELIVERY"), (None, "ARTIFACT")):
                stream = io.StringIO()
                with self.subTest(code=code), patch.dict(os.environ, GH_TOKEN=self.secret), \
                     patch.object(single, "admitted", return_value=({"previous":{}},{},{})), \
                     patch.object(job, "verified_tools"), patch.object(single.recipient, "resume"), \
                     patch.object(job, "fetch", return_value=(None, {}), side_effect=failure(self.secret) if failure else None), \
                     patch.object(single, "verify_artifact", side_effect=ValueError(self.secret)), \
                     patch.object(single.promotion, "reconcile") as publish, \
                     contextlib.redirect_stdout(stream), contextlib.redirect_stderr(stream):
                    with self.assertRaises(failure or ValueError):
                        single.run("finish", env)
                    self.assertEqual(summary.read_text(), "Numa STOP · "+code+"\n")
                    summary.unlink()
                    self.assertFalse((work/"report.json").exists())
                    self.assertEqual(stream.getvalue(), "")
                    publish.assert_not_called()
