"""Drive the loopback browser redirects; the C# adapters own credentials exchange."""
import subprocess
from urllib.parse import urljoin, urlsplit
import l05_oidc as o

def safe(url, port):
    parsed = urlsplit(url)
    assert (parsed.scheme, parsed.hostname, parsed.port) == ("http", "127.0.0.1", port)

with subprocess.Popen(["dotnet", "adapter/bin/Debug/net10.0/AdapterProbe.dll"],
                      stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True) as child:
    try:
        for i, port in enumerate([17611, 17612]):
            url = child.stdout.readline().strip()
            safe(url, 17610)
            result = o.req(url)
            if i == 0:
                assert result[0] == 200
                form = o.Forms()
                form.feed(result[2].decode())
                target = urljoin(url, form.action)
                safe(target, 17610)
                result = o.req(target, {"username": o.USER, "password": o.PASSWORD, "credentialId": ""})
            assert result[0] in (302, 303)
            callback = result[1]["Location"]
            safe(callback, port)
            child.stdin.write(callback + "\n")
            child.stdin.flush()
        line = child.stdout.readline().strip()
        assert line.startswith("PASS C#")
        assert child.wait(timeout=20) == 0
        print(line)
    finally:
        if child.poll() is None:
            child.kill()
            child.wait(timeout=10)
