from pathlib import Path
import unittest
ROOT = Path(__file__).resolve().parents[4]
SRC = ROOT / 'Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.TerunTransportProviders.cs'

class H01SelectionErrorTests(unittest.TestCase):
    """R4.1 regression contract."""

    def test_invalid_publish_reports_publish_configuration(self):
        """R4.1 regression contract."""
        t = SRC.read_text(encoding='utf-8')
        self.assertIn('var configuredText = _enableTerunInbound', t)
        self.assertIn('(_terunPublishTransportIds ?? Array.Empty<string>())', t)
if __name__ == '__main__':
    unittest.main()
