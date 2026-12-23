#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Module: Scripts/smoke
# Purpose: Regression tests for shared Windows ROS2 smoke environment helpers.

from __future__ import annotations

import os
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock


SMOKE_ROS2_DIR = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(SMOKE_ROS2_DIR))

import _ros2_windows_env as ros2env  # noqa: E402


class Ros2WindowsEnvTests(unittest.TestCase):
    """Regression coverage for Windows ROS2 smoke environment helpers."""

    def test_build_ros_env_includes_ros2_opt_vendor_bin_paths(self) -> None:
        """ROS2 vendor DLL directories under opt must be visible to RMW DLL loading."""
        with tempfile.TemporaryDirectory() as temp:
            ros2_root = Path(temp) / "ros2_lyrical"
            vendor_bin = ros2_root / "opt" / "zenoh_cpp_vendor" / "bin"
            vendor_bin.mkdir(parents=True)
            (vendor_bin / "zenohc.dll").write_bytes(b"")

            env = ros2env.build_ros_env(
                ros2_root,
                rmw_implementation="rmw_zenoh_cpp",
                ros_distro="lyrical",
            )

        self.assertIn(str(vendor_bin), env["PATH"].split(os.pathsep))

    def test_infer_ros_distro_rejects_mismatched_workspace_identity(self) -> None:
        """A path label cannot override the authenticated pixi workspace identity."""
        with tempfile.TemporaryDirectory() as temp:
            ros2_root = Path(temp) / "ros2_jazzy"
            ros2_root.mkdir()
            (ros2_root / "pixi.toml").write_text(
                '[workspace]\nname = "pixi_ros2_humble"\n', encoding="utf-8"
            )
            with self.assertRaisesRegex(ValueError, "identity mismatch"):
                ros2env.infer_ros_distro(ros2_root)

    def test_build_ros_env_rejects_explicit_distro_mismatch(self) -> None:
        """Explicit distro labels must agree with the root path and marker."""
        with tempfile.TemporaryDirectory() as temp:
            ros2_root = Path(temp) / "ros2_jazzy"
            ros2_root.mkdir()
            (ros2_root / "pixi.toml").write_text(
                '[workspace]\nname = "pixi_ros2_jazzy"\n', encoding="utf-8"
            )
            with self.assertRaisesRegex(ValueError, "does not match"):
                ros2env.build_ros_env(ros2_root, ros_distro="humble")

    def test_build_ros_env_warns_when_inheriting_non_default_rmw(self) -> None:
        """Implicit inherited Zenoh/FastDDS choices should be visible in acceptance logs."""
        with tempfile.TemporaryDirectory() as temp:
            ros2_root = Path(temp) / "ros2_lyrical"
            with mock.patch.dict(os.environ, {"RMW_IMPLEMENTATION": "rmw_zenoh_cpp"}, clear=False):
                with mock.patch.object(ros2env, "log_event") as log_event:
                    env = ros2env.build_ros_env(ros2_root, ros_distro="lyrical")

        self.assertEqual("rmw_zenoh_cpp", env["RMW_IMPLEMENTATION"])
        log_event.assert_called_once()
        self.assertIn("rmw_zenoh_cpp", log_event.call_args.args[1])

    def test_build_ros_env_does_not_inherit_unrelated_secrets(self) -> None:
        """ROS smoke subprocesses should not receive cloud or CI tokens by default."""
        with tempfile.TemporaryDirectory() as temp:
            ros2_root = Path(temp) / "ros2_lyrical"
            with mock.patch.dict(
                os.environ,
                {
                    "FOXGLOVE_DEVICE_TOKEN": "device-token",
                    "GITHUB_TOKEN": "github-token",
                    "RMW_IMPLEMENTATION": "rmw_fastrtps_cpp",
                },
                clear=False,
            ):
                env = ros2env.build_ros_env(ros2_root, ros_distro="lyrical")

        self.assertNotIn("FOXGLOVE_DEVICE_TOKEN", env)
        self.assertNotIn("GITHUB_TOKEN", env)
        self.assertEqual("rmw_fastrtps_cpp", env["RMW_IMPLEMENTATION"])

    def test_ros2_opt_bin_paths_are_cached_per_root(self) -> None:
        """Repeated env/RViz setup should not rescan the same ROS2 opt tree."""
        with tempfile.TemporaryDirectory() as temp:
            ros2_root = Path(temp) / "ros2_lyrical"
            vendor_bin = ros2_root / "opt" / "zenoh_cpp_vendor" / "bin"
            vendor_bin.mkdir(parents=True)

            first = ros2env.ros2_opt_bin_paths(ros2_root)
            second = ros2env.ros2_opt_bin_paths(ros2_root)
            first.clear()
            third = ros2env.ros2_opt_bin_paths(ros2_root)

        self.assertEqual([vendor_bin], second)
        self.assertEqual([vendor_bin], third)

    def test_launch_rviz_includes_ros2_opt_vendor_bin_paths(self) -> None:
        """RViz2 must see opt vendor DLL directories such as zenoh_cpp_vendor/bin."""
        with tempfile.TemporaryDirectory() as temp:
            ros2_root = Path(temp) / "ros2_lyrical"
            vendor_bin = ros2_root / "opt" / "zenoh_cpp_vendor" / "bin"
            vendor_bin.mkdir(parents=True)
            (vendor_bin / "zenohc.dll").write_bytes(b"")
            rviz_exe = ros2_root / "bin" / "rviz2.exe"
            rviz_exe.parent.mkdir(parents=True)
            rviz_exe.write_bytes(b"")
            config = Path(temp) / "view.rviz"
            config.write_text("Visualization Manager: {}\n", encoding="utf-8")
            captured_env: dict[str, str] = {}

            class FakeProcess:
                """Tiny process double returned by the patched RViz launcher."""

                pid = 1234

                def poll(self):
                    """Report that the fake RViz process is still running."""
                    return None

            def capture_popen(_command, **kwargs):
                """Capture the environment passed to the patched process launcher."""
                captured_env.update(kwargs["env"])
                return FakeProcess()

            with mock.patch.object(ros2env.subprocess, "Popen", side_effect=capture_popen):
                ros2env.launch_rviz(
                    ros2_root,
                    config,
                    {},
                    "test",
                    startup_check_seconds=0.0,
                    window_wait_seconds=0.0,
                )

        self.assertIn(str(vendor_bin), captured_env["PATH"].split(os.pathsep))

    def test_visible_windows_for_pid_is_callable_without_private_import_leakage(self) -> None:
        """The RViz window probe must resolve its foundation dependencies explicitly."""
        self.assertIsInstance(ros2env.visible_windows_for_pid(1234), list)

    def test_visible_windows_for_pid_filters_fake_win32_windows(self) -> None:
        """The Win32 callback must filter visibility, PID, and window titles."""
        import ctypes
        import importlib
        from ctypes import wintypes

        foundation = importlib.import_module("_ros2_windows_env.foundation")

        class FakeUser32:
            """Small user32 double that exposes three window cases."""

            def IsWindowVisible(self, hwnd):
                """Return visibility for one hidden and two visible handles."""
                return hwnd != 1

            def GetWindowThreadProcessId(self, hwnd, process_id):
                """Assign the target PID only to the RViz handle."""
                process_id._obj.value = 1234 if hwnd == 2 else 9876

            def GetWindowTextLengthW(self, hwnd):
                """Return the fake title length."""
                return len("RViz2" if hwnd == 2 else "Other")

            def GetWindowTextW(self, hwnd, buffer, _length):
                """Write the fake title into the ctypes buffer."""
                buffer.value = "RViz2" if hwnd == 2 else "Other"

            def EnumWindows(self, callback, _lparam):
                """Visit hidden, target, and unrelated windows."""
                for hwnd in (1, 2, 3):
                    callback(hwnd, 0)

        with mock.patch.object(foundation, "_USER32", FakeUser32()):
            with mock.patch.object(foundation, "_ENUM_WINDOWS_PROC_TYPE", lambda callback: callback):
                with mock.patch.object(foundation, "ctypes", ctypes):
                    with mock.patch.object(foundation, "wintypes", wintypes):
                        self.assertEqual(["RViz2"], ros2env.visible_windows_for_pid(1234))

    def test_launch_rviz_checks_visible_window_when_wait_requested(self) -> None:
        """A positive window wait must exercise the visible-window probe."""
        rviz_module = sys.modules[ros2env.launch_rviz.__module__]
        with tempfile.TemporaryDirectory() as temp:
            ros2_root = Path(temp) / "ros2_lyrical"
            rviz_exe = ros2_root / "bin" / "rviz2.exe"
            rviz_exe.parent.mkdir(parents=True)
            rviz_exe.write_bytes(b"")
            config = Path(temp) / "view.rviz"
            config.write_text("Visualization Manager: {}\n", encoding="utf-8")

            class FakeProcess:
                """Minimal live process double for the window wait path."""

                pid = 1234

                def poll(self):
                    """Keep the fake RViz process alive while the window is found."""
                    return None

            fake_process = FakeProcess()
            with mock.patch.object(ros2env.subprocess, "Popen", return_value=fake_process):
                with mock.patch.object(rviz_module, "visible_windows_for_pid", return_value=["RViz2"]) as visible:
                    process = ros2env.launch_rviz(
                        ros2_root,
                        config,
                        {},
                        "test",
                        startup_check_seconds=0.0,
                        window_wait_seconds=0.1,
                    )

        self.assertIs(process, fake_process)
        visible.assert_called_once_with(1234)

    def test_launch_rviz_stops_waiting_for_the_window_when_asked_to(self) -> None:
        """A user who stops the start must not wait until RViz2 shows its window."""
        rviz_module = sys.modules[ros2env.launch_rviz.__module__]
        with tempfile.TemporaryDirectory() as temp:
            ros2_root = Path(temp) / "ros2_jazzy"
            rviz_exe = ros2_root / "bin" / "rviz2.exe"
            rviz_exe.parent.mkdir(parents=True)
            rviz_exe.write_bytes(b"")
            config = Path(temp) / "view.rviz"
            config.write_text("Visualization Manager: {}\n", encoding="utf-8")
            process = mock.Mock(pid=1234, **{"poll.return_value": None})
            with mock.patch.object(ros2env.subprocess, "Popen", return_value=process):
                with mock.patch.object(rviz_module, "visible_windows_for_pid", return_value=[]) as visible:
                    started = ros2env.launch_rviz(
                        ros2_root,
                        config,
                        {},
                        "test",
                        startup_check_seconds=0.0,
                        window_wait_seconds=5.0,
                        should_stop=lambda: visible.call_count == 2,
                    )
        self.assertIs(started, process)
        self.assertEqual(visible.call_count, 2)

    def test_launch_rviz_closes_parent_stdout_log_after_spawn(self) -> None:
        """The child owns redirection without leaking the parent's Python handle."""
        with tempfile.TemporaryDirectory() as temp:
            ros2_root = Path(temp) / "ros2_lyrical"
            rviz_exe = ros2_root / "bin" / "rviz2.exe"
            rviz_exe.parent.mkdir(parents=True)
            rviz_exe.write_bytes(b"")
            config = Path(temp) / "view.rviz"
            config.write_text("Visualization Manager: {}\n", encoding="utf-8")
            stdout_log = Path(temp) / "logs" / "rviz.log"

            class FakeProcess:
                """Tiny process double returned by the patched RViz launcher."""

                pid = 1234

                def poll(self):
                    """Report that the fake RViz process is still running."""
                    return None

            fake_process = FakeProcess()
            captured_stdout = None

            def capture_popen(_command, **kwargs):
                """Capture the owned stdout handle and return the process double."""
                nonlocal captured_stdout
                captured_stdout = kwargs["stdout"]
                return fake_process

            with mock.patch.object(ros2env.subprocess, "Popen", side_effect=capture_popen):
                process = ros2env.launch_rviz(
                    ros2_root,
                    config,
                    {},
                    "test",
                    startup_check_seconds=0.0,
                    window_wait_seconds=0.0,
                    stdout_log_path=stdout_log,
                )

            self.assertIs(process, fake_process)
            self.assertIsNotNone(captured_stdout)
            self.assertTrue(captured_stdout.closed)
            self.assertFalse(hasattr(process, "_unity2foxglove_stdout_log"))

    def test_launch_rviz_closes_stdout_log_when_spawn_fails(self) -> None:
        """A failed Popen must not retain the pre-opened RViz diagnostic file."""
        with tempfile.TemporaryDirectory() as temp:
            ros2_root = Path(temp) / "ros2_lyrical"
            rviz_exe = ros2_root / "bin" / "rviz2.exe"
            rviz_exe.parent.mkdir(parents=True)
            rviz_exe.write_bytes(b"")
            config = Path(temp) / "view.rviz"
            config.write_text("Visualization Manager: {}\n", encoding="utf-8")
            stdout_log = Path(temp) / "logs" / "rviz.log"
            captured_stdout = None

            def fail_popen(_command, **kwargs):
                """Capture the stdout handle before simulating spawn failure."""
                nonlocal captured_stdout
                captured_stdout = kwargs["stdout"]
                raise OSError("spawn failed")

            with mock.patch.object(ros2env.subprocess, "Popen", side_effect=fail_popen):
                with self.assertRaises(OSError):
                    ros2env.launch_rviz(
                        ros2_root,
                        config,
                        {},
                        "test",
                        startup_check_seconds=0.0,
                        window_wait_seconds=0.0,
                        stdout_log_path=stdout_log,
                    )

            self.assertIsNotNone(captured_stdout)
            self.assertTrue(captured_stdout.closed)

    def test_launch_rviz_passes_extra_arguments_after_the_config(self) -> None:
        """Callers can give RViz2 ROS arguments such as simulated time."""
        with tempfile.TemporaryDirectory() as temp:
            ros2_root = Path(temp) / "ros2_jazzy"
            rviz_exe = ros2_root / "bin" / "rviz2.exe"
            rviz_exe.parent.mkdir(parents=True)
            rviz_exe.write_bytes(b"")
            config = Path(temp) / "view.rviz"
            config.write_text("Visualization Manager: {}\n", encoding="utf-8")
            extra = ("--ros-args", "-p", "use_sim_time:=true")
            with mock.patch.object(ros2env.subprocess, "Popen") as popen:
                ros2env.launch_rviz(
                    ros2_root, config, {}, "test", startup_check_seconds=0.0, extra_args=extra
                )

            self.assertEqual([str(rviz_exe), "-d", str(config), *extra], popen.call_args.args[0])

    def test_launch_rviz_registers_process_before_startup_checks(self) -> None:
        """A startup-check failure must leave RViz available to cleanup."""
        class FakeProcess:
            """Process that exits during the startup check."""

            pid = 9876

            def poll(self):
                """Report the simulated early exit."""
                return 1

        with tempfile.TemporaryDirectory() as temp:
            ros2_root = Path(temp) / "ros2_lyrical"
            rviz_exe = ros2_root / "bin" / "rviz2.exe"
            rviz_exe.parent.mkdir(parents=True)
            rviz_exe.write_bytes(b"")
            config = Path(temp) / "view.rviz"
            config.write_text("Visualization Manager: {}\n", encoding="utf-8")
            owned = []
            with mock.patch.object(ros2env.subprocess, "Popen", return_value=FakeProcess()):
                with self.assertRaisesRegex(RuntimeError, "exited immediately"):
                    ros2env.launch_rviz(
                        ros2_root,
                        config,
                        {},
                        "test",
                        startup_check_seconds=0.1,
                        owned_processes=owned,
                    )

            self.assertEqual(1, len(owned))
            self.assertEqual(9876, owned[0].pid)

    def test_cleanup_owned_processes_on_error_terminates_started_helpers(self) -> None:
        """Late launcher failures must not orphan helpers started earlier."""

        class FakeProcess:
            """Track bounded termination of one owned child."""

            pid = 4321

            def __init__(self):
                """Initialize owned-process lifecycle tracking."""
                self.running = True
                self.terminated = False

            def poll(self):
                """Report whether the owned process is still running."""
                return None if self.running else 0

            def terminate(self):
                """Record graceful termination of the owned process."""
                self.terminated = True
                self.running = False

            def wait(self, timeout):
                """Return the successful bounded wait result."""
                return 0

            def kill(self):
                """Mark the owned process stopped after forced termination."""
                self.running = False

        process = FakeProcess()
        with mock.patch.object(ros2env.os, "name", "posix"):
            with self.assertRaisesRegex(RuntimeError, "late launch failure"):
                with ros2env.cleanup_owned_processes_on_error([process]):
                    raise RuntimeError("late launch failure")

        self.assertTrue(process.terminated)

    def test_terminate_owned_process_reports_resistant_process(self) -> None:
        """Cleanup must not report success while an owned process remains live."""
        class Resistant:
            """Process double that ignores every termination request."""
            pid = 9876
            def poll(self):
                """Remain live."""
                return None
            def terminate(self):
                """Ignore graceful termination."""
                return None
            def kill(self):
                """Ignore forced termination."""
                return None
            def wait(self, timeout):
                """Never complete a bounded wait."""
                raise subprocess.TimeoutExpired("resistant", timeout)

        with mock.patch.object(ros2env.os, "name", "posix"):
            with self.assertRaisesRegex(RuntimeError, "remains live|did not exit"):
                ros2env.terminate_owned_process(Resistant(), timeout_seconds=0.01)


if __name__ == "__main__":
    unittest.main()
