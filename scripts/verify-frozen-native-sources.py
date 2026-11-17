"""Verify immutable historical producer bytes and explicit current-source migrations."""
import hashlib
from pathlib import Path


def verify(root, binding, migrations):
    root = Path(root).resolve()
    if set(migrations) - set(binding['nativeSources']):
        raise ValueError('Unbound native-source migration')

    def digest(relative):
        path = (root / relative).resolve()
        if not path.is_relative_to(root):
            raise ValueError('Source archive must remain inside the repository')
        return hashlib.sha256(path.read_bytes()).hexdigest()

    for name, expected in binding['nativeSources'].items():
        current = digest(name)
        migration = migrations.get(name)
        if migration is None:
            if current != expected:
                raise ValueError('Unregistered native-source change: ' + name)
        elif (migration.get('frozenSourceSha256') != expected
              or migration.get('currentSourceSha256') != current
              or not migration.get('reason')
              or digest(migration['archivedSourcePath']) != expected):
            raise ValueError('Frozen or current native-source identity mismatch: ' + name)
        if migration is not None:
            for dependency, expected_dependency in migration.get('currentSourceDependencies', {}).items():
                if digest(dependency) != expected_dependency:
                    raise ValueError('Current native-source dependency identity mismatch: ' + dependency)
    return True

