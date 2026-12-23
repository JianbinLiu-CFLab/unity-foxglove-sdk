# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""End-to-end tests: convert small ROS 1 bags and read the ROS 2 result back."""

from __future__ import annotations

import contextlib
import io
import json
import os
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

import numpy as np
from rosbags.highlevel import AnyReader
from rosbags.rosbag2 import StoragePlugin, Writer

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import convert_bag
from tests import bag_fixtures as bags


class ConvertBagTestCase(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name) / "datasets"
        self.root.mkdir()
        self.report_path = Path(folder.name) / "reports" / "report.json"

    def run_tool(self, *args) -> int:
        self.stdout, self.stderr = io.StringIO(), io.StringIO()
        with contextlib.redirect_stdout(self.stdout), contextlib.redirect_stderr(self.stderr):
            return convert_bag.main(
                ["--dataset-root", str(self.root), "--report-json", str(self.report_path), *args]
            )

    def convert(self, events, *args) -> dict[str, list]:
        """Convert events and return {topic: [(seconds, message), ...]} of the result."""
        bags.write_bag(self.root / "in.bag", events)
        self.assertEqual(self.run_tool("--src", "in.bag", "--dst", "out", *args), 0, self.stderr)
        self.messages = bags.read_bag(self.root / "out")
        topics: dict[str, list] = {}
        for topic, seconds, message in self.messages:
            topics.setdefault(topic, []).append((seconds, message))
        return topics

    def assert_rejected(self, pattern: str, *args) -> None:
        self.assertEqual(self.run_tool(*args), 1)
        self.assertRegex(self.stderr.getvalue(), pattern)

    @property
    def report(self) -> dict:
        return json.loads(self.report_path.read_text(encoding="utf-8"))

    def names(self) -> list[str]:
        return sorted(path.name for path in self.root.iterdir())


