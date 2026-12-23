"""Local controls for unsigned Numa packaging. No credentials or actual APK production."""
import hashlib
from pathlib import Path
import re
import runpy
import shutil
import struct
import subprocess
import sys
import tempfile
import unittest
from xml.etree import ElementTree as ET
import zipfile

HERE = Path(__file__).resolve().parent
PROJECT = HERE.parents[1] / "apps/urbe/csharp/src/Urbe.Android/Urbe.Android.csproj"
VERIFY = HERE / "verify-unsigned-apk.py"
CODE = runpy.run_path(str(VERIFY))
Refused = CODE["Refused"]
ORDER = ("AndroidPrepareForBuild _CategorizeAndroidLibraries _CreatePropertiesCache "
         "_CleanIntermediateIfNeeded _ValidateAndroidPackageProperties BeforeBuild "
         "CoreBuild AfterBuild _CompileDex _CopyPackage").split()
ENTRY = "PackageUnsignedNumaRelease"


class Targets(unittest.TestCase):
    def test_declared_target_order_and_guards(self):
        root = ET.parse(PROJECT).getroot()
        targets = {node.get("Name"): node for node in root.findall("Target")}
        prep = targets["_PrepareUnsignedNumaRelease"].get("DependsOnTargets").split(";")
        self.assertEqual(prep, ["_BeginUnsignedNumaRelease"] + ORDER[:-1])
        self.assertEqual(targets[ENTRY].get("DependsOnTargets"), "_PrepareUnsignedNumaRelease;_CopyPackage")
        self.assertEqual(targets["_BeginUnsignedNumaRelease"].get("DependsOnTargets"),
                         "RequireNumaIdentityReleaseProfile;ValidateNumaIdentityProfile;RequireUnsignedNumaRelease")
        self.assertEqual(targets["_CheckNumaUnsignedReady"].get("BeforeTargets"), "_CopyPackage")
        self.assertEqual(targets["RejectNumaReleaseSigning"].get("BeforeTargets"), "SignAndroidPackage;_Sign;_SignApk")
        self.assertEqual(targets["_CheckNumaUnsignedReady"].get("Condition"), "'$(NumaIdentityRelease)' == 'true'")
        self.assertEqual(targets["RejectNumaReleaseSigning"].get("Condition"), "'$(NumaIdentityRelease)' == 'true'")
        shell = (HERE / "build-unsigned-account-apk.sh").read_text()
        self.assertIn("-target:PackageUnsignedNumaRelease", shell)
        self.assertNotIn("dotnet publish", shell)
        self.assertNotIn("apksigner sign", shell)
        self.assertIn("-p:AndroidSigningKeyStore= -p:AndroidSigningKeyAlias=", shell)
        subprocess.run(["bash", "-n", str(HERE / "build-unsigned-account-apk.sh")], check=True)

    def test_account_launcher_label_is_distinct_from_preview(self):
        root = ET.parse(PROJECT).getroot()
        groups = [g for g in root.findall("PropertyGroup")
                  if any("NUMA_IDENTITY_RELEASE" in (e.text or "")
                         for e in g.findall("DefineConstants"))]
        self.assertEqual(len(groups), 1)
        self.assertEqual(groups[0].get("Condition"),
                         "'$(_NumaNativeSignIn)' == 'true' and '$(NumaIdentityRelease)' == 'true'")
        self.assertEqual(groups[0].findtext("DefineConstants"),
                         "$(DefineConstants);NUMA_IDENTITY_RELEASE")
        source = PROJECT.with_name("MainActivity.cs").read_text()
        self.assertRegex(source, r'#if URBE_BETA \|\| NUMA_IDENTITY_RELEASE\s+public const string Name = "Numa";'
                                  r'\s+#else\s+public const string Name = "Numa \(prévia\)";')
        self.assertIn("[Application(Label = AppInfo.Name, Icon = ", source)

    @unittest.skipUnless(shutil.which("dotnet"), "real MSBuild not installed")
    def test_real_msbuild_launcher_label_symbols(self):
        # Reuse the actual PropertyGroups with real MSBuild evaluation, without
        # pulling in an Android build or passing any operational credentials.
        local = ET.parse(PROJECT).getroot()
        root = ET.Element("Project")
        for group in local.findall("PropertyGroup"):
            root.append(group)
        cases = (
            (dict(NumaIdentityPilot="true", NumaIdentityRelease="true"), {"NUMA_IDENTITY_RELEASE", "NUMA_IDENTITY_PILOT"}),
            (dict(NumaIdentityPilot="true"), {"NUMA_IDENTITY_PILOT"}),
            (dict(UrbeChannel="beta"), {"URBE_BETA"}),
            (dict(), set()),
            (dict(NumaIdentityPilot="true", NumaIdentityRelease="true", Configuration="Debug"), set()),
            (dict(NumaIdentityPilot="true", NumaIdentityRelease="true", UrbeEmulatorBuild="true"), set()),
            (dict(NumaIdentityPilot="true", NumaIdentityRelease="true", UrbeChannel="beta"), {"URBE_BETA"}),
        )
        with tempfile.TemporaryDirectory() as work:
            ET.ElementTree(root).write(Path(work, "probe.proj"), encoding="utf-8")
            for overrides, expected in cases:
                props = dict(Configuration="Release", NumaIdentityPilot="false", NumaIdentityRelease="false",
                             UrbeChannel="", UrbeEmulatorBuild="false") | overrides
                with self.subTest(props=props):
                    result = subprocess.run(["dotnet", "msbuild", "probe.proj", "-nologo",
                                             "-getProperty:DefineConstants"] +
                                            ["-p:" + key + "=" + value for key, value in props.items()],
                                            cwd=work, capture_output=True, text=True, timeout=45)
                    self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                    relevant = {"NUMA_IDENTITY_RELEASE", "NUMA_IDENTITY_PILOT", "URBE_BETA"}
                    self.assertEqual(set(result.stdout.strip().split(";")) & relevant, expected)

    @unittest.skipUnless(shutil.which("dotnet"), "real MSBuild not installed")
    def test_real_msbuild_target_order_and_rejections(self):
        local = ET.parse(PROJECT).getroot()
        included = {"RequireUnsignedNumaRelease", "_BeginUnsignedNumaRelease", "_PrepareUnsignedNumaRelease",
                    ENTRY, "_CheckNumaUnsignedReady", "RejectNumaReleaseSigning"}
        def probe(request, **changes):
            root = ET.Element("Project")
            props = ET.SubElement(root, "PropertyGroup")
            defaults = dict(NumaIdentityRelease="true", Configuration="Release", _NumaNativeSignIn="true",
                            AndroidBuildApplicationPackage="false", AndroidPackageFormats="apk",
                            AndroidPackageFormat="apk", AndroidCreatePackagePerAbi="false",
                            RuntimeIdentifiers="android-arm64", EmbedAssembliesIntoApk="true",
                            AndroidUseSharedRuntime="false", AndroidKeyStore="true")
            for key, value in (defaults | changes).items():
                ET.SubElement(props, key).text = value
            for node in local.findall("Target"):
                if node.get("Name") in included:
                    root.append(node)
            # The real profile checking targets are exercised by prepare-account-apk.sh.
            # Here the Android tasks and the independently tested profile check are inert.
            for name in ["RequireNumaIdentityReleaseProfile", "ValidateNumaIdentityProfile"]:
                ET.SubElement(root, "Target", Name=name)
            for name in ORDER + ["_Sign", "_SignApk", "SignAndroidPackage"]:
                target = ET.SubElement(root, "Target", Name=name)
                ET.SubElement(target, "WriteLinesToFile", File="steps", Lines=name)
            with tempfile.TemporaryDirectory() as work:
                ET.ElementTree(root).write(Path(work, "probe.proj"), encoding="utf-8")
                result = subprocess.run(["dotnet", "msbuild", "probe.proj", "-nologo", "-t:" + request],
                                        cwd=work, capture_output=True, text=True, timeout=45)
                log = Path(work, "steps")
                return result, log.read_text().splitlines() if log.exists() else []
        result, steps = probe(ENTRY)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertEqual(ORDER, steps)
        for target in ("_CopyPackage", ";".join(ORDER), "_BeginUnsignedNumaRelease;_CopyPackage",
                       "_Sign", "_SignApk", "SignAndroidPackage"):
            with self.subTest(target=target):
                result, steps = probe(target)
                self.assertNotEqual(result.returncode, 0)
                self.assertNotIn("_CopyPackage", steps)
                self.assertFalse(set(steps) & {"_Sign", "_SignApk", "SignAndroidPackage"})
        for change in (dict(AndroidSigningKeyAlias="fixture"), dict(Configuration="Debug"),
                       dict(RuntimeIdentifiers="android-x64"), dict(UrbeChannel="beta"),
                       dict(AndroidBuildApplicationPackage="true"), dict(NumaIdentityRelease="false")):
            with self.subTest(change=change):
                result, steps = probe(ENTRY, **change)
                self.assertNotEqual(result.returncode, 0)
                self.assertEqual(steps, [])


