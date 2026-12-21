"""Exercise the pilot targets with real MSBuild and inert Android tasks, without secrets."""
from pathlib import Path
import subprocess
import tempfile
import unittest
import xml.etree.ElementTree as ET

PROJECT = Path(__file__).resolve().parents[1] / "src/Hub.Android/Hub.Android.csproj"
ORDER = ("AndroidPrepareForBuild _CategorizeAndroidLibraries _CreatePropertiesCache "
         "_CleanIntermediateIfNeeded _ValidateAndroidPackageProperties BeforeBuild "
         "CoreBuild AfterBuild _CompileDex _CopyPackage").split()
OLD = "_CleanIntermediateIfNeeded;PrepareForBuild;ResolveReferences;Compile;_CopyPackage"
ENTRY = "PackageUnsignedHubPilot"


class Packaging(unittest.TestCase):
    def probe(self, targets, nested=False, **overrides):
        # Isolated project: only the local targets are real. No SDK import, signing or APK.
        root = ET.Element("Project")
        props = ET.SubElement(root, "PropertyGroup")
        repo = "AbnerCruz/Eco-Hub-Transfer-P11"
        values = dict(HubIdentityPilot="true", Configuration="Release",
                      AndroidBuildApplicationPackage="false", AndroidPackageFormats="apk",
                      AndroidKeyStore="true", ApplicationId="io.ecosystem.hub.pilot",
                      AndroidManifest="IdentityPilot/AndroidManifest.AppLink.xml",
                      EcoPilotClient="eco-hub", EcoPilotAppLinkHost="conta.abicruz.com.br",
                      EcoPilotIssuer="https://conta.abicruz.com.br/realms/eco",
                      EcoPilotSigningSha256="A" * 64, EcoIdentityVerifiedProps="probe.proj",
                      GITHUB_ACTIONS="true", GITHUB_REPOSITORY=repo, GITHUB_EVENT_NAME="push",
                      GITHUB_WORKFLOW_REF=repo + "/.github/workflows/hub-p11-android-check.yml@refs/heads/main")
        for name, value in (values | overrides).items():
            ET.SubElement(props, name).text = value
        for target in ET.parse(PROJECT).findall("Target"):
            root.append(target)
        for name in sorted(set(ORDER + OLD.split(";") + ["_Sign", "_SignApk", "SignAndroidPackage"])):
            target = ET.SubElement(root, "Target", Name=name)
            if nested and name == "CoreBuild":
                ET.SubElement(target, "MSBuild", Projects="$(MSBuildProjectFullPath)",
                              Targets="PrepareForBuild", Properties="InnerBuild=true")
            ET.SubElement(target, "WriteLinesToFile", File="steps", Lines=name)
        with tempfile.TemporaryDirectory() as d:
            ET.ElementTree(root).write(Path(d, "probe.proj"), encoding="utf-8")
            run = subprocess.run(["dotnet", "msbuild", "probe.proj", "-nologo", "-t:" + targets],
                                 cwd=d, text=True, capture_output=True, timeout=45)
            log = Path(d, "steps")
            return run.returncode, run.stdout + run.stderr, log.read_text().splitlines() if log.exists() else []

    def test_release_pilot_has_independent_version(self):
        hub = PROJECT.parents[2]
        for pilot, config, file in [('true', 'Release', 'PILOT_VERSION'),
                                    ('true', 'Debug', 'VERSION'),
                                    ('false', 'Release', 'VERSION')]:
            with self.subTest(pilot=pilot, config=config), tempfile.TemporaryDirectory() as d:
                root = ET.Element('Project')
                ET.SubElement(root, 'Import', Project=str(hub / 'Directory.Build.props'))
                probe = Path(d, 'probe.proj')
                ET.ElementTree(root).write(probe)
                version = subprocess.check_output(
                    ['dotnet', 'msbuild', str(probe), '-nologo', '-getProperty:Version',
                     '-p:HubIdentityPilot=' + pilot, '-p:Configuration=' + config],
                    text=True, timeout=45).strip()
                self.assertEqual((hub / file).read_text().strip(), version)

    def test_unsigned_entry_orders_all_steps(self):
        rc, output, steps = self.probe(ENTRY)
        self.assertEqual(0, rc, output)
        self.assertEqual(ORDER, steps)

    def test_inner_prepare_can_run_without_outer_target_state(self):
        rc, output, steps = self.probe(ENTRY, nested=True)
        self.assertEqual(0, rc, output)
        expected = ORDER.copy()
        expected.insert(expected.index("CoreBuild"), "PrepareForBuild")
        self.assertEqual(expected, steps)

    def test_partial_sequence_is_rejected(self):
        for targets in (OLD, "Compile;_CopyPackage", "_CopyPackage",
                        "_BeginUnsignedHubPilot;_CopyPackage", ";".join(ORDER)):
            with self.subTest(targets=targets):
                rc, output, steps = self.probe(targets)
                self.assertNotEqual(0, rc)
                self.assertIn("Use PackageUnsignedHubPilot", output)
                self.assertNotIn("_CopyPackage", steps)

    def test_no_build_in_wrong_context(self):
        for change in (dict(GITHUB_EVENT_NAME="pull_request"), dict(Configuration="Debug"),
                       dict(AndroidSigningKeyAlias="fixture"), dict(AndroidBuildApplicationPackage="true"),
                       dict(HubIdentityPilot="false")):
            with self.subTest(change=change):
                rc, output, steps = self.probe(ENTRY, **change)
                self.assertNotEqual(0, rc, output)
                self.assertNotIn("MSB4057", output)
                self.assertEqual([], steps)

    def test_no_signing(self):
        for name in ("_Sign", "_SignApk", "SignAndroidPackage"):
            rc, output, steps = self.probe(name)
            self.assertNotEqual(0, rc)
            self.assertIn("Pilot signing is restricted", output)
            self.assertEqual([], steps)

    def test_standalone_unchanged(self):
        rc, output, steps = self.probe(OLD, HubIdentityPilot="false")
        self.assertEqual(0, rc, output)
        self.assertEqual(OLD.split(";"), steps)


if __name__ == "__main__":
    unittest.main()