class ContentTests(ConvertBagTestCase):
    def test_standard_messages_keep_values_stamps_and_bag_times(self):
        cloud = bags.cloud(frame_id="os_sensor", sec=4216, nanosec=5)
        topics = self.convert(
            [("/imu", 0.0, bags.imu(1.25, sec=4216)), ("/points", 0.5, cloud), ("/imu", 1.0, bags.imu(2.5))]
        )
        self.assertEqual([(s, m.angular_velocity.x) for s, m in topics["/imu"]], [(0.0, 1.25), (1.0, 2.5)])
        ((seconds, result),) = topics["/points"]
        self.assertEqual(seconds, 0.5)
        self.assertEqual((result.header.stamp.sec, result.header.stamp.nanosec), (4216, 5))
        self.assertEqual((result.header.frame_id, result.width, result.point_step), ("os_sensor", 4, 12))
        np.testing.assert_array_equal(result.data, cloud.data)

    def test_messages_are_written_in_bag_time_order(self):
        self.convert([("/a", 2.0, bags.imu()), ("/b", 0.0, bags.imu()), ("/a", 1.0, bags.imu())])
        self.assertEqual(bags.stored_times(self.root / "out"), [0.0, 1.0, 2.0])

    def test_livox_messages_become_clouds_on_the_same_topic(self):
        points = [(0, 1.0, 2.0, 3.0, 9, 0, 0), (5, 0.0, 0.0, 0.0, 0, 0, 0)]
        events = [("/livox/lidar", 0.0, bags.livox(points))]
        ((_, cloud),) = self.convert(events)["/livox/lidar"]
        self.assertEqual((cloud.__msgtype__, cloud.width), ("sensor_msgs/msg/PointCloud2", 2))
        ((_, cloud),) = self.convert(events, "--drop-zero-points", "--overwrite")["/livox/lidar"]
        self.assertEqual(cloud.width, 1)

    def test_images_become_jpeg_and_raw_images_are_optional(self):
        events = [("/cam", 0.25, bags.image(bags.red(), "rgb8", frame_id=""))]
        topics = self.convert(events)
        self.assertEqual(list(topics), ["/cam/compressed"])
        ((seconds, jpeg),) = topics["/cam/compressed"]
        self.assertEqual((seconds, jpeg.format, jpeg.header.frame_id), (0.25, "jpeg", ""))
        self.assertEqual(
            self.report["jpeg_checks"],
            [{"topic": "/cam/compressed", "frames": 1, "width": 24, "height": 16}],
        )

        topics = self.convert(events, "--keep-raw-image", "--camera-frame-id", "camera", "--overwrite")
        self.assertEqual(sorted(topics), ["/cam", "/cam/compressed"])
        self.assertEqual({m.header.frame_id for ((_, m),) in topics.values()}, {"camera"})
        np.testing.assert_array_equal(topics["/cam"][0][1].data, events[0][2].data)

    def test_camera_frame_id_does_not_replace_an_existing_frame(self):
        events = [("/cam", 0.0, bags.image(bags.red(), "rgb8", frame_id="own"))]
        ((_, jpeg),) = self.convert(events, "--camera-frame-id", "camera")["/cam/compressed"]
        self.assertEqual(jpeg.header.frame_id, "own")

    def test_nanoseconds_are_normalized_everywhere_and_counted(self):
        topics = self.convert(
            [
                ("/imu", 0.0, bags.imu(sec=5, nanosec=1_000_000_001)),
                ("/tf_static", 0.0, bags.static_transform("a", "b", nanosec=1_000_000_002)),
                ("/lidar", 0.0, bags.livox([], sec=5, nanosec=1_000_000_003)),
            ]
        )
        stamp = topics["/imu"][0][1].header.stamp
        self.assertEqual((stamp.sec, stamp.nanosec), (6, 1))
        self.assertEqual(topics["/tf_static"][0][1].transforms[0].header.stamp.nanosec, 2)
        self.assertEqual(topics["/lidar"][0][1].header.stamp.nanosec, 3)
        self.assertEqual(self.report["normalized_stamps"], 3)

    def test_leading_slashes_are_removed_from_frame_names_everywhere(self):
        topics = self.convert(
            [
                ("/tf_static", 0.0, bags.static_transform("/map", "/lidar")),
                ("/points", 0.0, bags.cloud(frame_id="/lidar")),
                ("/cam", 0.0, bags.image(bags.red(), "rgb8", frame_id="")),
                ("/imu", 0.0, bags.imu(frame_id="imu/link")),
            ],
            *("--camera-frame-id", "/camera"),
        )
        transform = topics["/tf_static"][0][1].transforms[0]
        self.assertEqual((transform.header.frame_id, transform.child_frame_id), ("map", "lidar"))
        self.assertEqual(topics["/points"][0][1].header.frame_id, "lidar")
        self.assertEqual(topics["/cam/compressed"][0][1].header.frame_id, "camera")
        self.assertEqual(topics["/imu"][0][1].header.frame_id, "imu/link")
        self.assertEqual(self.report["fixed_frame"], "lidar")
        self.assertEqual(self.report["static_transforms"], [["map", "lidar"]])
        self.assertEqual(
            self.report["renamed_frames"], {"/map": "map", "/lidar": "lidar", "/camera": "camera"}
        )
        self.assertIn("'/lidar'", self.stdout.getvalue())


class StaticTransformTests(ConvertBagTestCase):
    def test_duration_is_half_open_and_keeps_every_static_transform(self):
        topics = self.convert(
            [
                ("/tf_static", -5.0, bags.static_transform("map", "a")),
                ("/imu", 1.0, bags.imu()),
                ("/imu", 2.0, bags.imu()),
                ("/tf_static", 2.5, bags.static_transform("map", "b")),
                ("/imu", 3.0, bags.imu()),
                ("/tf_static", 9.0, bags.static_transform("map", "c")),
            ],
            "--duration-sec",
            "2",
        )
        self.assertEqual([seconds for seconds, _ in topics["/imu"]], [1.0, 2.0])
        self.assertEqual(
            [(s, m.transforms[0].child_frame_id) for s, m in topics["/tf_static"]],
            [(1.0, "a"), (1.0, "c"), (2.5, "b")],
        )
        self.assertEqual(bags.stored_times(self.root / "out"), [1.0, 1.0, 1.0, 2.0, 2.5])
        self.assertCountEqual(
            self.report["static_transforms"], [["map", "a"], ["map", "b"], ["map", "c"]]
        )

    def test_late_subscribers_can_receive_every_static_transform(self):
        self.convert(
            [
                ("/tf_static", 0.0, bags.static_transform("map", "a"), "node_a"),
                ("/tf_static", 0.0, bags.static_transform("map", "b"), "node_b"),
                ("/imu", 0.0, bags.imu()),
            ]
        )
        with AnyReader([self.root / "out"]) as reader:
            profiles = {c.topic: c.ext.offered_qos_profiles for c in reader.connections}
        self.assertEqual(profiles["/imu"], [])
        (qos,) = profiles["/tf_static"]
        self.assertEqual(
            (qos.durability.name, qos.reliability.name, qos.history.name, qos.depth),
            ("TRANSIENT_LOCAL", "RELIABLE", "KEEP_LAST", 2),
        )