class Archive(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.apk = self.root / "fixture.apk"
        self.profile = self.root / "NumaAndroid.profile"
        self.sync = self.root / "NumaSync.profile"
        self.profile.write_text("com.example.numa|" + "AB" * 32 +
                                "|https://account.example/realms/eco|example-numa|example-sync|account.example|/numa/account/callback\n")
        self.sync.write_text("https://account.example/|fixture-01\n")
        self.entries = {
            "AndroidManifest.xml": b"fixture",
            "classes.dex": b"dex\n",
            "lib/arm64-v8a/libSkiaSharp.so": b"fixture library",
            "assets/numa/NumaAndroid.profile": self.profile.read_bytes(),
            "assets/numa/NumaSync.profile": self.sync.read_bytes(),
        }

    def write(self):
        with zipfile.ZipFile(self.apk, "w") as file:
            for name, content in self.entries.items():
                file.writestr(name, content)

    def verify_archive(self):
        CODE["verify_archive"](self.apk, self.profile.read_bytes(), self.sync.read_bytes())

    def test_matching_unsigned_archive(self):
        self.write()
        self.verify_archive()

    def test_v1_signature_rejected(self):
        self.entries["META-INF/CERT.RSA"] = b"signature"
        self.write()
        with self.assertRaisesRegex(Refused, "v1 signature"):
            self.verify_archive()

    def test_apk_signing_block_rejected(self):
        self.write()
        raw = bytearray(self.apk.read_bytes())
        eocd = raw.rfind(b"PK\x05\x06")
        start = struct.unpack_from("<I", raw, eocd + 16)[0]
        block = struct.pack("<Q", 24) + struct.pack("<Q", 24) + b"APK Sig Block 42"
        raw[start:start] = block
        struct.pack_into("<I", raw, eocd + len(block) + 16, start + len(block))
        self.apk.write_bytes(raw)
        with self.assertRaisesRegex(Refused, "signing block"):
            self.verify_archive()

    def test_wrong_abi_rejected(self):
        self.entries["lib/x86_64/libfixture.so"] = b"extra ABI"
        self.write()
        with self.assertRaisesRegex(Refused, "only ARM64"):
            self.verify_archive()

    def test_wrong_embedded_profile_rejected(self):
        self.entries["assets/numa/NumaSync.profile"] = b"https://another.example/|wrong"
        self.write()
        with self.assertRaisesRegex(Refused, "NumaSync.profile"):
            self.verify_archive()

    def test_missing_dex_rejected(self):
        del self.entries["classes.dex"]
        self.write()
        with self.assertRaisesRegex(Refused, "DEX"):
            self.verify_archive()

    def test_cli_rejects_signed_or_wrong_version_even_when_archive_matches(self):
        self.write()
        tool = self.root / "fixture-tool"
        tool.write_text("""#!/usr/bin/env python3
from pathlib import Path
import sys
tool = Path(sys.argv[0])
name = tool.name if tool.name != 'apkanalyzer' else sys.argv[2]
print(tool.with_name(name + '.out').read_text())
sys.exit(int(tool.with_name(name + '.status').read_text()))
""")
        for name in ("aapt2", "apkanalyzer", "apksigner"):
            target = self.root / name
            shutil.copyfile(tool, target)
            target.chmod(0o700)
        expected_badging = "package: name='com.example.numa' versionCode='7' versionName='1.2.3'\napplication-label:'Numa'"
        xml = '''<manifest xmlns:android="http://schemas.android.com/apk/res/android">
<uses-permission android:name="android.permission.ACCESS_NETWORK_STATE"/>
<application><activity android:name="urbe.androidhost.NumaReturnActivity" android:exported="true">
<intent-filter android:autoVerify="true"><action android:name="android.intent.action.VIEW"/>
<category android:name="android.intent.category.DEFAULT"/><category android:name="android.intent.category.BROWSABLE"/>
<data android:scheme="https" android:host="account.example" android:path="/numa/account/callback"/>
</intent-filter></activity></application></manifest>'''
        def set_output(name, value, status=0):
            (self.root / (name + ".out")).write_text(value)
            (self.root / (name + ".status")).write_text(str(status))
        set_output("aapt2", expected_badging)
        set_output("debuggable", "false")
        set_output("print", xml)
        set_output("apksigner", "DOES NOT VERIFY", 1)
        command = [sys.executable, "-I", str(VERIFY), str(self.profile), str(self.sync), str(self.apk),
                   "--profile-sha256", hashlib.sha256(self.profile.read_bytes()).hexdigest(),
                   "--sync-sha256", hashlib.sha256(self.sync.read_bytes()).hexdigest(),
                   "--version-name", "1.2.3", "--version-code", "7"]
        for name in ("aapt2", "apkanalyzer", "apksigner"):
            command += ["--" + name, str(self.root / name)]
        good = subprocess.run(command, capture_output=True, text=True, timeout=15)
        self.assertEqual(0, good.returncode, good.stdout + good.stderr)
        set_output("apksigner", "Verifies", 0)
        signed = subprocess.run(command, capture_output=True, text=True, timeout=15)
        self.assertNotEqual(0, signed.returncode)
        self.assertIn("verified a signature", signed.stderr)
        set_output("apksigner", "DOES NOT VERIFY", 1)
        set_output("aapt2", expected_badging.replace("versionCode='7'", "versionCode='8'"))
        wrong = subprocess.run(command, capture_output=True, text=True, timeout=15)
        self.assertNotEqual(0, wrong.returncode)
        self.assertIn("package or version", wrong.stderr)


if __name__ == "__main__":
    unittest.main()
