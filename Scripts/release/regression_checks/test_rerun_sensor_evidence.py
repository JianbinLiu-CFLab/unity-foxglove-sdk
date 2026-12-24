# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Combined sensor recording and graphics test evidence."""

from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest import mock

from Scripts.release.rerun_integration import modes


class SensorEvidenceTests(unittest.TestCase):
    """The combined gate must run all seven scenarios and verify each recording."""

    def test_each_sensor_input_selects_combined_validation(self) -> None:
        """Treat single-file publisher and sampler changes as combined integration inputs."""
        from Scripts.release import ci_scope
        root = Path(__file__).resolve().parents[3]
        runtime = "Packages/dev.unity2foxglove.sdk/Runtime/"
        for path in (
            runtime + "Sensors/Imu/VirtualImu.cs", runtime + "Sensors/Lidar/VirtualLidarScanScheduler.cs",
            runtime + "Schemas/Proto/Publishers/FoxgloveCameraPublisher.Jpeg.cs",
            runtime + "Schemas/Proto/Publishers/CameraCaptureResources.cs",
            runtime + "Schemas/Proto/Publishers/FoxgloveSceneCubePublisher.cs",
            runtime + "Components/Publishing/FoxglovePublisherBase.cs",
            runtime + "Components/Publishing/FoxglovePublisherBase.Configuration.cs",
            runtime + "Schemas/PointCloud/PackedPointCloudDataBuilder.cs",
            runtime + "Schemas/PointCloud/PackedPointCloudFrame.cs",
            runtime + "Schemas/Imu/ImuNativeFrame.cs",
            runtime + "Schemas/Camera/SensorCameraInfoFrame.cs",
            "Packages/dev.unity2foxglove.rerun/Tests/PlayMode/RerunSensorPlayModeTests.cs",
            "Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2BridgeTransportProvider.cs",
            "Packages/dev.unity2foxglove.ros2bridge/package.json",
        ):
            with self.subTest(path=path), mock.patch.object(ci_scope, "_read_changed_entries", return_value=[("M", path)]):
                decision, _ = ci_scope.evaluate_scope(root, event="pull_request", base="base", head="head", lane="unity")
                self.assertTrue(decision.rerun_integration)
                self.assertEqual("none", decision.rerun_il2cpp)

    def test_combined_playmode_requires_graphics_scenarios_and_both_recordings(self) -> None:
        """Exercise the real result parser and capture discovery with an isolated Unity process substitute."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            cases = ["DualOutputSharesOneSensorCapture", "RerunOnlyCapturesWithoutSubscribers",
                     "PackedLidarSharesNativeReturns", "SourceDrivenPackedLidarNeedsNoNativeSubscriber",
                     "ReplaceOutputUsesScanEndWithoutNativeListener",
                     "ReplaceOutputSharesDeskewedFrameWithNativeListener", "UnselectedSensorsStayIdle"]

            def simulate(command, log, environment, timeout):
                """Generate Unity artifacts for one invocation."""
                self.assertNotIn("-nographics", command)
                self.assertEqual("PlayMode", command[command.index("-testPlatform") + 1])
                xml = Path(command[command.index("-testResults") + 1])
                xml.write_text(f'<test-run total="{len(cases)}" passed="{len(cases)}">'
                               + "".join(f'<test-case fullname="{name}" result="Passed"/>' for name in cases)
                               + "</test-run>", encoding="utf-8")
                capture = Path(environment["RERUN_SENSOR_CAPTURE_DIR"])
                for label in ("paired", "solo", "packed", "source", "replace", "shared", "idle"):
                    folder = capture / (label + "-test")
                    folder.mkdir()
                    if label != "idle":
                        (folder / "sensors.rrd").write_bytes(b"test")
                    if label == "paired":
                        (folder / "sensors.mcap").write_bytes(b"test")
                        if bridge:
                            (folder / "points.cdr").write_bytes(b"test")
                    if extra and label == "solo":
                        (folder / "unexpected.mcap").write_bytes(b"extra")
                return 0, ""

            with mock.patch.object(modes, "run_logged", side_effect=simulate), \
                    mock.patch.object(modes, "verify_sensor_rrds") as verify:
                extra = False
                bridge = True
                result = modes.run_sensor_playmode(Path("Unity"), root, {}, 90, root)
                self.assertEqual(7, result["sensor_tests"]["passed"])
                self.assertEqual(6, len(verify.call_args.args[0]))
                extra = True
                with self.assertRaises(RuntimeError):
                    modes.run_sensor_playmode(Path("Unity"), root, {}, 90, root)
                extra = False
                bridge = False
                with self.assertRaisesRegex(RuntimeError, "paired"):
                    modes.run_sensor_playmode(Path("Unity"), root, {}, 90, root)
                bridge = True
                cases.pop()
                with self.assertRaisesRegex(RuntimeError, "UnselectedSensorsStayIdle"):
                    modes.run_sensor_playmode(Path("Unity"), root, {}, 90, root)
                verify.assert_called_once()

    def test_bad_sensor_recording_fails_the_gate(self) -> None:
        """A failure in the second recording must not be hidden by the first success."""
        from Scripts.release.rerun_integration import checks
        results = [subprocess.CompletedProcess([], 0, "", ""),
                   subprocess.CompletedProcess([], 1, "", "bad footer")]
        with mock.patch.object(checks, "resolve_rerun_cli", return_value="rerun"), \
                mock.patch.object(checks, "_run_cli", side_effect=results):
            with self.assertRaisesRegex(RuntimeError, "bad footer"):
                checks.verify_sensor_rrds([Path("paired.rrd"), Path("solo.rrd")])