class TopicSelectionTests(ConvertBagTestCase):
    def unsupported(self):
        return bags.T["std_msgs/msg/String"](data="hello")

    def test_publishers_sharing_a_topic_are_merged(self):
        topics = self.convert([("/imu", 0.0, bags.imu(1.0), "a"), ("/imu", 1.0, bags.imu(2.0), "b")])
        self.assertEqual([m.angular_velocity.x for _, m in topics["/imu"]], [1.0, 2.0])
        self.assertEqual([t["messages"] for t in self.report["topics"]], [2])

    def test_unsupported_topics_are_skipped_and_reported(self):
        topics = self.convert([("/text", 0.0, self.unsupported()), ("/imu", 0.0, bags.imu())])
        self.assertEqual(list(topics), ["/imu"])
        self.assertEqual(
            self.report["skipped_topics"],
            [{"topic": "/text", "type": "std_msgs/msg/String", "messages": 1}],
        )
        self.assertIn("/text", self.stdout.getvalue())

    def test_only_requested_topics_are_converted(self):
        events = [("/a", 0.0, bags.imu()), ("/b", 0.0, bags.imu()), ("/c", 0.0, bags.imu())]
        self.assertEqual(sorted(self.convert(events, "--topics", "/a", "/c")), ["/a", "/c"])

    def test_requests_that_cannot_be_met_are_rejected(self):
        bags.write_bag(
            self.root / "in.bag", [("/text", 0.0, self.unsupported()), ("/imu", 0.0, bags.imu())]
        )
        self.assert_rejected("/missing", "--src", "in.bag", "--topics", "/imu", "/missing")
        self.assert_rejected("/text.*std_msgs/msg/String", "--src", "in.bag", "--topics", "/text")
        self.assert_rejected("/nope", "--src", "in.bag", "--topic-remap", "/nope=/x")
        self.assert_rejected("OLD=NEW", "--src", "in.bag", "--topic-remap", "/imu")
        bags.write_bag(self.root / "text.bag", [("/text", 0.0, self.unsupported())])
        self.assert_rejected("no supported topics", "--src", "text.bag")
        self.assertEqual(self.names(), ["in.bag", "text.bag"])

    def test_remap_and_suffix_change_output_topics(self):
        topics = self.convert(
            [("/imu", 0.0, bags.imu()), ("/cam", 0.0, bags.image(bags.red(), "rgb8"))],
            *("--topic-remap", "/imu=/livox/imu", "--topic-remap", "/cam=/front"),
            *("--compressed-suffix", "/jpeg", "--keep-raw-image"),
        )
        self.assertEqual(sorted(topics), ["/front", "/front/jpeg", "/livox/imu"])

    def test_two_sources_for_one_output_topic_are_rejected(self):
        jpeg = bags.T["sensor_msgs/msg/CompressedImage"](bags.header(), "jpeg", np.zeros(3, np.uint8))
        bags.write_bag(
            self.root / "in.bag",
            [("/cam", 0.0, bags.image(bags.red(), "rgb8")), ("/cam/compressed", 0.0, jpeg)],
        )
        self.assert_rejected("/cam/compressed.*--topics", "--src", "in.bag")

    def test_raw_and_jpeg_images_need_different_topics(self):
        bags.write_bag(self.root / "in.bag", [("/cam", 0.0, bags.image(bags.red(), "rgb8"))])
        self.assert_rejected(
            "--compressed-suffix", "--src", "in.bag", "--keep-raw-image", "--compressed-suffix", ""
        )


