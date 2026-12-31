from __future__ import annotations
from .validation import *
_PHASE192_FACADE_FILE = __import__("pathlib").Path(__file__).resolve().parents[1] / "test_terun_ros2_inbound_acceptance.py"
__file__ = str(_PHASE192_FACADE_FILE)
del _PHASE192_FACADE_FILE
class _TerunRos2InboundAcceptanceTestsRuntime:
    """Decomposed Phase192 implementation component."""
    def test_bounded_command_terminates_only_its_owned_process_after_timeout(self) -> None:
        """Timeout cleanup targets the launched CLI process and never a global ROS process list."""

        process = mock.Mock()
        process.pid = 321
        process.communicate.side_effect = [
            subprocess.TimeoutExpired(["ros2"], 0.1),
            ("timed out", None),
        ]
        process.returncode = -9
        with mock.patch.object(self.smoke.subprocess, "Popen", return_value=process):
            with mock.patch.object(self.smoke, "terminate_owned_process") as terminate:
                result = self.smoke.run_bounded_command(
                    ["ros2", "topic", "list"],
                    {},
                    timeout_seconds=0.1,
                    label="topic list",
                )

        self.assertTrue(result.timed_out)
        terminate.assert_called_once_with(process)
    def test_summary_sanitization_does_not_persist_zenoh_paths_or_secrets(self) -> None:
        """Machine topology details and credentials stay out of portable evidence JSON."""

        payload = self.smoke.sanitize_summary(
            {
                "token": "correlation-token",
                "zenohRouterPath": "C:/private/router?password=super-secret",
                "error": "password=super-secret",
                "messageResults": [],
            }
        )
        serialized = json.dumps(payload)

        self.assertIn("correlation-token", serialized)
        self.assertNotIn("super-secret", serialized)
        self.assertNotIn("zenohRouterPath", payload)


__all__ = [name for name in globals() if not name.startswith("__")]
