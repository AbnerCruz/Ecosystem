import base64
import json
import subprocess
import tempfile
import time
import unittest
from pathlib import Path
from unittest.mock import patch
import transport


class Transport(unittest.TestCase):
    def test_exact_pair(self):
        with tempfile.TemporaryDirectory() as tmp:
            der = subprocess.run(["openssl", "req", "-newkey", "rsa:3072", "-nodes", "-x509",
                                  "-days", "2", "-subj", "/CN=Numa-transfer", "-keyout",
                                  Path(tmp)/"test", "-outform", "DER"], check=True, capture_output=True).stdout
        doc = dict(transfer_certificate=base64.b64encode(der).decode(), return_cert_sha256="a"*64)
        raw = json.dumps(doc).encode()
        deadline = int(time.time())+600
        self.assertEqual(transport.fields(raw, deadline), doc)
        for bad, end in [(raw, 0), (raw, deadline+864000), (raw[:-1]+b',"extra":true}', deadline),
                         (raw[:-1]+b',"return_cert_sha256":"fake"}', deadline),
                         (json.dumps(dict(doc, return_cert_sha256="A"*64)).encode(), deadline),
                         (b"x"*6145, deadline)]:
            with self.assertRaises(ValueError):
                transport.fields(bad, end)

    def test_no_redirect_or_retry(self):
        with patch.object(transport.http.client, "HTTPSConnection") as ctor:
            conn = ctor.return_value
            conn.getresponse.return_value.__enter__.return_value.status = 302
            with self.assertRaises(ValueError):
                transport.fetch(0)
            self.assertEqual(ctor.call_args.args, ("conta.abicruz.com.br", 443))
            conn.request.assert_called_once_with("GET", "/numa/entrada.json", headers={"Accept-Encoding":"identity"})
            conn.close.assert_called_once()