class OutputSafetyTests(ConvertBagTestCase):
    def test_failure_keeps_the_previous_output_and_leaves_nothing_behind(self):
        self.convert([("/imu", 0.0, bags.imu(7.0))])
        depth = bags.image(np.zeros((4, 4, 2), np.uint8), "16UC1")
        bags.write_bag(self.root / "bad.bag", [("/imu", 0.0, bags.imu()), ("/depth", 1.0, depth)])
        self.assert_rejected("/depth.*16UC1", "--src", "bad.bag", "--dst", "out", "--overwrite")
        self.assertEqual(self.names(), ["bad.bag", "in.bag", "out"])
        self.assertEqual(bags.read_bag(self.root / "out")[0][2].angular_velocity.x, 7.0)

    def test_a_folder_that_this_run_did_not_create_is_never_deleted(self):
        bags.write_bag(self.root / "in.bag", [("/imu", 0.0, bags.imu())])
        (self.root / ".out.partial").mkdir()
        (self.root / ".out.partial" / "other.bag").write_text("mine")
        self.assert_rejected(r"\.out\.partial", "--src", "in.bag", "--dst", "out")
        self.assertEqual((self.root / ".out.partial" / "other.bag").read_text(), "mine")

    def test_only_one_conversion_can_write_a_bag_at_a_time(self):
        bags.write_bag(self.root / "in.bag", [("/imu", 0.0, bags.imu(1.0))])
        convert, second = convert_bag.convert, []

        def convert_twice(*args):
            if not second:
                second.append(None)
                second[0] = convert_bag.main(
                    ["--dataset-root", str(self.root), "--src", "in.bag", "--dst", "out", "--overwrite"]
                )
            convert(*args)

        with mock.patch.object(convert_bag, "convert", convert_twice):
            self.assertEqual(self.run_tool("--src", "in.bag", "--dst", "out"), 0)
        self.assertEqual(second, [1])
        self.assertIn(".out.partial", self.stderr.getvalue())
        self.assertEqual(bags.read_bag(self.root / "out")[0][2].angular_velocity.x, 1.0)
        self.assertEqual(self.names(), ["in.bag", "out"])

    def test_the_output_can_be_in_a_new_folder(self):
        bags.write_bag(self.root / "in.bag", [("/imu", 0.0, bags.imu())])
        self.assertEqual(self.run_tool("--src", "in.bag", "--dst", "new/folder/out"), 0)
        self.assertEqual(len(bags.read_bag(self.root / "new" / "folder" / "out")), 1)

    def test_a_ros2_recording_is_not_mistaken_for_a_converted_bag(self):
        bags.write_bag(self.root / "in.bag", [("/imu", 0.0, bags.imu())])
        with Writer(self.root / "out", version=9, storage_plugin=StoragePlugin.MCAP) as writer:
            writer.set_custom_data("fixed_frame", "map")
        self.assert_rejected("not a converted bag", "--src", "in.bag", "--dst", "out", "--overwrite")
        self.assertTrue((self.root / "out" / "out.mcap").is_file())

    def test_existing_output_is_replaced_only_with_overwrite(self):
        self.convert([("/imu", 0.0, bags.imu(1.0))])
        bags.write_bag(self.root / "new.bag", [("/imu", 0.0, bags.imu(2.0))])
        self.assert_rejected("--overwrite", "--src", "new.bag", "--dst", "out")
        self.assertEqual(self.run_tool("--src", "new.bag", "--dst", "out", "--overwrite"), 0)
        self.assertEqual(bags.read_bag(self.root / "out")[0][2].angular_velocity.x, 2.0)

    @unittest.skipUnless(os.name == "nt", "only Windows locks files that are in use")
    def test_overwrite_leaves_a_bag_that_is_in_use_complete(self):
        self.convert([("/imu", 0.0, bags.imu(1.0))])
        with (self.root / "out" / "out.mcap").open("rb"):
            self.assert_rejected("out", "--src", "in.bag", "--dst", "out", "--overwrite")
        self.assertEqual(bags.read_bag(self.root / "out")[0][2].angular_velocity.x, 1.0)
        self.assertEqual(self.names(), ["in.bag", "out"])

    def test_the_old_bag_comes_back_when_the_new_one_cannot_be_moved(self):
        self.convert([("/imu", 0.0, bags.imu(1.0))])
        rename = Path.rename

        def fail_for_the_new_bag(path, target):
            if path.parent.name == ".out.partial" and path.name == "out":
                raise PermissionError("locked by another program")
            return rename(path, target)

        with mock.patch.object(Path, "rename", fail_for_the_new_bag):
            self.assert_rejected("locked", "--src", "in.bag", "--dst", "out", "--overwrite")
        self.assertEqual(bags.read_bag(self.root / "out")[0][2].angular_velocity.x, 1.0)
        self.assertEqual(self.names(), ["in.bag", "out"])

    def test_the_old_bag_is_kept_when_it_cannot_be_moved_back(self):
        self.convert([("/imu", 0.0, bags.imu(1.0))])
        rename = Path.rename

        def fail_after_the_first(path, target):
            if path.name != "out" or path.parent != self.root.resolve():
                raise PermissionError("locked by another program")
            return rename(path, target)

        with mock.patch.object(Path, "rename", fail_after_the_first):
            self.assert_rejected(r"\.out\.old", "--src", "in.bag", "--dst", "out", "--overwrite")
        self.assertEqual(self.names(), [".out.old", "in.bag"])
        # The next run must neither delete the only copy nor hide it behind a new bag.
        self.assert_rejected(r"\.out\.old", "--src", "in.bag", "--dst", "out", "--overwrite")
        self.assertEqual(self.names(), [".out.old", "in.bag"])
        self.assertTrue((self.root / ".out.old" / "metadata.yaml").is_file())

    def test_a_folder_created_during_the_conversion_is_not_replaced(self):
        bags.write_bag(self.root / "in.bag", [("/imu", 0.0, bags.imu())])
        convert = convert_bag.convert

        def convert_slowly(*args):
            convert(*args)
            (self.root / "out").mkdir()
            (self.root / "out" / "notes.txt").write_text("mine")

        with mock.patch.object(convert_bag, "convert", convert_slowly):
            self.assert_rejected("already exists", "--src", "in.bag", "--dst", "out")
        self.assertEqual((self.root / "out" / "notes.txt").read_text(), "mine")

    def test_the_report_cannot_replace_a_bag(self):
        self.convert([("/imu", 0.0, bags.imu())])
        files = [self.root / "in.bag", self.root / "out" / "metadata.yaml", self.root / "out" / "out.mcap"]
        before = [path.read_bytes() for path in files]
        for path in (*files, self.root / "out" / "r.json", self.root / ".out.partial" / "r.json"):
            with self.subTest(path.name):
                self.assert_rejected(
                    "--report-json", "--src", "in.bag", "--dst", "out", "--dry-run", "--report-json", str(path)
                )
        self.assertEqual([path.read_bytes() for path in files], before)
        self.assertEqual(self.names(), ["in.bag", "out"])

    def test_a_report_that_is_a_hard_link_does_not_change_the_recording(self):
        bags.write_bag(self.root / "in.bag", [("/imu", 0.0, bags.imu())])
        before = (self.root / "in.bag").read_bytes()
        self.report_path.parent.mkdir()
        os.link(self.root / "in.bag", self.report_path)
        self.assertEqual(self.run_tool("--src", "in.bag", "--dry-run"), 0)
        self.assertEqual((self.root / "in.bag").read_bytes(), before)
        self.assertEqual(self.report["source"], "in.bag")
        self.assertEqual([path.name for path in self.report_path.parent.iterdir()], ["report.json"])

    def test_overwrite_never_deletes_a_folder_that_is_not_a_converted_bag(self):
        bags.write_bag(self.root / "in.bag", [("/imu", 0.0, bags.imu())])
        self.assert_rejected("not a converted bag", "--src", "in.bag", "--dst", ".", "--overwrite")
        self.convert([("/imu", 0.0, bags.imu())], "--overwrite")
        for name in ("notes.txt", "other.mcap"):
            with self.subTest(name):
                extra = self.root / "out" / name
                extra.write_text("mine")
                self.assert_rejected(
                    "not a converted bag", "--src", "in.bag", "--dst", "out", "--overwrite"
                )
                self.assertEqual(self.names(), ["in.bag", "out"])
                extra.unlink()

    def test_dry_run_reports_without_writing(self):
        bags.write_bag(
            self.root / "in.bag",
            [("/cam", 0.0, bags.image(bags.red(), "rgb8", frame_id="")), ("/imu", 0.0, bags.imu())],
        )
        self.assertEqual(self.run_tool("--src", "in.bag", "--dry-run"), 0)
        self.assertEqual(self.names(), ["in.bag"])
        self.assertEqual(
            {(w["id"], w["topic"]) for w in self.report["preflight_warnings"]},
            {("RAW_IMAGE_TO_COMPRESSED", "/cam"), ("EMPTY_FRAME_ID", "/cam")},
        )
        self.assertIn("EMPTY_FRAME_ID", self.stdout.getvalue())
        topics = {t["output_topic"]: t for t in self.report["topics"]}
        self.assertEqual((topics["/imu"]["messages"], topics["/imu"]["frame_ids"]), (1, ["sensor"]))
        self.assertEqual(topics["/cam/compressed"]["source_topic"], "/cam")

    def test_every_message_is_checked_and_findings_are_counted(self):
        too_big = bags.cloud(points=350_000)
        clouds = [bags.cloud(), too_big, bags.cloud(), too_big]
        bags.write_bag(self.root / "in.bag", [("/points", float(i), c) for i, c in enumerate(clouds)])
        self.assertEqual(self.run_tool("--src", "in.bag", "--dry-run"), 0)
        (warning,) = self.report["preflight_warnings"]
        self.assertEqual(warning["id"], "POINTCLOUD2_INBOUND_INCOMPATIBLE")
        self.assertEqual((warning["topic"], warning["messages"]), ("/points", 2))
        self.assertIn("4200000 bytes", warning["detail"])
        self.assertIn("2 of 4 messages", self.stdout.getvalue())

    def test_dry_run_finds_an_unsupported_image(self):
        depth = bags.image(np.zeros((4, 4, 2), np.uint8), "16UC1")
        bags.write_bag(self.root / "in.bag", [("/depth", 0.0, depth)])
        self.assert_rejected("/depth.*16UC1", "--src", "in.bag", "--dry-run")


