# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Tests for what the window runs; they need neither Gooey nor a display."""

from __future__ import annotations

import contextlib
import io
import os
import re
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import bag_converter_gui as gui
from tests import bag_fixtures as bags


class WindowTestCase(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.repo = Path(folder.name).resolve()
        (self.repo / "datasets" / "rosbag1").mkdir(parents=True)
        self.stop_file = self.repo / "stop"
        without = {k: v for k, v in os.environ.items() if k not in ("U2F_DATASET_ROOT", "ROS_DOMAIN_ID")}
        for patch in (
            mock.patch.object(gui, "REPO_ROOT", self.repo),
            mock.patch.object(gui, "PLAYBACK", True),
            mock.patch.object(gui, "ROS2_PARENT", self.repo),
            mock.patch.dict(os.environ, {**without, gui.STOP_FILE: str(self.stop_file)}, clear=True),
        ):
            patch.start()
            self.addCleanup(patch.stop)

    def run_page(self, *argv: str) -> int:
        with contextlib.redirect_stdout(io.StringIO()) as output:
            code = gui.main(list(argv))
        self.output = output.getvalue()
        return code

    def ros1_bag(self, *more) -> str:
        """Write a bag to the default source folder and return its path from the repository root."""
        events = [("/imu", 0.5 * i, bags.imu(float(i))) for i in range(3)]
        bags.write_bag(self.repo / "datasets" / "rosbag1" / "drive.bag", [*events, *more])
        return "datasets/rosbag1/drive.bag"

    def ros2_bag(self, *events, storage: str = "mcap", typestore=None) -> str:
        folder = self.repo / "datasets" / "mcap" / "record"
        bags.write_ros2_bag(folder, storage, events, typestore=typestore)
        return f"datasets/mcap/record/record.{'mcap' if storage == 'mcap' else 'db3'}"


class StartTests(WindowTestCase):
    def test_opening_the_window_creates_the_default_folders(self):
        for root in (None, self.repo / "other"):
            with self.subTest(root), mock.patch.dict(os.environ, {"U2F_DATASET_ROOT": str(root or "")}):
                window = mock.Mock()
                with mock.patch.dict(sys.modules, {"_gooey_window": window}):
                    self.assertEqual(self.run_page(), 0)
                window.show.assert_called_once()
                folders = sorted(path.name for path in (root or self.repo / "datasets").iterdir())
                self.assertEqual(folders, ["mcap", "rosbag1"])


class ConvertPageTests(WindowTestCase):
    def test_a_bag_is_converted_with_the_defaults_of_the_form(self):
        self.assertEqual(self.run_page("convert", "--source", self.ros1_bag()), 0)
        output = self.repo / "datasets" / "mcap" / "drive"
        self.assertEqual(len(bags.read_bag(output)), 3)
        self.assertIn(f"Saved to {output}", self.output)
        self.assertRegex(self.output, re.compile(r"^progress: 100%$", re.MULTILINE))

    def test_every_format_can_be_chosen(self):
        for title, target in gui.TARGETS.items():
            source = self.ros2_bag(("/imu", 0.0, bags.imu())) if target == "bag" else self.ros1_bag()
            with self.subTest(title):
                page = ("convert", "--source", source, "--format", title)
                self.assertEqual(self.run_page(*page, "--output-folder", f"out/{target}"), 0)
        names = sorted(path.name for path in (self.repo / "out").rglob("*") if path.is_file())
        self.assertEqual(
            names, ["drive.db3", "drive.mcap", "metadata.yaml", "metadata.yaml", "record.bag"]
        )

    def test_paths_can_be_absolute_and_copied_with_quotes(self):
        source = f'"{self.repo / self.ros1_bag()}"'
        target = self.repo / "elsewhere"
        self.assertEqual(self.run_page("convert", "--source", source, "--output-folder", str(target)), 0)
        self.assertEqual(len(bags.read_bag(target / "drive")), 3)

    def test_the_dataset_root_variable_replaces_the_default_folder(self):
        root = self.repo / "other"
        source = self.ros1_bag()
        with mock.patch.dict(os.environ, {"U2F_DATASET_ROOT": str(root)}):
            self.assertEqual(self.run_page("convert", "--source", source), 0)
        self.assertEqual(len(bags.read_bag(root / "mcap" / "drive")), 3)

    def test_skipped_topics_are_listed_at_the_end(self):
        strings = bags.T["std_msgs/msg/String"](data="text")
        self.assertEqual(self.run_page("convert", "--source", self.ros1_bag(("/note", 0.0, strings))), 0)
        end = self.output.split("progress: 100%")[1]
        self.assertRegex(end, r"type is not supported:\n  /note  std_msgs/msg/String\n")

    def test_lost_fields_are_listed_at_the_end(self):
        message = bags.range_message(bags.ROS2, range=2.5, variance=1.25)
        source = self.ros2_bag(("/sonar", 0.0, message), typestore=bags.ROS2)
        self.assertEqual(self.run_page("convert", "--source", source, "--format", "ROS 1 bag"), 0)
        self.assertRegex(self.output, r"these fields:\n  sensor_msgs/msg/Range\.variance\n")

    def test_livox_clouds_that_rviz_cannot_show_are_mentioned(self):
        cloud = ("/livox", 0.0, bags.livox([(0, 1.0, 2.0, 3.0, 4, 0, 0)]))
        page = ("convert", "--source", self.ros2_bag(cloud), "--output-folder", "out")
        self.run_page(*page, "--format", "ROS 2 SQLite (.db3)")
        self.assertIn("RViz2 cannot show the Livox", self.output)
        self.run_page("convert", "--source", self.ros1_bag(cloud))
        self.assertNotIn("RViz2 cannot show the Livox", self.output)

    def test_a_problem_is_explained_without_a_traceback(self):
        self.assertEqual(self.run_page("convert", "--source", "missing.bag"), 1)
        self.assertRegex(self.output, r"^Failed: .*missing\.bag does not exist\n$")

    def test_stop_deletes_the_unfinished_bag(self):
        self.stop_file.touch()
        self.assertEqual(self.run_page("convert", "--source", self.ros1_bag()), 1)
        self.assertTrue(self.output.endswith("Stopped. The unfinished bag was deleted.\n"))
        self.assertEqual(list((self.repo / "datasets" / "mcap").iterdir()), [])


class PlayPageTests(WindowTestCase):
    def play(self, bag: str, *argv: str, exit_code: int = 0) -> int:
        with mock.patch.object(gui.play_and_rviz, "run", return_value=exit_code) as run:
            code = self.run_page("play", "--bag", bag, "--ros2", str(self.repo / "ros2"), *argv)
        self.args = run.call_args.args[0] if run.called else None
        return code

    def test_the_selected_file_is_played_in_the_frame_of_its_first_cloud(self):
        bag = self.ros2_bag(("/imu", 0.0, bags.imu()), ("/points", 0.5, bags.cloud(frame_id="lidar")))
        self.assertEqual(self.play(bag), 0)
        self.assertEqual(Path(self.args.bag), self.repo / "datasets" / "mcap" / "record")
        self.assertEqual(self.args.ros2_root, self.repo / "ros2")
        self.assertEqual((self.args.fixed_frame, self.args.rviz, self.args.loop), ("lidar", True, False))
        self.play(bag, "--repeat")
        self.assertTrue(self.args.loop)

    def test_a_bag_without_clouds_can_be_played(self):
        self.play(self.ros2_bag(("/imu", 0.0, bags.imu())))
        self.assertEqual(self.args.fixed_frame, "map")

    def test_the_frame_that_the_converter_stored_is_kept(self):
        self.run_page("convert", "--source", self.ros1_bag(("/points", 0.5, bags.cloud(frame_id="os"))))
        self.play("datasets/mcap/drive/drive.mcap")
        self.assertIsNone(self.args.fixed_frame)

    def test_the_domain_of_the_user_is_used(self):
        bag = self.ros2_bag(("/imu", 0.0, bags.imu()))
        self.play(bag)
        self.assertEqual(self.args.domain_id, "0")
        with mock.patch.dict(os.environ, {"ROS_DOMAIN_ID": "7"}):
            self.play(bag)
        self.assertEqual(self.args.domain_id, "7")

    def test_files_that_cannot_be_played_are_explained(self):
        self.assertEqual(self.play(self.ros1_bag()), 1)
        self.assertIn("Convert it first", self.output)
        self.assertEqual(self.play("missing/record.mcap"), 1)
        self.assertIn("metadata.yaml is missing", self.output)
        self.assertIsNone(self.args)

    def test_an_error_of_ros2_and_a_stop_are_told_apart(self):
        bag = self.ros2_bag(("/imu", 0.0, bags.imu()))
        self.assertEqual(self.play(bag, exit_code=3), 1)
        self.assertIn("Failed: ROS 2 could not play this bag", self.output)
        self.stop_file.touch()
        self.assertEqual(self.play(bag, exit_code=130), 1)
        self.assertEqual(self.output, "Stopped.\n")

    def test_only_complete_installations_are_offered(self):
        for name in ("ros2_humble", "ros2_jazzy", "ros2_lyrical"):
            root = self.repo / name / "ros2-windows"
            root.mkdir(parents=True)
            if name != "ros2_lyrical":
                python = gui.play_and_rviz.pixi_python(root)
                python.parent.mkdir(parents=True)
                python.touch()
        found = [str(self.repo / f"ros2_{name}" / "ros2-windows") for name in ("humble", "jazzy")]
        self.assertEqual(gui.installed_ros2(), found)
        args = gui.build_parser().parse_args(["play", "--bag", "a.mcap", "--ros2", "D:/my/ros2_jazzy"])
        self.assertEqual(args.ros2, "D:/my/ros2_jazzy")


if __name__ == "__main__":
    unittest.main()
