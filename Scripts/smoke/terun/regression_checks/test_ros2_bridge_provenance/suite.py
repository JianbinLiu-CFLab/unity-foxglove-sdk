from __future__ import annotations
from .cleanup import *
_PHASE192_FACADE_FILE = __import__("pathlib").Path(__file__).resolve().parents[1] / "test_ros2_bridge_provenance.py"
__file__ = str(_PHASE192_FACADE_FILE)
del _PHASE192_FACADE_FILE
class Phase186ProvenanceTests(_Phase186ProvenanceTests_support, _Phase186ProvenanceTests_fixtures, _Phase186ProvenanceTests_validation, _Phase186ProvenanceTests_runtime, _Phase186ProvenanceTests_cleanup, unittest.TestCase):
    """Lock fail-closed provenance and exact pre-move inventory behavior."""
    pass


__all__ = [name for name in globals() if not name.startswith("__")]
