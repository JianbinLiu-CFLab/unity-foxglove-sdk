from __future__ import annotations
from .runtime import *
_PHASE192_FACADE_FILE = __import__("pathlib").Path(__file__).resolve().parents[1] / "test_custom_ros2_peer.py"
__file__ = str(_PHASE192_FACADE_FILE)
del _PHASE192_FACADE_FILE
class _CustomRos2PeerTestsCleanup:
    """Decomposed Phase192 implementation component."""
    def test_worker_main_writes_a_bounded_result_for_an_unhandled_runtime_setup_error(self):
        """Verify Phase181 behavior: worker main writes a bounded result for an unhandled runtime setup error."""
        peer = load_peer_module()
        with temporary_directory("peer-") as temporary:
            result_path = pathlib.Path(temporary) / "worker-result.json"
            args = SimpleNamespace(worker_result_json=result_path)
            original = peer.run_typed_worker
            try:
                def fail_runtime(_):
                    """Implement the Phase181 fail runtime step."""
                    raise RuntimeError("unbounded native setup detail")

                peer.run_typed_worker = fail_runtime
                with contextlib.redirect_stderr(io.StringIO()):
                    self.assertEqual(1, peer.worker_main(args))
            finally:
                peer.run_typed_worker = original

            result = json.loads(result_path.read_text(encoding="utf-8"))
            self.assertEqual("FAIL_PEER_RUNTIME", result["verdict"])
            self.assertEqual("redacted", result["error"])


__all__ = [name for name in globals() if not name.startswith("__")]
