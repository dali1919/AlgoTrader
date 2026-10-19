import copy
import json
from pathlib import Path
import runpy
import tempfile
import unittest

MODULE = runpy.run_path(str(Path(__file__).resolve().parents[1] / 'qualify-lot5.py'))
ROOT = Path(__file__).resolve().parents[2]


class Lot5IssuanceTests(unittest.TestCase):
    def test_source_capture_includes_contract_production_tests_workflows_and_actual_frozen_corpus(self):
        captured = MODULE['capture_sources'](ROOT)

        for path in ('docs/certification/LOT5_SCOPE.json', 'src/AlgoTrader.Domain/ResearchWalkForward.cs',
                     'tests/Unit/AlgoTrader.UnitTests/ResearchDatasetArchiveTests.cs', '.github/workflows/ci.yml',
                     'docs/certification/evidence/lot2/scoped-reference-deployment/corpus/retained-corpus.json.gz'):
            self.assertEqual(captured[path], MODULE['sha'](ROOT / path))

    def test_changed_source_is_rejected_before_any_certificate_can_be_reused(self):
        before = MODULE['capture_sources'](ROOT)
        before['src/AlgoTrader.Domain/ResearchWalkForward.cs'] = '0' * 64

        with self.assertRaisesRegex(ValueError, 'Source changed'):
            MODULE['qualify'](ROOT, before, [], Path('missing'), Path('missing'))

    def test_no_fresh_test_receipts_cannot_issue(self):
        with self.assertRaisesRegex(ValueError, 'Fresh execution receipts'):
            MODULE['qualify'](ROOT, MODULE['capture_sources'](ROOT), [], Path('missing'), Path('missing'))

    def test_changed_compressed_corpus_cannot_reach_financial_comparison(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            folder = root / 'docs/certification/evidence/lot2/scoped-reference-deployment/corpus'
            folder.mkdir(parents=True)
            (folder / 'retained-corpus.json.gz').write_bytes(b'changed')
            (folder / 'manifest.json').write_text(json.dumps({'CompressedSha256': '0' * 64}))

            with self.assertRaisesRegex(ValueError, 'compressed capture changed'):
                MODULE['verify_frozen_market'](root, Path('missing'), {})
