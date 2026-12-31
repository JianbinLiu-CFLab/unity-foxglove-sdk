from __future__ import annotations
from .runtime import *
_PHASE192_FACADE_FILE = __import__("pathlib").Path(__file__).resolve().parents[1] / "test_foxglove_desktop_live_protocol.py"
__file__ = str(_PHASE192_FACADE_FILE)
del _PHASE192_FACADE_FILE
class Phase184FoxgloveDesktopLiveProtocolTests(_Phase184FoxgloveDesktopLiveProtocolTests_support, _Phase184FoxgloveDesktopLiveProtocolTests_fixtures, _Phase184FoxgloveDesktopLiveProtocolTests_validation, _Phase184FoxgloveDesktopLiveProtocolTests_runtime, unittest.TestCase):
    """Exercise the phase184 foxglove desktop live protocol tests behavior."""
    pass


__all__ = [name for name in globals() if not name.startswith("__")]
