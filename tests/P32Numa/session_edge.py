"""Additional fixture for the split listener. No external DNS, IdP, or certificate."""
import http.client
import signal
import socket
import ssl
import time
from unittest.mock import patch

from native import check

HOST = 'conta.invalid'
INFO = '/realms/eco/protocol/openid-connect/userinfo'
PRIVATE = '127.0.0.1'
EDGES = ('127.0.0.2', '127.0.0.3')


def isolate(stack):
    resolve = socket.getaddrinfo

    def local(name, port, *args, **kwargs):
        address = EDGES[0] if name == HOST else name
        check(address in (PRIVATE, *EDGES), "non-local name")
        return resolve(address, port, *args, **kwargs)

    stack.enter_context(patch.object(socket, "getaddrinfo", local))


def config_for(port, routes):
    return """{
    admin off
    auto_https off
}
https://conta.invalid {
    bind 127.0.0.2 127.0.0.3
    tls lab.pem tls.key
    handle /realms/eco/protocol/openid-connect/userinfo {
        respond 404
    }
    handle /realms/eco/* {
        reverse_proxy 127.0.0.1:""" + port + """
    }
""" + routes + """
    handle {
        respond 404
    }
}
"""


def session_site(ops, port):
    site = (ops/"session-loopback.caddy").read_text()
    check(site.count("127.0.0.1:17610") == 1, "unexpected upstream")
    return site.replace("conta.abicruz.com.br", HOST).replace("127.0.0.1:17610", PRIVATE + ":" + port)


def probe(root, address, path=INFO, method="GET", host=HOST, bearer=None):
    context = ssl.create_default_context(cafile=str(root/"lab.pem"))
    conn = http.client.HTTPSConnection(HOST, context=context, timeout=5)
    headers = {"Host": host, "X-Forwarded-For": PRIVATE}
    if bearer:
        headers["Authorization"] = "Bearer " + bearer
    try:
        conn._create_connection = lambda *a, **kw: socket.create_connection((address,443),5)
        conn.request(method, path, headers=headers)
        res = conn.getresponse()
        return res.status, res.getheader("WWW-Authenticate", "").lower(), res.read(16384)
    finally:
        conn.close()


def edges(root):
    for address in EDGES:
        check(probe(root,address)[0] == 404, "userinfo exposed")
        check(probe(root,address,"/realms/eco/.well-known/openid-configuration")[0] == 200,
              "issuer unavailable")


def transition(root, edge, config, content, adding):
    def absent():
        try:
            with socket.create_connection((PRIVATE,443),1):
                return False
        except ConnectionRefusedError:
            return True

    edges(root)
    if adding:
        check(absent(), "loopback occupied")
    config.write_text(content)
    edge.send_signal(signal.SIGUSR1)
    deadline = time.monotonic()+10
    while absent() == adding:
        check(edge.poll() is None and time.monotonic()<deadline, "reload failed")
        time.sleep(.1)
    check(edge.poll() is None, "Caddy exited")
    edges(root)
    if adding:
        status, challenge, _ = probe(root,PRIVATE)
        check(status == 401 and challenge.startswith("bearer"), "challenge unavailable")
        for opts in [dict(method='POST'),dict(host='wrong.invalid'),dict(path=INFO+'?a=b'),
                     dict(path=INFO+'/'),dict(path='/admin/'),dict(path='/realms/master/'),
                     dict(path='/api/v1/whoami'),dict(path='/realms/eco/protocol/openid-connect/token')]:
            check(probe(root,PRIVATE,**opts)[0]==404,"expanded listener")
        print("PASS refused before reload, local 401 Bearer, restricted method, host and URI, both edges closed")
    else:
        print("PASS same Caddy process, loopback closed, both edges preserved")
