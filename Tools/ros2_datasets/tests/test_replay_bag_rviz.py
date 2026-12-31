# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Tests for the playback command, the generated RViz2 view and error handling."""

from __future__ import annotations

import contextlib
import io
import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

TOOL_ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(TOOL_ROOT))

import replay_bag_rviz

METADATA = """\
rosbag2_bagfile_information:
  version: 9
  storage_identifier: mcap
  topics_with_message_count:
    - topic_metadata:
        name: /os/points
        type: sensor_msgs/msg/PointCloud2
        serialization_format: cdr
        offered_qos_profiles:
          - history: keep_last
            depth: 5
            reliability: best_effort
            durability: volatile
        type_description_hash: RIHS01_00
      message_count: 3
    - topic_metadata:
        name: /old/points
        type: sensor_msgs/msg/PointCloud2
        serialization_format: cdr
        offered_qos_profiles: "- history: 1\\n  depth: 5\\n  reliability: 2\\n  durability: 2"
      message_count: 3
    - message_count: 2
      topic_metadata:
        offered_qos_profiles: []
        name: /cam
        type: sensor_msgs/msg/Image
    - topic_metadata:
        name: /cam/compressed
        type: sensor_msgs/msg/CompressedImage
        offered_qos_profiles: ""
      message_count: 2
  custom_data:
    fixed_frame: os_sensor
"""


def displays(config: dict, kind: str) -> dict[str, str]:
    """Return {topic: reliability} of all displays of one kind."""
    return {
        item["Topic"]["Value"]: item["Topic"]["Reliability Policy"]
        for item in config["Visualization Manager"]["Displays"]
        if item["Class"] == f"rviz_default_plugins/{kind}"
    }


class RvizViewTests(unittest.TestCase):
    def test_every_cloud_and_raw_image_is_shown_with_a_matching_reliability(self):
        config = replay_bag_rviz.rviz_config(METADATA, "map")
        self.assertEqual(
            displays(config, "PointCloud2"), {"/os/points": "Best Effort", "/old/points": "Best Effort"}
        )
        self.assertEqual(displays(config, "Image"), {"/cam": "Reliable"})
        classes = [item["Class"] for item in config["Visualization Manager"]["Displays"]]
        self.assertIn("rviz_default_plugins/TF", classes)
        self.assertIn("rviz_default_plugins/Grid", classes)
        self.assertEqual(config["Visualization Manager"]["Global Options"]["Fixed Frame"], "map")

    def test_fixed_frame_comes_from_the_converted_bag(self):
        self.assertEqual(replay_bag_rviz.stored_fixed_frame(METADATA), "os_sensor")
        self.assertEqual(replay_bag_rviz.stored_fixed_frame(METADATA.replace("os_sensor", "'12'")), "12")
        self.assertEqual(replay_bag_rviz.stored_fixed_frame("  custom_data:\n"), "")


class PlaybackTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name).resolve()
        self.bag = self.root / "drive"
        self.bag.mkdir()
        self.ros2_root = self.root / "ros2_jazzy"
        self.metadata = self.bag / "metadata.yaml"
        self.metadata.write_text(METADATA, encoding="utf-8")

    def add_transform_topic(self) -> None:
        topic = "    - topic_metadata:\n        name: /tf\n        type: tf2_msgs/msg/TFMessage\n"
        text = METADATA.replace("  custom_data:\n", topic + "  custom_data:\n")
        self.metadata.write_text(text, encoding="utf-8")

    def install_ros2(self, distro: str, pixi: bool = True) -> None:
        self.ros2_root = self.root / f"ros2_{distro}" / "ros2-windows"
        python = replay_bag_rviz.pixi_python(self.ros2_root)
        (python.parent if pixi else self.ros2_root).mkdir(parents=True)
        if pixi:
            python.touch()
        (self.ros2_root / "pixi.toml").write_text(f'name = "pixi_ros2_{distro}"\n', encoding="utf-8")

    def run_tool(self, *args, exit_code: int = 0) -> int:
        """Run main with the ROS 2 processes replaced, and record how they are started."""
        env = replay_bag_rviz.ros2env
        self.events: list[tuple] = []
        self.stderr = io.StringIO()

        def start(command, env, **_kwargs):
            self.events.append(("ros2", command[2:], env))
            return mock.Mock(command=command[2:], **{"wait.return_value": exit_code})

        def stop(process):
            self.events.append(("stop", process.command, None))

        def rviz(ros2_root, config, env, *_args, extra_args=(), **_kwargs):
            self.rviz_args = list(extra_args)
            self.events.append(("rviz", json.loads(config.read_text(encoding="utf-8")), env))

        with (
            mock.patch.object(env, "validate_ros2_root", return_value=(Path("python"), Path("ros2"))),
            mock.patch.object(env, "build_ros_env", side_effect=lambda *a, **k: {"args": a, **k}),
            mock.patch.object(env, "launch_rviz", side_effect=rviz),
            mock.patch.object(env, "terminate_owned_process", side_effect=stop),
            mock.patch.object(replay_bag_rviz.subprocess, "Popen", side_effect=start),
            mock.patch.object(replay_bag_rviz, "VIEW_FOLDER", self.root / "views"),
            contextlib.redirect_stdout(io.StringIO()),
            contextlib.redirect_stderr(self.stderr),
        ):
            return replay_bag_rviz.main(
                ["--ros2-root", str(self.ros2_root), "--dataset-root", str(self.root), *args]
            )

    def test_playback_uses_defaults(self):
        self.assertEqual(self.run_tool("--bag", "drive"), 0)
        ((_, command, env),) = self.events
        self.assertEqual(command, ["bag", "play", str(self.bag), "--rate", "1.0"])
        self.assertEqual(env["ros_distro"], "jazzy")
        self.assertIsNone(env["fastdds_builtin_transports"])

    def test_the_release_comes_from_the_installation(self):
        self.metadata.write_text(METADATA.replace("version: 9", "version: 8"), encoding="utf-8")
        for distro in ("humble", "jazzy", "lyrical"):
            with self.subTest(distro):
                self.install_ros2(distro)
                self.assertEqual(self.run_tool("--bag", "drive"), 0)
                ((_, command, env),) = self.events
                self.assertEqual(env["ros_distro"], distro)
                # Only Lyrical has this option, and its progress bar makes a log unreadable.
                self.assertEqual("--progress-bar-update-rate" in command, distro == "lyrical")

    def test_humble_cannot_play_a_bag_of_a_newer_release(self):
        self.install_ros2("humble")
        self.assertEqual(self.run_tool("--bag", "drive"), 1)
        self.assertIn("Humble cannot read this bag", self.stderr.getvalue())
        self.assertEqual(self.events, [])

    def test_a_missing_installation_is_explained(self):
        for name, message in (("ros2_jazzy", "Invalid ROS2 root"), ("ros2", "Cannot infer ROS_DISTRO")):
            args = ["--bag", str(self.bag), "--ros2-root", str(self.root / name)]
            with self.subTest(name), contextlib.redirect_stderr(io.StringIO()) as stderr:
                self.assertEqual(replay_bag_rviz.main(args), 1)
                self.assertIn(message, stderr.getvalue())

    def test_an_installation_without_its_python_is_explained(self):
        self.install_ros2("jazzy", pixi=False)
        self.assertEqual(self.run_tool("--bag", "drive"), 1)
        self.assertIn("pixi install --manifest-path", self.stderr.getvalue())
        self.assertEqual(self.events, [])

    def test_playback_options_reach_ros2_and_its_environment(self):
        overrides = self.root / "qos.yaml"
        overrides.write_text("{}")
        self.run_tool(
            *("--bag", "drive", "--rate", "0.5", "--loop", "--delay-sec", "3", "--domain-id", "7"),
            *("--rmw", "rmw_fastrtps_cpp", "--fastdds-transports", "DEFAULT"),
            *("--qos-profile-overrides-path", str(overrides)),
        )
        ((_, command, env),) = self.events
        self.assertEqual(
            command[3:],
            ["--rate", "0.5", "--loop", "--delay", "3.0", "--qos-profile-overrides-path", str(overrides)],
        )
        self.assertEqual(
            (env["rmw_implementation"], env["domain_id"], env["fastdds_builtin_transports"]),
            ("rmw_fastrtps_cpp", "7", "DEFAULT"),
        )

    def test_info_only_does_not_play(self):
        self.assertEqual(self.run_tool("--bag", "drive", "--info-only", exit_code=3), 3)
        self.assertEqual([command for _, command, _ in self.events], [["bag", "info", str(self.bag)]])

    def test_rviz_starts_before_playback_in_the_same_environment(self):
        self.add_transform_topic()
        self.run_tool("--bag", "drive", "--rviz")
        rviz, play = self.events
        self.assertEqual((rviz[0], play[0]), ("rviz", "ros2"))
        self.assertEqual(rviz[1]["Visualization Manager"]["Global Options"]["Fixed Frame"], "os_sensor")
        self.assertIs(rviz[2], play[2])
        self.run_tool("--bag", "drive", "--rviz", "--fixed-frame", "map")
        self.assertEqual(self.events[0][1]["Visualization Manager"]["Global Options"]["Fixed Frame"], "map")

    def test_a_bag_without_transforms_gets_its_fixed_frame_while_it_plays(self):
        self.run_tool("--bag", "drive", "--rviz")
        rviz, frame, play, stop = self.events
        self.assertEqual((rviz[0], play[1][:2]), ("rviz", ["bag", "play"]))
        self.assertEqual(frame[1][:3], ["run", "tf2_ros", "static_transform_publisher"])
        # As the parent, the sensor frame can still be placed by a localization program.
        self.assertEqual(frame[1][3:5], ["--frame-id", "os_sensor"])
        self.assertIs(frame[2], play[2])
        self.assertEqual(stop[:2], ("stop", frame[1]))

    def test_looping_with_rviz_uses_bag_time_so_that_old_transforms_are_dropped(self):
        self.add_transform_topic()
        self.run_tool("--bag", "drive", "--rviz", "--loop")
        self.assertIn("--clock", self.events[-1][1])
        self.assertEqual(self.rviz_args, ["--ros-args", "-p", "use_sim_time:=true"])
        self.run_tool("--bag", "drive", "--rviz")
        self.assertNotIn("--clock", self.events[-1][1])
        self.assertEqual(self.rviz_args, [])

    def test_the_view_fits_any_publisher_when_qos_is_overridden(self):
        overrides = self.root / "qos.yaml"
        overrides.write_text("{}")
        self.run_tool("--bag", "drive", "--rviz", "--qos-profile-overrides-path", str(overrides))
        self.assertEqual(displays(self.events[0][1], "Image"), {"/cam": "Best Effort"})

    def test_no_transform_is_published_without_a_generated_view(self):
        view = self.root / "own.rviz"
        view.write_text("{}")
        self.run_tool("--bag", "drive", "--rviz", "--rviz-config", str(view))
        self.assertEqual([kind for kind, *_ in self.events], ["rviz", "ros2"])

    def test_runs_at_the_same_time_do_not_share_a_view(self):
        for frame in ("one", "two"):
            self.run_tool("--bag", "drive", "--rviz", "--fixed-frame", frame)
        views = [json.loads(file.read_text(encoding="utf-8")) for file in (self.root / "views").iterdir()]
        frames = [view["Visualization Manager"]["Global Options"]["Fixed Frame"] for view in views]
        self.assertCountEqual(frames, ["one", "two"])

    def test_problems_are_reported_before_anything_starts(self):
        self.assertEqual(self.run_tool("--bag", "missing"), 1)
        self.assertIn("missing", self.stderr.getvalue())
        self.metadata.write_text(METADATA.replace("    fixed_frame: os_sensor\n", ""), encoding="utf-8")
        self.assertEqual(self.run_tool("--bag", "drive", "--rviz"), 1)
        self.assertIn("--fixed-frame", self.stderr.getvalue())
        self.assertEqual(self.events, [])

    def play_in_window(self, player: list, rviz: list, stop_after: int | None = None, launch=None):
        """Run with should_stop. player and rviz are what poll() returns at each check."""
        processes = {"player": self.process(player), "rviz": self.process(rviz)}
        stopped = []

        def stop(process):
            name = next((name for name, item in processes.items() if item is process), "frame")
            stopped.append(name)
            process.poll.side_effect = lambda: 1

        checks = iter(range(100))
        env = replay_bag_rviz.ros2env
        frame = mock.Mock()
        with (
            mock.patch.object(env, "validate_ros2_root", return_value=(Path("python"), Path("ros2"))),
            mock.patch.object(env, "build_ros_env", return_value={}),
            mock.patch.object(env, "launch_rviz", return_value=processes["rviz"], side_effect=launch),
            mock.patch.object(env, "terminate_owned_process", side_effect=stop),
            mock.patch.object(env.foundation, "terminate_owned_process", side_effect=stop),
            mock.patch.object(
                replay_bag_rviz.subprocess, "Popen", side_effect=[frame, processes["player"]]
            ) as self.start,
            mock.patch.object(replay_bag_rviz, "VIEW_FOLDER", self.root / "views"),
            contextlib.redirect_stdout(io.StringIO()) as output,
        ):
            args = ["--bag", str(self.bag), "--ros2-root", str(self.ros2_root), "--rviz"]
            code = replay_bag_rviz.run(
                replay_bag_rviz.parse_args(args),
                lambda: stop_after is not None and next(checks) >= stop_after,
            )
        return code, stopped, output.getvalue()

    @staticmethod
    def process(states: list) -> mock.Mock:
        """Behave like a process whose state changes at each check and then stays the same."""
        remaining = list(states)

        def poll():
            return remaining.pop(0) if len(remaining) > 1 else remaining[0]

        def wait(timeout=None):
            state = poll()
            if state is None:
                raise subprocess.TimeoutExpired("ros2", timeout)
            return state

        return mock.Mock(**{"poll.side_effect": poll, "wait.side_effect": wait})

    def test_rviz_stays_open_after_playback_until_it_is_closed(self):
        code, stopped, output = self.play_in_window([None, 0], [None, None, None, None, 0])
        self.assertEqual(code, 0)
        self.assertNotIn("player", stopped)
        self.assertIn("Playback finished", output)

    def test_stop_ends_playback_and_rviz(self):
        for player in ([None], [0]):
            with self.subTest(player):
                code, stopped, output = self.play_in_window(player, [None], stop_after=3)
                self.assertEqual(code, replay_bag_rviz.STOPPED)
                self.assertEqual("player" in stopped, player == [None])
                self.assertIn("rviz", stopped)
                self.assertNotIn("error", output)

    def test_stop_while_rviz_starts_does_not_start_playback(self):
        code, stopped, _ = self.play_in_window([None], [None], stop_after=0)
        self.assertEqual((code, stopped), (replay_bag_rviz.STOPPED, ["rviz"]))
        self.start.assert_not_called()

    def test_an_interrupted_start_closes_rviz(self):
        rviz = self.process([None])

        def interrupt(*_args, owned_processes, **_kwargs):
            owned_processes.append(rviz)
            raise KeyboardInterrupt

        with self.assertRaises(KeyboardInterrupt):
            self.play_in_window([None], [None], launch=interrupt)
        self.assertEqual(rviz.poll(), 1)

    def test_the_window_leaves_no_view_behind(self):
        self.play_in_window([0], [0])
        self.assertEqual(list((self.root / "views").iterdir()), [])
        with self.assertRaises(RuntimeError):
            self.play_in_window([0], [0], launch=RuntimeError)
        self.assertEqual(list((self.root / "views").iterdir()), [])

    def test_closing_rviz_ends_playback(self):
        code, stopped, _ = self.play_in_window([None], [None, None, 0])
        self.assertEqual(code, 0)
        self.assertIn("player", stopped)

    def test_a_crash_of_rviz_is_reported(self):
        for player in ([None], [0]):
            with self.subTest(player):
                code, _, output = self.play_in_window(player, [None, None, 9])
                self.assertEqual(code, 9)
                self.assertIn("RViz2 ended with error 9", output)

    def test_closing_rviz_does_not_hide_a_playback_error(self):
        code, _, _ = self.play_in_window([3], [0])
        self.assertEqual(code, 3)

    def test_a_playback_error_is_reported_and_closes_rviz(self):
        code, stopped, _ = self.play_in_window([None, 3], [None])
        self.assertEqual(code, 3)
        self.assertIn("rviz", stopped)

    def test_the_player_runs_without_third_party_packages(self):
        result = subprocess.run(
            [sys.executable, "-B", "-S", str(TOOL_ROOT / "replay_bag_rviz.py"), "--help"],
            capture_output=True,
            text=True,
            check=False,
        )
        self.assertEqual(result.returncode, 0, result.stderr)


if __name__ == "__main__":
    unittest.main()
