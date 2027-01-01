"""Proposed hosted runner. No credential, endpoint, active identity or signing path."""
import base64
import hashlib
import json
import os
from pathlib import Path
import ssl
import subprocess
import sys
import time
import urllib.error
import urllib.request
from zipfile import ZipFile
from xml.etree import ElementTree

TOOLS = Path(__file__).resolve().parent
ROOT = TOOLS.parents[2]
APP = TOOLS.parent / "src/Mai.Android"
sys.path.insert(0, str(TOOLS))
import mai_package as m
import mai_profile

# Only an independently reviewed code change can pin the read-only HTTPS projection.
OFFER = None
WORKFLOW = ".github/workflows/institution-account-unsigned.yml"
API = "https://api.github.com"
REPO = "/repos/AbnerCruz/Ecosystem"
require = m.require


def sha(raw):
    return hashlib.sha256(raw).hexdigest()


def encode(doc):
    return json.dumps(doc, sort_keys=True, separators=(",", ":"), allow_nan=False).encode()


def write(path, data):
    with path.open("xb") as stream:
        stream.write(data)
        stream.flush()
        os.fsync(stream.fileno())


class Strict(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *args):
        return None


def read(url):
    require(url.startswith("https://"), "HTTPS required")
    client = urllib.request.build_opener(urllib.request.ProxyHandler({}), Strict())
    with client.open(urllib.request.Request(url, headers={"Cache-Control":"no-store"}), timeout=15) as r:
        if url == OFFER:
            require("no-store" in [v.strip().lower() for v in r.headers.get("Cache-Control","").split(",")],
                    "cacheable reservation")
        raw = r.read(262145)
        require(r.status == 200 and len(raw) <= 262144 and not r.headers.get("Content-Encoding"),
                "invalid metadata")
        return json.loads(raw, object_pairs_hook=m.identity["unique"])


class Admission:
    def __init__(self, work):
        require(OFFER and m.pin(os.environ["MAI_DECISION"]) and os.environ["GITHUB_RUN_ATTEMPT"] == "1",
                "inactive")
        self.work = work
        self.rid = int(os.environ["GITHUB_RUN_ID"])
        self.offer = read(OFFER)
        self.doc = doc = self.offer["statement"]
        d = m.seal(doc)
        require(d == os.environ["MAI_DECISION"] and doc["scope"] == m.SCOPE and
                doc["package"] == m.PACKAGE and self.offer["run"] == self.rid and m.pin(doc["review_sha256"]),
                "wrong decision")
        values = doc["plan"].copy()
        self.p = m.Plan(history=m.History(**values.pop("history")), **values)
        self.d = m.Decision(m.SCOPE, d, m.binding(self.p), doc["expires"])
        self.cert = base64.b64decode(self.offer["recipient"], validate=True)
        require(0 < len(self.cert) <= 8192 and sha(self.cert) == doc["recipient_sha256"]
                and sha(self.cert) != self.p.signer_sha256 and self.p.workflow_path == WORKFLOW
                and self.p.source == os.environ["GITHUB_SHA"]
                and self.p.workflow_sha256 == os.environ["MAI_DEFINITION"], "wrong definition or recipient")

    def current(self):
        require(self.offer == read(OFFER), "withdrawn")
        return self.d, self.p

    def public(self, path):
        require(path.startswith(REPO+"/"), "different repository")
        return read(API+path)

    def run(self):
        run = self.public(REPO+"/actions/runs/"+str(self.rid))
        require(run["id"] == self.rid and run["display_title"] == "Mai unsigned "+self.d.decision_sha256,
                "different execution")
        return run

    def clean_checkout(self):
        def git(*args):
            return subprocess.check_output(["git", *args], cwd=ROOT, text=True, timeout=30).strip()
        require(not git("status", "--porcelain", "--untracked-files=all", "--ignored"), "dirty source")
        return git("rev-parse", "HEAD"), git("rev-parse", "HEAD^{tree}")

    def definition(self, source, path):
        require(path == WORKFLOW and source == self.p.source, "wrong definition")
        return (ROOT / WORKFLOW).read_bytes()

    def profile(self):
        return json.loads((APP/"Account.review.json").read_bytes(), object_pairs_hook=m.identity["unique"])

    def effective_installation(self):
        native = (APP/"DeviceAccount.cs").read_bytes()
        profile = self.profile()
        projected = profile["installation"]
        # The decision pins one exact variant. No build argument can switch between them.
        require(sha(native) == self.doc["native_sha256"] and projected == self.doc["installation"]
                and (mai_profile.matches(native, profile) or mai_profile.matches(native, profile, mai_replies=True)),
                "inactive or different native profile")
        return projected

    def continuity(self, package, signer):
        require(package == m.PACKAGE and signer == self.p.signer_sha256, "different identity")
        return m.History(**self.doc["history"])

    def claim(self, slot, decision, plan, rid):
        require(self.current() == (decision, plan) and self.rid == rid and self.d.expires > time.time(),
                "changed decision")
        receipt = self.offer["receipt"]
        require(receipt == m.seal([slot, decision.decision_sha256, decision.plan_sha256, rid]),
                "unbound claim")
        require((self.work/"ready").read_bytes() == receipt.encode(), "unprepared")
        write(self.work/"claimed", receipt.encode())
        return receipt

    def check(self):
        *_, expected = m.validate(self.p.version, str(self.p.code), self)
        require(self.offer["receipt"] == expected, "missing receipt")
        return expected


