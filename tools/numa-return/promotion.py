"""Read-only origin and collision checks. Only the independently authorized Qnax publisher can switch files."""
import json
import re
import urllib.request
import zipfile
import authorization as a
import numa as n
from numa import require, sign


MEDIA = "application/vnd.android.package-archive"
# No GitHub settings, credentials, proxies or redirect handlers on this client.
PUBLIC = urllib.request.build_opener(urllib.request.ProxyHandler({}), n.pull.NoRedirect())


def _read(name, limit, *, apk=False):
    require((not apk and name == "catalog.json") or (apk and re.fullmatch("[a-f0-9]{64}[.]apk",name)),
            "invalid origin path")
    url = a.ORIGIN + name
    request = urllib.request.Request(url, headers={"Accept-Encoding":"identity","Cache-Control":"no-store"})
    with PUBLIC.open(request, timeout=45) as response:
        h = response.headers
        length, = h.get_all("Content-Length", [])
        require(response.status == 200 and response.geturl() == url and re.fullmatch("[1-9][0-9]{0,8}",length)
                and int(length) <= limit and (not apk or int(length) == limit)
                and len(h.get_all("Content-Type",[])) == len(h.get_all("Cache-Control",[])) == 1
                and h.get_content_type() == (MEDIA if apk else "application/json")
                and "no-store" in [item.strip().lower() for item in h["Cache-Control"].split(",")]
                and all(h.get(k) is None for k in ("Content-Encoding","Content-Range","Transfer-Encoding","Location")),
                "unexpected origin response")
        remaining = int(length)
        while remaining:
            chunk = response.read(min(65536,remaining))
            require(0 < len(chunk) <= remaining, "short origin read")
            remaining -= len(chunk)
            yield chunk
        require(not response.read(1), "trailing origin bytes")


def predecessor(i, full=False):
    """Bind the generation to the integrated intent. Hash the public APK before dispatching the build."""
    prev = i["previous"]
    code = int(prev["versionCode"])
    generation = a.generation(i)-1
    require((prev == a.PREDECESSOR and generation == 1)
            or (generation >= 2 and code >= 2000089 and prev["signed_sha256"] != a.PREDECESSOR["signed_sha256"]
                and ((code == 2000089 and prev["versionName"] == "2.0.3") or
                     (code > 2000089 and n.version(prev["versionName"]) > (2,0,3)))),
            "unsupported direct lineage")
    raw = b"".join(_read("catalog.json",4096))
    row = json.loads(raw,object_pairs_hook=n.approval.unique)
    size = row["size"]
    expected = dict(product="urbe",package=n.PACKAGE,certificate=n.CERT,code=code,version=prev["versionName"],
                    generation=generation,size=size,sha256=prev["signed_sha256"])
    require(type(size) is int and 0 < size <= n.pull.LIMIT and (code != 2000086 or size == 49494643)
            and raw == a.canonical(expected), "wrong official predecessor")
    if full:
        digest = n.hashlib.sha256()
        for block in _read(expected["sha256"]+".apk",size,apk=True):
            digest.update(block)
        require(digest.hexdigest() == expected["sha256"] and b"".join(_read("catalog.json",4096)) == raw,
                "predecessor bytes or generation changed")


def channel(get, i, full=False):
    # Archived GitHub history is not an authority for the direct predecessor.
    # No tag, draft or release in this namespace may compete with the VPS.
    for page in range(1,21):
        batch = get(f"/releases?per_page=100&page={page}")
        require(type(batch) is list and len(batch) <= 100, "incomplete release history")
        for row in batch:
            tag = row["tag_name"]
            if tag.startswith(n.PREFIX):
                require(row["draft"] is False and n.version(tag[len(n.PREFIX):]) <= (2,0,2)
                        and tag != n.PREFIX+i["versionName"], "competing release")
        if len(batch) < 100:
            break
    else:
        raise ValueError("incomplete release history")
    prefix = "refs/tags/"+n.PREFIX
    refs = get("/git/matching-refs/tags/"+n.PREFIX)
    require(type(refs) is list and len(refs)<100 and
            all(r["ref"].startswith(prefix) and n.version(r["ref"][len(prefix):]) <= (2,0,2)
                and r["ref"] != prefix+i["versionName"] for r in refs), "competing tag")
    predecessor(i,full)
    return True


def verify_profiles(apk):
    with zipfile.ZipFile(apk) as archive:
        for name, digest in (("NumaAndroid", n.IDENTITY), ("NumaSync", n.SYNC)):
            require(n.hashlib.sha256(archive.read("assets/numa/"+name+".profile")).hexdigest() == digest,
                    "profile changed")


def reconcile(i, policy, receipt, apk, evidence, ticket, report, still_authorized):
    """Commit to the second job's actual ticket and approval, never to a release or installation."""
    data = receipt["input"]
    previous = i["previous"]
    require(policy["allow_publication"] is True and policy["mode"] == a.DIRECT and policy["origin"] == a.ORIGIN
            and policy == a.policy(i,data,ticket["run"],report) and policy["expires"] > n.time.time()
            and ticket["attempt"] == 1 and ticket["decision"] == n.seal(policy)
            and n.time.time() < ticket["expires"] <= policy["expires"], "wrong or expired ticket")
    require(receipt["state"] == "signed-private-not-published" and n.seal(receipt) == policy["receipt_sha256"]
            and n.seal(previous) == policy["previous_sha256"], "wrong receipt or previous version")
    require(data["package"] == n.PACKAGE and data["signer_sha256"] == n.CERT
            and data["identityProfileSha256"] == n.IDENTITY and data["syncProfileSha256"] == n.SYNC
            and re.fullmatch("[0-9a-f]{40}", data["source"])
            and data["versionCode"] == i["versionCode"] == a.successor(previous)
            and data["versionName"] == i["versionName"]
            and n.version(data["versionName"]) > n.version(previous["versionName"]), "wrong channel")
    sign.check_version(data,previous)
    require(receipt["signed_sha256"] == policy["signed_sha256"] == sign.digest(apk)
            and apk.stat().st_size == receipt["signed_size"] == policy["signed_size"]
            and sign.payload(apk) == receipt["payload_sha256"], "wrong signed bytes")
    verify_profiles(apk)
    require(report["evidence"] == evidence == a.artifact(data,previous,receipt["signed_sha256"],
                                                          receipt["payload_sha256"]), "wrong validation scope")
    still_authorized()
    require(n.time.time() < ticket["expires"] and sign.digest(apk) == policy["signed_sha256"], "authorization expired")
    return dict(state="verified-awaiting-qnax",ticket_sha256=n.seal(ticket),decision=n.seal(policy),proof=n.seal(report))
