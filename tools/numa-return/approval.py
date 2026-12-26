"""Exact main, head, merge and independent review."""
import base64
import hashlib
import json
import re
import pull


def verify_review(pr, reviews, allowed):
    if not (pr.get("merged") is True and pr.get("base", {}).get("ref") == "main" and
            re.fullmatch(r"[0-9a-f]{40}", pr.get("merge_commit_sha", ""))):
        raise ValueError("approval PR not merged to main")
    head = pr["head"]["sha"]
    if not re.fullmatch(r"[0-9a-f]{40}", head):
        raise ValueError("head missing")
    # Latest review per identity, including dismissals or requests for changes.
    latest = {}
    for review in sorted(reviews, key=lambda item: (item.get("submitted_at") or "", item["id"])):
        uid = review.get("user", {}).get("id")
        if uid is not None and review.get("state") in ("APPROVED", "CHANGES_REQUESTED", "DISMISSED"):
            latest[uid] = review
    author = pr.get("user", {}).get("id")
    if not allowed or author in allowed:
        # Author cannot satisfy independent approval, even if listed as trusted.
        allowed = set(allowed) - {author}
    if not allowed:
        raise ValueError("no independent approver configured")
    if not any(latest.get(uid, {}).get("state") == "APPROVED" and
               latest[uid].get("commit_id") == head for uid in allowed):
        raise ValueError("no independent approval of exact PR head")


def read_promotion(pr_number, version_code, access):
    return reviewed_file(pull.SOURCE_REPO, pull.SOURCE_ID, pr_number, version_code, access,
                         "docs/distribution/numa-approvals", {64279184})


def unique(pairs):
    result = {}
    for k, v in pairs:
        if k in result:
            raise ValueError("ambiguous decision")
        result[k] = v
    return result


def reviewed_file(repo, repo_id, pr_number, version_code, access, directory, allowed):
    p = f"/repos/{repo}/pulls/{int(pr_number)}"
    pr = pull.api(p, access)
    if pr["head"]["repo"]["id"] != repo_id or pr["base"]["repo"]["id"] != repo_id:
        raise ValueError("unexpected approval repository")
    reviews = []
    for page in range(1, 11):
        data = pull.api(p + f"/reviews?per_page=100&page={page}", access)
        reviews.extend(data)
        if len(data) < 100:
            break
    else:
        raise ValueError("too many reviews to verify")
    if (not pr.get("merged_at") or not pr.get("user", {}).get("id") or
            any(r.get("user", {}).get("id") in allowed and r.get("state") in ("APPROVED", "CHANGES_REQUESTED", "DISMISSED")
                and (not r.get("submitted_at") or r["submitted_at"] > pr["merged_at"]) for r in reviews)):
        raise ValueError("approval must precede integration")
    verify_review(pr, reviews, allowed)
    merge = pr["merge_commit_sha"]
    ancestry = pull.api(f"/repos/{repo}/compare/{merge}...main", access)
    if ancestry.get("status") not in ("ahead", "identical"):
        raise ValueError("approval merge not an ancestor of main")
    if not re.fullmatch(r"[1-9][0-9]*", str(version_code)):
        raise ValueError("invalid versionCode")
    path = directory + "/" + str(version_code) + ".json"
    # Confirm the exact file changed in the reviewed PR, not merely carried from an ancestor.
    files = []
    for page in range(1, 11):
        data = pull.api(p + f"/files?per_page=100&page={page}", access)
        files.extend(data)
        if len(data) < 100:
            break
    else:
        raise ValueError("too many files")
    if not any(x.get("filename") == path and x.get("status") == "added" for x in files):
        raise ValueError("immutable approval record not added by this PR")
    def fetch(ref):
        result = pull.api(f"/repos/{repo}/contents/{path}?ref={ref}", access)
        if result.get("encoding") != "base64":
            raise ValueError("unexpected manifest encoding")
        if result.get("type") != "file" or not 0 < result.get("size", 0) <= 32768:
            raise ValueError("expected small regular decision")
        return base64.b64decode("".join(result["content"].split()), validate=True)
    head_bytes = fetch(pr["head"]["sha"])
    merged_bytes = fetch(merge)
    if merged_bytes != head_bytes or fetch("main") != merged_bytes:
        raise ValueError("manifest differs from approved and current main bytes")
    record = json.loads(merged_bytes, object_pairs_hook=unique)
    return {"approval_pr": pr_number, "approval_head": pr["head"]["sha"], "approval_merge": merge,
            "manifest_sha256": hashlib.sha256(merged_bytes).hexdigest(),
            "record": record}