def packaging_authority():
    return Admission(Path(os.environ["RUNNER_TEMP"])/"mai-account")


def inspect(apk, plan):
    require(apk.is_file() and not apk.is_symlink() and 0 < apk.stat().st_size < 128*1024*1024, "output")
    with ZipFile(apk) as z:
        names = z.namelist()
        require(len(names) == len(set(names)) and "classes.dex" in names and
                {n.split("/")[1] for n in names if n.startswith("lib/") and n.endswith(".so")} == {"arm64-v8a"}
                and not any(n.upper().startswith("META-INF/") and n.upper().endswith(
                    (".RSA",".EC",".DSA",".SF")) for n in names), "unexpected APK")
        with apk.open("rb") as stream:
            stream.seek(z.start_dir-16)
            require(stream.read(16) != b"APK Sig Block 42", "signature block")
    sdk = Path(os.environ["ANDROID_HOME"])
    tool = sdk/"build-tools/36.0.0/apksigner"
    require(subprocess.run([tool,"verify",apk], stdout=subprocess.DEVNULL,
                           stderr=subprocess.DEVNULL, timeout=90).returncode == 1, "not unsigned")
    doc = ElementTree.fromstring(subprocess.check_output(
        [sdk/"cmdline-tools/latest/bin/apkanalyzer","manifest","print",apk], timeout=60))
    a = "{http://schemas.android.com/apk/res/android}"
    app, = doc.findall("application")
    require(doc.get("package") == m.PACKAGE and doc.get(a+"versionName") == plan.version and
            doc.get(a+"versionCode") == str(plan.code) and doc.get(a+"versionCodeMajor","0") == "0"
            and app.get(a+"debuggable","false") == "false" and app.get(a+"allowBackup") == "false"
            and app.get(a+"usesCleartextTraffic") == "false", "manifest")


def delivery_receipt(a, claim, plain, cipher):
    return encode(dict(claim=claim, decision=a.d.decision_sha256, run=a.rid,
                       unsigned_sha256=plain, cms_sha256=sha(cipher)))


def seal_output(a, apk):
    claim = a.check()
    require((a.work/"claimed").read_bytes() == claim.encode(), "no admission")
    inspect(apk, a.p)
    plain = sha(apk.read_bytes())
    pem = a.work/"recipient.pem"
    write(pem, ssl.DER_cert_to_PEM_cert(a.cert).encode())
    subprocess.run(["openssl","x509","-in",pem,"-noout","-checkend","0"], check=True, timeout=10)
    stage = a.work/"staged"
    stage.mkdir(mode=0o700)
    cipher = stage/"transfer.cms"
    subprocess.run(["openssl","cms","-encrypt","-binary","-aes-256-gcm","-outform","DER",
                    "-in",apk,"-out",cipher,pem], check=True, timeout=120)
    require(0 < cipher.stat().st_size <= 134217728 and sha(apk.read_bytes()) == plain and
            a.current() == (a.d,a.p) and a.d.expires > time.time(), "output changed")
    write(stage/"receipt.json", delivery_receipt(a, claim, plain, cipher.read_bytes()))
    stage.rename(a.work/"transfer")


def package():
    a = packaging_authority()
    w = a.work
    require((w/"ready").read_bytes() == a.check().encode(), "not prepared")
    env = dict(os.environ, NUGET_PACKAGES=str(w/"account/packages"), MAI_VERIFIED_FEED=str(w/"account"))
    cmd = ["dotnet","build",str(APP),"--no-restore","-t:PackageUnsignedMaiAccount",
           "--artifacts-path",str(w/"account/build"),"-p:Configuration=Release","-p:MaiEdition=Account",
           "-p:AndroidBuildApplicationPackage=false","-p:EcoIdentityVerifiedProps="+str(w/"account/IdentityPackage.props"),
           "-p:EcoIdentityFeed="+str(w/"account"),"-p:CustomAfterMicrosoftCommonTargets="+str(TOOLS/"MaiBuild.targets"),
           "-p:AndroidSdkDirectory="+env["ANDROID_HOME"],"-p:JavaSdkDirectory="+env["JAVA_HOME"],
           "-p:MaiAccountVersionName="+a.p.version,"-p:MaiAccountVersionCode="+str(a.p.code),
           "-p:MaiAccountTag="+m.PREFIX+a.p.version]
    subprocess.run(cmd, cwd=w/"account", env=env, check=True, timeout=1200)
    apk, = (w/"account/build/bin/Mai.Android").rglob("*.apk")
    seal_output(a, apk)


def main(args):
    os.umask(0o077)
    try:
        if args == ["prepare"]:
            # The controller may not have observed this run yet. Never repeat a claim.
            until = time.monotonic() + 180
            while True:
                try:
                    a = packaging_authority()
                    break
                except urllib.error.HTTPError as error:
                    if error.code not in (404, 503) or time.monotonic() >= until:
                        raise
                    time.sleep(5)
            receipt = a.check()
            a.work.mkdir(mode=0o700)
            write(a.work/"ready", receipt.encode())
        elif args == ["package"]:
            package()
        else:
            return 1
        return 0
    except Exception:
        print("MAI006: unsigned operation stopped, reconcile before retry.", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
