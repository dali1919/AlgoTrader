"""Windows checkout must preserve the exact bytes bound to certification proofs."""
from pathlib import Path
import subprocess
import tempfile
import unittest


class WindowsEvidenceCheckoutTests(unittest.TestCase):
    def test_windows_crlf_default_cannot_rewrite_hash_bound_sources(self):
        workflow = (Path(__file__).resolve().parents[2] / '.github/workflows/data-certification-windows.yml').read_text()
        commands = [line.strip() for line in workflow.splitlines() if 'git config --global core.' in line]
        self.assertTrue(commands)
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            def git(*args):
                return subprocess.run(['git', '-C', str(root), *args], check=True, capture_output=True)
            git('init')
            git('config', 'core.autocrlf', 'false')
            git('config', 'core.eol', 'crlf')
            (root / '.gitattributes').write_bytes(b'* text=auto\n')
            original = b'public class BoundSource\n{\n}\n'
            source = root / 'BoundSource.cs'
            source.write_bytes(original)
            git('add', '.')
            for command in commands:
                arguments = command[command.index('git config --global ') + len('git config --global '):].split()
                git('config', '--local', *arguments)
            source.unlink()
            git('checkout-index', '--force', '--all')
            self.assertEqual(source.read_bytes(), original)


if __name__ == '__main__':
    unittest.main()
