import pathlib
import unittest
ROOT = pathlib.Path(__file__).resolve().parents[4]
SLOT = ROOT / 'Packages/ros2/dev.terun.ros2.native/Runtime/Native/Terun/TerunRos2OwnedLatestSlot.cs'
SLOT_STOP = ROOT / 'Packages/ros2/dev.terun.ros2.native/Runtime/Native/Terun/TerunRos2OwnedLatestSlot.Stop.cs'

class H03FatalBoundaryContractTests(unittest.TestCase):
    """R4.1 regression contract."""

    def _slot_text(self):
        """Return concatenated source text of the split slot files."""
        return SLOT.read_text(encoding='utf-8') + '\n' + SLOT_STOP.read_text(encoding='utf-8')

    def test_cleanup_helpers_rethrow_fatal_runtime_failures(self):
        """R4.1 regression contract."""
        text = self._slot_text()
        self.assertIn('if (!TerunRos2NativeExceptionPolicy.IsRecoverable(exception))', text)
        self.assertGreaterEqual(text.count('ExceptionDispatchInfo.Capture(exception).Throw();'), 2)

    def test_policy_keeps_recoverable_cleanup_best_effort(self):
        """R4.1 regression contract."""
        text = self._slot_text()
        self.assertIn('only recoverable cleanup faults stay best-effort', text)
        self.assertIn('by a best-effort ownership clear', text)
if __name__ == '__main__':
    unittest.main()
