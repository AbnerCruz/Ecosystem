import io
from unittest import TestCase
from unittest.mock import patch
import external_read as external
import publish as p


class ReadTest(TestCase):
    def test_fixed_origin_with_binary_body(self):
        out = io.BytesIO()
        with patch.object(p, 'https_get', return_value=(200, b'\0\xff')) as get:
            external.query('/Abihub.apk', '2', out)
        get.assert_called_once_with('abicruz.com.br', '/Abihub.apk', 2)
        self.assertEqual(b'200\n\0\xff', out.getvalue())

    def test_cannot_select_origin_or_unbounded_read(self):
        with patch.object(p, 'https_get') as get:
            for path, limit in [('https://example.org', '2'), ('//abicruz.com.br', '1'),
                                ('/Abihub.apk', '01'), ('/', '-1'), ('/', '9999999999'),
                                ('/', '0'), ('/', '1\n')]:
                with self.subTest(path=path, limit=limit), self.assertRaises(p.Refused):
                    external.query(path, limit, io.BytesIO())
            get.assert_not_called()

    def test_no_redirects_or_partial_reads(self):
        for result in [(302, b''), (200, b'a'), (200, b'abc'), (410, b'')]:
            out = io.BytesIO()
            with patch.object(p, 'https_get', return_value=result), self.assertRaises(p.Refused):
                external.query('/Abihub.apk', '2', out)
            self.assertFalse(out.getvalue())

    def test_withdrawal(self):
        out = io.BytesIO()
        with patch.object(p, 'https_get', return_value=(404, b'')):
            external.query('/Abihub.apk', '0', out)
        self.assertEqual(b'404\n', out.getvalue())
