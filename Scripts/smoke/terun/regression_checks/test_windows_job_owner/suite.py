from __future__ import annotations
from .validation import *
_PHASE192_FACADE_FILE = __import__("pathlib").Path(__file__).resolve().parents[1] / "test_windows_job_owner.py"
__file__ = str(_PHASE192_FACADE_FILE)
del _PHASE192_FACADE_FILE
class WindowsJobOwnerPureTests(_WindowsJobOwnerPureTests_support, _WindowsJobOwnerPureTests_fixtures, _WindowsJobOwnerPureTests_validation, unittest.TestCase):
    """Exercise the windows job owner pure tests behavior."""
    pass


__all__ = [name for name in globals() if not name.startswith("__")]