class InputTests(ConvertBagTestCase):
    def test_default_names_and_dataset_root_precedence(self):
        other = self.root.parent / "other"
        other.mkdir()
        for folder in (self.root, other):
            bags.write_bag(folder / "drive.bag", [("/imu", 0.0, bags.imu())])
        with mock.patch.dict(os.environ, {"U2F_DATASET_ROOT": str(other)}):
            self.assertEqual(self.run_tool("--src", "drive.bag"), 0)
            self.assertEqual(self.run_tool("--src", "drive.bag", "--duration-sec", "1.5"), 0)
            self.assertEqual(self.names(), ["drive", "drive.bag", "drive_1.5s"])
            with contextlib.redirect_stdout(io.StringIO()):
                self.assertEqual(convert_bag.main(["--src", "drive.bag"]), 0)
            self.assertTrue((other / "drive" / "metadata.yaml").exists())
        absolute = str(self.root / "drive.bag")
        self.assertEqual(self.run_tool("--dataset-root", str(other), "--src", absolute, "--dst", "abs"), 0)
        self.assertTrue((other / "abs").exists())

    def test_inputs_that_are_not_indexed_ros1_bags_are_rejected(self):
        self.assert_rejected("does not exist", "--src", "missing.bag")
        (self.root / "ros2").mkdir()
        self.assert_rejected("ros2 bag convert", "--src", "ros2")
        (self.root / "text.bag").write_text("not a bag")
        self.assert_rejected("text.bag", "--src", "text.bag")

        path = bags.write_bag(self.root / "crashed.bag", [("/imu", 0.0, bags.imu())])
        data = path.read_bytes()
        start = data.index(b"index_pos=") + len(b"index_pos=")
        path.write_bytes(data[:start] + bytes(8) + data[start + 8 :])
        self.assert_rejected("rosbag reindex", "--src", "crashed.bag")

    def test_first_cloud_frame_is_stored_for_the_player(self):
        self.convert(
            [("/imu", 0.0, bags.imu(frame_id="imu")), ("/points", 1.0, bags.cloud(frame_id="os_sensor"))]
        )
        self.assertIn("fixed_frame: os_sensor", (self.root / "out" / "metadata.yaml").read_text())


if __name__ == "__main__":
    unittest.main()
