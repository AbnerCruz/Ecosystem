"""Local contract and refusal checks. No adb, accounts or simulated Android results."""
from pathlib import Path
import runpy
import subprocess
import unittest
from xml.etree import ElementTree as ET

DRIVER = Path(__file__).with_name("journey")
j = runpy.run_path(str(DRIVER))


class Safety(unittest.TestCase):
    def test_only_reserved_pair_and_case(self):
        for device, case in (("emulator-5558", "1234abcd"), ("emulator-5554", "../case1")):
            with self.assertRaises(j["Stop"]):
                j["Android"](device, case)

    def test_no_ambiguous_ui_input(self):
        def element(left, enabled="true"):
            return ET.Element("node", text="Novo", bounds=f"[{left},2][18,20]", enabled=enabled)
        self.assertEqual((10, 11), j["target"]([element(2)], ["Novo"]))
        for nodes in ([element(2), element(6)], [element(3, "false")], [element(20)]):
            with self.assertRaises(j["Stop"]):
                j["target"](nodes, ["Novo"])

    def test_no_manual_markers_or_replay_of_previous(self):
        d = j["Android"]("emulator-5556", "1234abcd")
        with self.assertRaises(j["Stop"]):
            d.type_marker("not a marker")
        with self.assertRaises(j["Stop"]):
            j["run"]("reserve", "1234abcd", "missing", "0"*64, "0"*64)

    def test_unexpected_environment_is_rejected_before_io(self):
        p = subprocess.run(["/usr/bin/python3","-I", DRIVER,"preflight"],
                           env={"PATH":"/usr/bin:/bin","UNEXPECTED":"1"},capture_output=True,text=True)
        self.assertNotEqual(p.returncode, 0)
        self.assertEqual(p.stderr.strip(), "requires isolated environment")


if __name__ == "__main__":
    unittest.main()
