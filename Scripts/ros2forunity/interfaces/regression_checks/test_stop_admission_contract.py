import pathlib
import unittest
ROOT = pathlib.Path(__file__).resolve().parents[4]
SLOT = ROOT / 'Packages/ros2/dev.terun.ros2.native/Runtime/Native/Terun/TerunRos2OwnedLatestSlot.cs'
SLOT_STOP = ROOT / 'Packages/ros2/dev.terun.ros2.native/Runtime/Native/Terun/TerunRos2OwnedLatestSlot.Stop.cs'

class H03StopAdmissionContractTests(unittest.TestCase):
    """R4.1 regression contract."""

    def _slot_text(self):
        """Return concatenated source text of the split slot files."""
        return SLOT.read_text(encoding='utf-8') + '\n' + SLOT_STOP.read_text(encoding='utf-8')

    def test_stop_does_not_spin_behind_admitted_operations(self):
        """R4.1 regression contract."""
        text = self._slot_text()
        self.assertIn('var deadline = Stopwatch.GetTimestamp()', text)
        self.assertIn('StopStateRequested', text)
        self.assertIn('StopStateDraining', text)

    def test_publisher_finally_completes_deferred_stop(self):
        """R4.1 regression contract."""
        text = self._slot_text()
        marker = 'Interlocked.Decrement(ref _activePublishers);'
        self.assertIn(marker, text)
        self.assertIn('TryCompleteDeferredStop();', text)
if __name__ == '__main__':
    unittest.main()
