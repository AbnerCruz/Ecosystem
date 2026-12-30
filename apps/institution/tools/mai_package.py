"""Inert admission for PackageUnsignedMaiAccount. No signer or publisher."""
from dataclasses import asdict, dataclass
import hashlib
import json
from pathlib import Path
import re
import runpy
import sys
import time

identity = runpy.run_path(str(Path(__file__).with_name("check_mai_identity.py")))
require = identity["require"]
PACKAGE = identity["PACKAGE"]
SCOPE = "institution-account/unsigned/v1"
PREFIX = "institution-account-v"


def seal(data):
    return hashlib.sha256(json.dumps(data, sort_keys=True, separators=(",", ":"),
                                     allow_nan=False).encode()).hexdigest()


def pin(s, n=64):
    return type(s) is str and re.fullmatch("[0-9a-f]{%d}" % n, s) and s != "0"*n


def stable(version):
    require(type(version) is str and re.fullmatch(r"(0|[1-9][0-9]*)(\.(0|[1-9][0-9]*)){2}", version),
            "stable version required")
    return tuple(map(int, version.split(".")))


@dataclass(frozen=True)
class History:
    # From the trusted continuity reader only. No history is never a first-issue proof.
    kind: str
    proof_sha256: str
    package: str
    signer_sha256: str
    version: str = ""
    code: int = 0
    signed_sha256: str = ""


@dataclass(frozen=True)
class Plan:
    source: str
    tree: str
    version: str
    code: int
    signer_sha256: str
    profile_sha256: str
    workflow_id: int
    workflow_path: str
    workflow_sha256: str
    actor_id: int
    history: History


@dataclass(frozen=True)
class Decision:
    # Independently authenticated and checked for revocation, never loaded from the build.
    scope: str
    decision_sha256: str
    plan_sha256: str
    expires: int


def binding(plan):
    return seal(dict(scope=SCOPE, product="institution", package=PACKAGE, tag=PREFIX+plan.version,
                     repository_id=1398477796, ref="refs/heads/main", **asdict(plan)))


def source_matches(authority, p):
    # Independent metadata. No network client or token is exposed to the project.
    repo = "/repos/AbnerCruz/Ecosystem"
    ref = authority.public(repo + "/git/ref/heads/main")
    commit = authority.public(repo + "/git/commits/" + p.source)
    definition = authority.definition(p.source, p.workflow_path)
    return (ref["ref"] == "refs/heads/main" and ref["object"]["type"] == "commit"
            and ref["object"]["sha"] == commit["sha"] == p.source and commit["tree"]["sha"] == p.tree
            and authority.clean_checkout() == (p.source, p.tree)
            and type(definition) is bytes and 0 < len(definition) <= 1048576
            and hashlib.sha256(definition).hexdigest() == p.workflow_sha256)


def validate(version, code, authority=None):
    """The future trusted adapter supplies independent observations and an atomic claim."""
    require(authority is not None, "inactive")
    decision, p = authority.current()
    require(type(p) is Plan and type(p.history) is History and type(decision) is Decision
            and decision.scope == SCOPE and type(decision.expires) is int and decision.expires > time.time()
            and pin(decision.decision_sha256) and decision.plan_sha256 == binding(p), "no live decision")
    require(version == p.version and type(p.code) is int and 0 < p.code <= 2100000000 and
            code == str(p.code) and pin(p.source, 40) and pin(p.tree, 40) and pin(p.signer_sha256)
            and pin(p.workflow_sha256) and pin(p.profile_sha256)
            and all(type(i) is int and i > 0 for i in (p.workflow_id, p.actor_id))
            and re.fullmatch(r"\.github/workflows/institution-account-[a-z0-9-]+\.ya?ml", p.workflow_path),
            "wrong edition or pins")
    number = stable(version)
    h = p.history
    require(h.package == PACKAGE and h.signer_sha256 == p.signer_sha256 and
            type(h.code) is int and pin(h.proof_sha256) and
            ((h.kind == "first" and h == History("first", h.proof_sha256, PACKAGE, p.signer_sha256)) or
             (h.kind == "published" and pin(h.signed_sha256) and 0 < h.code < p.code and
              stable(h.version) < number)), "unconfirmed predecessor")

    run = authority.run()
    rid = run["id"]
    require(type(rid) is int and rid > 0 and run["event"] == "workflow_dispatch" and
            run["status"] == "in_progress" and run["head_branch"] == "main" and
            run["head_sha"] == p.source and run["path"] == p.workflow_path and
            type(run["run_attempt"]) is int and run["run_attempt"] == 1 and
            all(type(n) is int for n in (run["workflow_id"], run["actor"]["id"], run["triggering_actor"]["id"]))
            and run["workflow_id"] == p.workflow_id and
            run["actor"]["id"] == run["triggering_actor"]["id"] == p.actor_id and
            all(run[k]["id"] == 1398477796 and run[k]["full_name"] == "AbnerCruz/Ecosystem"
                for k in ("repository", "head_repository")), "wrong run")
    # Compare the disabled registration projection with the separately attested effective client.
    profile = authority.profile()
    identity["check"](profile)
    require(seal(profile) == p.profile_sha256 and
            profile["installation"]["CertificateSha256"] == p.signer_sha256.upper() and
            authority.effective_installation() == profile["installation"], "wrong profile")
    require(authority.continuity(PACKAGE, p.signer_sha256) == h, "history changed")
    require(source_matches(authority, p)
            and authority.current() == (decision, p) and decision.expires > time.time(),
            "stale authorization")
    # Unique by application + predecessor, not run. The controller must atomically recheck
    # the live decision, run, source and history before consuming. Ambiguity never retries.
    slot = seal([SCOPE, PACKAGE, h.signed_sha256 or "first"])
    receipt = seal([slot, decision.decision_sha256, decision.plan_sha256, rid])
    return slot, decision, p, rid, receipt


def admit(version, code, authority=None):
    slot, decision, p, rid, receipt = validate(version, code, authority)
    require(authority.claim(slot, decision, p, rid) == receipt, "not exclusively claimed")
    return receipt


def main(args, authority=None):
    try:
        version, code = args
        admit(version, code, authority)
    except Exception:
        return 1
    return 0


if __name__ == "__main__":
    sys.path.insert(0, str(Path(__file__).resolve().parent))
    sys.modules["mai_package"] = sys.modules[__name__]
    from mai_runner import packaging_authority
    try:
        adapter = packaging_authority()
    except Exception:
        sys.exit(1)
    sys.exit(main(sys.argv[1:], adapter))
