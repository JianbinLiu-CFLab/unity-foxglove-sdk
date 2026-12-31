from __future__ import annotations
from .runtime import *
_PHASE192_FACADE_FILE = __import__("pathlib").Path(__file__).resolve().parents[1] / "test_foxglove_desktop_live_acceptance.py"
__file__ = str(_PHASE192_FACADE_FILE)
del _PHASE192_FACADE_FILE
class Phase184FoxgloveDesktopLiveAcceptanceTests(_Phase184FoxgloveDesktopLiveAcceptanceTests_support, _Phase184FoxgloveDesktopLiveAcceptanceTests_fixtures, _Phase184FoxgloveDesktopLiveAcceptanceTests_validation, _Phase184FoxgloveDesktopLiveAcceptanceTests_runtime, unittest.TestCase):
    """Lock the coordinator into the focused, owned Windows live route."""
    pass


__all__ = [name for name in globals() if not name.startswith("__")]
