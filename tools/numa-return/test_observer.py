"""Receiver protocol tests. No APK, service, release, accounts or Android results."""
import hashlib
from pathlib import Path
import re
import runpy
import sys
import unittest

ROOT = Path(__file__).resolve().parents[2]
OBSERVER = ROOT/"tools/numa-lab/observer.py"
observe = runpy.run_path(str(OBSERVER))["observe"]
PROBE = ROOT/"tests/P11Numa/probe-open-sync.py"
CASE = "aabbccdd"


class Barriers(unittest.TestCase):
    def setUp(self):
        self.actions = []

    def lab(self, action):
        self.actions.append(action)
        return {{"resume":"online", "reply":"edited"}[action]: CASE}

    def stream(self, order, *, status=0, lab=None):
        # Read the original flushed messages from the reviewed probe, not the consumer.
        lines = re.findall(r'print\("([^"]+)"(?:, flush=True)?\)', PROBE.read_text())[:3]
        self.assertEqual(3, len(lines))
        payload = "".join(lines[i] + "\n" for i in order)
        cmd = [sys.executable, "-IB", "-c",
               "import os,sys; assert set(os.environ)<={'PATH','LC_CTYPE'}; "
               "sys.stdout.write(sys.argv[1]); sys.exit(int(sys.argv[2]))", payload, str(status)]
        observe(cmd, lab or self.lab, CASE)

    def test_order_and_environment(self):
        self.stream([0,1,2])
        self.assertEqual(["resume","reply"], self.actions)

    def test_missing_reordered_repeated_and_trailing_frames(self):
        for order, expected in (([], []), ([1,0,2], []), ([0,0,2], ["resume"]),
                                ([0,2], ["resume"]), ([0,1], ["resume","reply"]),
                                ([0,1,2,2], ["resume","reply"])):
            with self.subTest(order=order):
                self.actions.clear()
                with self.assertRaises(RuntimeError):
                    self.stream(order)
                self.assertEqual(expected, self.actions)

    def test_stale_case_or_failed_probe(self):
        def stale(action):
            self.actions.append(action)
            return {"online":"badc0de0"}
        with self.assertRaises(RuntimeError):
            self.stream([0,1,2], lab=stale)
        self.assertEqual(["resume"], self.actions)
        with self.assertRaises(RuntimeError):
            self.stream([0,1,2], status=1)

    def test_real_probe_rejects_same_device_before_actions(self):
        profile = ROOT/"docs/architecture/numa-account-candidate/NumaAndroid.profile"
        args = [sys.executable, "-IB", PROBE, "--case", CASE, "observe", "--profile", profile,
                "--profile-sha256", hashlib.sha256(profile.read_bytes()).hexdigest(),
                "--a", "emulator-5554", "--b", "emulator-5554", "--apk-sha256", "0"*64]
        with self.assertRaises(RuntimeError):
            observe(args, self.lab, CASE)
        self.assertFalse(self.actions)

    def test_actual_receiver_and_dispatch_pins(self):
        workflow = (ROOT/".github/workflows/numa-account-promote.yml").read_text()
        # DEC-0084 separates the lab from the artifact-only receiver.
        receiver = "approval.py authorization.py job.py numa.py promotion.py pull.py recipient.py sign.py single.py"
        dispatcher = "approval.py authorization.py dispatch.py numa.py promotion.py pull.py sign.py"
        lists = re.findall(r'files=\((.+)\)', workflow)
        pins = re.findall(r'pin=([0-9a-f]{64})\n', workflow)
        self.assertEqual(lists, [receiver]*4)
        self.assertEqual(len(pins), 4)
        self.assertEqual(workflow.count('sha256sum "${files[@]}" | sha256sum | grep -Fxq "$pin  -"'), 4)
        coordinator = (ROOT/".github/workflows/release-reconcile.yml").read_text()
        expression = r"sha256sum ([a-z. ]+) \| sha256sum \| grep -Fxq '([a-f0-9]{64})  -'"
        entry, = re.findall(expression, coordinator)
        self.assertEqual(entry[0], dispatcher)
        for listing, pin in [*zip(lists, pins), entry]:
            names = listing.split()
            def seal(change):
                h = hashlib.sha256()
                for f in names:
                    path = Path(__file__).with_name(f)
                    data = path.read_bytes() + (b"!" if change==f else b"")
                    h.update(f"{hashlib.sha256(data).hexdigest()}  {f}\n".encode())
                return h.hexdigest()
            self.assertEqual(pin, seal(None))
            for name in names:
                self.assertNotEqual(pin, seal(name))

    def test_isolated_lab_and_both_original_probes(self):
        # Test fixtures only. Neither hash authorizes a deployment.
        for path, expected in (
            (OBSERVER, "6eb6d221baca9e38247f91a958082d6ac64063d16404ed0c5c8137edd158cefb"),
            (Path(__file__).with_name("devices.py"), "319305416aea64a88d06cf7ade53a66ebd1f194157eb865247caf0ab52d5ae95"),
        ):
            self.assertEqual(hashlib.sha256(path.read_bytes()).hexdigest(), expected)
        receiver = Path(__file__).with_name("devices.py").read_text()
        for p in (PROBE, PROBE.with_name("probe-abihub-transition.py")):
            self.assertIn(hashlib.sha256(p.read_bytes()).hexdigest(), receiver)


if __name__ == "__main__":
    unittest.main()
