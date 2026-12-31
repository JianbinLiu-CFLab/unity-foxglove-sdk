from __future__ import annotations
from .cleanup import *
_PHASE192_FACADE_FILE = __import__("pathlib").Path(__file__).resolve().parents[1] / "test_foxglove_cli_install.py"
__file__ = str(_PHASE192_FACADE_FILE)
del _PHASE192_FACADE_FILE
class Phase184FoxgloveCliInstallTests(_Phase184FoxgloveCliInstallTests_support, _Phase184FoxgloveCliInstallTests_fixtures, _Phase184FoxgloveCliInstallTests_validation, _Phase184FoxgloveCliInstallTests_runtime, _Phase184FoxgloveCliInstallTests_cleanup, unittest.TestCase):
    """Exercise the phase184 foxglove CLI install tests behavior."""
    pass


__all__ = [name for name in globals() if not name.startswith("__")]
