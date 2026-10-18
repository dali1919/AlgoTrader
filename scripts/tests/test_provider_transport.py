"""Reference URLs with an existing query must retain their publisher identifiers."""
import io,sys,unittest
from pathlib import Path
from unittest.mock import patch
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from certification_providers import http_get

class ProviderTransportTests(unittest.TestCase):
    def test_query_parameters_are_appended_without_changing_existing_publisher_id(self):
        for endpoint,parameters,expected in [
            ('https://publisher.test/news?id=notice',{},'https://publisher.test/news?id=notice'),
            ('https://publisher.test/news?id=notice',{'format':'raw'},'https://publisher.test/news?id=notice&format=raw'),
            ('https://publisher.test/news',{'id':'notice'},'https://publisher.test/news?id=notice')]:
            response=io.BytesIO(b'facts');response.status=200
            with self.subTest(endpoint=endpoint,parameters=parameters),patch('urllib.request.urlopen',return_value=response) as opening:
                self.assertEqual(http_get(endpoint,parameters,{}),(200,b'facts'))
                self.assertEqual(opening.call_args.args[0].full_url,expected)
