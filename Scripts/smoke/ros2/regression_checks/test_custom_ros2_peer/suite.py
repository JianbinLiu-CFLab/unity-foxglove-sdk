from __future__ import annotations
from .cleanup import *
_PHASE192_FACADE_FILE = __import__("pathlib").Path(__file__).resolve().parents[1] / "test_custom_ros2_peer.py"
__file__ = str(_PHASE192_FACADE_FILE)
del _PHASE192_FACADE_FILE
class CustomRos2PeerTests(_CustomRos2PeerTestsSupport, _CustomRos2PeerTestsFixtures, _CustomRos2PeerTestsValidation, _CustomRos2PeerTestsRuntime, _CustomRos2PeerTestsCleanup, unittest.TestCase):
    """Verify peer setup cannot turn a partial observation into a PASS."""
    pass


__all__ = [name for name in globals() if not name.startswith("__")]
