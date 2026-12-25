import unittest

from scripts.discovery import response


class DiscoveryTest(unittest.TestCase):
    def test_validate_request(self):
        token = b"0123456789abcdef" * 2
        query = b"HTS-FIND/1 " + token
        self.assertEqual(response(query, 8100), b"HTS-HOST/1 " + token + b" 8100")
        for malformed in (b"", query[:-1], query + b"x", query.replace(b"/1", b"/2")):
            self.assertIsNone(response(malformed, 8100))
        self.assertIsNone(response(query, 65536))
