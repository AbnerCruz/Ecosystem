"""Device-side observations. Require a separately admitted, isolated disposable lab."""
from pathlib import Path
import json
import os
import re
import runpy
import secrets
import subprocess
import numa as n

LAB = Path("/opt/numa-lab")
DRIVER = LAB/"journey"


def available(pin):
    n.require(n.pull.HEX.fullmatch(pin) and DRIVER.resolve(strict=True)==DRIVER and
              all(p.stat().st_uid==0 and not p.stat().st_mode & 0o022 for p in (LAB, DRIVER)) and
              n.sign.digest(DRIVER)==pin, "isolated Android lab not admitted")


def prove(cfg, apk, receipt, previous, pin):
    available(pin)
    # The verified receiver kit stages the observer next to this file.
    observe = runpy.run_path(str(Path(__file__).with_name("observer.py")))["observe"]
    case = secrets.token_hex(4)
    tests = cfg["trusted_checkout"]/"tests/P11Numa"
    n.require(n.sign.digest(tests/"probe-open-sync.py")=="599daf4d0a37211d0a4e885b8b04cdd39e6be843a80c759b9a6ce6739fca9720"
              and n.sign.digest(tests/"probe-abihub-transition.py")=="52137a215a41388c0ce141a58d28e454b58f5a2c54a267281731ce60ce84450d",
              "unreviewed Android probes")
    probe = runpy.run_path(str(tests/"probe-open-sync.py"))
    check = probe["probe"]
    sha = receipt["signed_sha256"]
    fields = receipt["input"]
    def lab(step):
        available(pin)
        data = subprocess.check_output([DRIVER,step,case,apk,sha,previous["signed_sha256"]],
            timeout=360 if step in ("reserve", "install-and-upgrade") else 180,env={"PATH":"/usr/bin:/bin"},stderr=subprocess.DEVNULL)
        return json.loads(data,object_pairs_hook=n.approval.unique)
    clients = lab("reserve")
    try:
        a,b = clients["devices"]
        n.require(a!=b and all(re.fullmatch(r"[a-zA-Z0-9._-]{1,80}",x) for x in (a,b))
                  and clients["disposable"] is True and clients["isolated"] is True, "lab not isolated")
        def shell(serial):
            def read(*args):
                return subprocess.check_output(["adb","-s",serial,"shell",*args],timeout=12,text=True).strip()
            return read
        left,right = shell(a),shell(b)
        n.require(not left("pm","list","packages",n.PACKAGE),"not clean")
        check["check_installed"](right,n.PACKAGE,previous["signed_sha256"])
        n.require(lab("install-and-upgrade") == {"preserved":case},"marker missing")
        def inspect():
            for device in (left,right):
                check["check_installed"](device,n.PACKAGE,sha)
                check["verified_domain"](device,n.PACKAGE,"conta.abicruz.com.br")
        inspect()
        boot = left("cat","/proc/sys/kernel/random/boot_id")
        n.require(boot and lab("edit-offline-and-reboot") == {"pending":case,"picker":False,"login":False},
                  "offline restart not observed")
        after = left("cat","/proc/sys/kernel/random/boot_id")
        n.require(after and after!=boot,"no reboot")
        # Driver restores the external network and performs only the return edit on B.
        n.require(lab("arm-reconnection")=={"armed":case},"not armed")
        args = ["python3","-IB",tests/"probe-open-sync.py","--case",case]
        # Bound even an interrupted line of probe output. The observer releases
        # each action only after its independent UI barrier, never by elapsed time.
        observe(["/usr/bin/timeout","-k","5","300"] + args + [
            "observe","--profile",cfg["trusted_checkout"]/
            "docs/architecture/numa-account-candidate/NumaAndroid.profile",
            "--profile-sha256",n.IDENTITY,"--apk-sha256",sha,"--a",a,"--b",b], lab, case)
        n.require(lab("snapshot")=={"closed":case},"snapshot missing")
        snapshot = LAB/"snapshots"/(case+".sqlite")
        n.require(snapshot.resolve(strict=True)==snapshot,"unexpected snapshot")
        snapshot_hash = n.sign.digest(snapshot)
        subprocess.run(args+["receipts",snapshot],check=True,timeout=30,stdout=subprocess.DEVNULL,
                       stderr=subprocess.DEVNULL,env={"PATH":"/usr/bin:/bin"})
        n.require(n.sign.digest(snapshot)==snapshot_hash, "changed receipt evidence")
        inspect()
        n.require(n.sign.digest(apk)==sha,"changed during tests")
        binding = dict(source=fields["source"], signed_sha256=sha,previous_sha256=previous["signed_sha256"])
        return dict(binding,**{step:n.seal([binding,step,case,pin,snapshot_hash,n.seal(receipt)]) for step in
                    ("clean_install","upgrade","app_link_verified","offline_restart_two_clients")})
    finally:
        n.require(lab("dispose")=={"disposed":case},"disposal failed")
