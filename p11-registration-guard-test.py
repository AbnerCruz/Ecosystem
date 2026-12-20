#!/usr/bin/env python3
"""Offline quota tests; no real account or network is created."""
import concurrent.futures
import importlib.util
import pathlib
import tempfile
import unittest

p = pathlib.Path(__file__).with_name("p11-registration-guard.py")
s = importlib.util.spec_from_file_location("guard", p)
g = importlib.util.module_from_spec(s)
s.loader.exec_module(g)
class GuardTest(unittest.TestCase):
    def test_rolling_limits(self):
        with tempfile.TemporaryDirectory() as d:
            p = pathlib.Path(d)/"test.sqlite"; now=100000
            self.assertEqual(sum(g.reserve(p,now) for _ in range(15)),10)
            self.assertFalse(g.reserve(p,now+599))
            self.assertTrue(g.reserve(p,now+600))
            self.assertEqual(sum(g.reserve(p,now+1200) for _ in range(10)),10)
            self.assertEqual(sum(g.reserve(p,now+1800) for _ in range(10)),10)
            self.assertEqual(sum(g.reserve(p,now+2400) for _ in range(15)),9)
            self.assertFalse(g.reserve(p,now+3600))
            self.assertTrue(g.reserve(p,now+86400))
    def test_concurrent_admission(self):
        with tempfile.TemporaryDirectory() as d:
            p=pathlib.Path(d)/"concurrent.sqlite"; now=100000
            with concurrent.futures.ThreadPoolExecutor(max_workers=16) as ex:
                results=list(ex.map(lambda _:g.reserve(p,now),range(25)))
            self.assertEqual(sum(results),10)
if __name__=="__main__": unittest.main()
