import hashlib
import importlib.util
from pathlib import Path
import tempfile
import unittest

SPEC = importlib.util.spec_from_file_location('frozen_source', Path(__file__).parents[1] / 'verify-frozen-native-sources.py')
V = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(V)


class FrozenNativeSourceTests(unittest.TestCase):
    def fixture(self, root):
        (root / 'current.cs').write_bytes(b'new producer\n')
        (root / 'old.cs.txt').write_bytes(b'old producer\n')
        old = hashlib.sha256(b'old producer\n').hexdigest()
        current = hashlib.sha256(b'new producer\n').hexdigest()
        return {'nativeSources': {'current.cs': old}}, {'current.cs': {
            'frozenSourceSha256': old, 'currentSourceSha256': current,
            'archivedSourcePath': 'old.cs.txt', 'reason': 'Representation-only migration'}}

    def test_unchanged_sources_are_verified_without_migrations(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            (root / 'same.cs').write_bytes(b'same')
            self.assertTrue(V.verify(root, {'nativeSources': {'same.cs': hashlib.sha256(b'same').hexdigest()}}, {}))

    def test_explicit_migration_verifies_both_versions(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            binding, migrations = self.fixture(root)
            self.assertTrue(V.verify(root, binding, migrations))

    def test_unregistered_current_change_is_rejected(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            binding, migrations = self.fixture(root)
            with self.assertRaises(ValueError):
                V.verify(root, binding, {})
            (root / 'current.cs').write_bytes(b'unreviewed change')
            with self.assertRaises(ValueError):
                V.verify(root, binding, migrations)

    def test_corrupted_archive_is_rejected(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            binding, migrations = self.fixture(root)
            (root / 'old.cs.txt').write_bytes(b'altered frozen producer')
            with self.assertRaises(ValueError):
                V.verify(root, binding, migrations)

    def test_migration_cannot_rewrite_frozen_identity(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            binding, migrations = self.fixture(root)
            migrations['current.cs']['frozenSourceSha256'] = '0' * 64
            with self.assertRaises(ValueError):
                V.verify(root, binding, migrations)

    def test_unbound_migration_or_external_archive_is_rejected(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            binding, migrations = self.fixture(root)
            with self.assertRaises(ValueError):
                V.verify(root, binding, {**migrations, 'extra.cs': migrations['current.cs']})
            migrations['current.cs']['archivedSourcePath'] = '../outside.cs'
            with self.assertRaises(ValueError):
                V.verify(root, binding, migrations)
