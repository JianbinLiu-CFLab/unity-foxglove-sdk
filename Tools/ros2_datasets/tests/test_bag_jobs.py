# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Tests for converting a bag file to any other format, with progress and cancel."""

from __future__ import annotations

import contextlib
import io
import os
import shutil
import sqlite3
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

import numpy as np
from rosbags.convert.converter import default_message
from rosbags.highlevel import AnyReader

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import _bag_jobs
from _converters import ConversionError
from tests import bag_fixtures as bags

SUFFIXES = {"mcap": ".mcap", "sqlite3": ".db3"}


def contents(folder: Path) -> dict[str, bytes]:
    return {p.relative_to(folder).as_posix(): p.read_bytes() for p in folder.rglob("*") if p.is_file()}


class BagJobTestCase(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name).resolve()
        self.sources = self.root / "sources"
        self.sources.mkdir()
        self.results = self.root / "results"

    def convert(self, source: Path, target: str, **options) -> Path:
        with contextlib.redirect_stdout(io.StringIO()):
            result = _bag_jobs.convert_file(source, self.results, target, **options)
        self.skipped, self.lost = result.skipped_topics, result.lost_fields
        return result.output

    def ros1_bag(self, count: int = 3) -> Path:
        events = [("/tf_static", 0.0, bags.static_transform("map", "base"))]
        events += [("/imu", 0.5 * i, bags.imu(float(i), nanosec=i)) for i in range(count)]
        return bags.write_bag(self.sources / "drive.bag", events)

    def ros2_bag(self, storage: str, name: str = "record", version: int = 9) -> Path:
        """Write a bag as a ROS 2 recorder does and return its storage file."""
        folder = self.sources / name
        bags.write_ros2_bag(
            folder,
            storage,
            [
                ("/tf_static", 0.0, bags.static_transform("map", "base")),
                ("/imu", 0.25, bags.imu(1.5, nanosec=7)),
                ("/points", 0.25, bags.cloud(5)),
                ("/imu", 1.0, bags.imu(2.5, nanosec=9)),
            ],
            version=version,
        )
        return folder / f"{name}{SUFFIXES[storage]}"

    def assert_rejected(self, pattern: str, source: Path, target: str, **options):
        before = contents(self.root)
        with self.assertRaisesRegex(ConversionError, pattern):
            self.convert(source, target, **options)
        self.assertEqual(contents(self.root), before)
        self.assertEqual([p for p in self.root.rglob(".*")], [])


class ConversionTests(BagJobTestCase):
    def assert_same_messages(self, source: Path, output: Path):
        before, after = bags.read_bag(source), bags.read_bag(output)
        self.assertEqual(
            [(topic, seconds, message.__msgtype__) for topic, seconds, message in after],
            [(topic, seconds, message.__msgtype__) for topic, seconds, message in before],
        )
        values = {topic: message for topic, _, message in after}
        self.assertEqual(values["/imu"].angular_velocity.x, 2.5)
        self.assertEqual(values["/imu"].header.stamp.nanosec, 9)
        self.assertEqual(values["/imu"].header.frame_id, "sensor")
        np.testing.assert_array_equal(values["/points"].data, np.arange(60, dtype=np.uint8))
        self.assertEqual(values["/tf_static"].transforms[0].child_frame_id, "base")

    def test_a_ros1_bag_becomes_a_ros2_bag_in_either_storage(self):
        source = self.ros1_bag()
        for target, suffix in SUFFIXES.items():
            with self.subTest(target):
                shutil.rmtree(self.results, ignore_errors=True)
                output = self.convert(source, target)
                self.assertEqual(output, self.results / "drive")
                self.assertEqual(set(contents(output)), {f"drive{suffix}", "metadata.yaml"})
                self.assertEqual(bags.format_version(output), 8)
                self.assertEqual(len(bags.read_bag(output)), 4)

    def test_raw_images_are_kept_on_request(self):
        pixels = bags.image(bags.red(), "rgb8")
        source = bags.write_bag(self.sources / "camera.bag", [("/camera", 0.0, pixels)])
        for keep, expected in ((False, set()), (True, {"/camera"})):
            with self.subTest(keep):
                shutil.rmtree(self.results, ignore_errors=True)
                output = self.convert(source, "mcap", keep_raw_image=keep)
                topics = {topic for topic, *_ in bags.read_bag(output)}
                self.assertEqual(topics, {"/camera/compressed", *expected})

    def test_the_caller_learns_which_topics_were_left_out(self):
        text = bags.T["std_msgs/msg/String"](data="hello")
        source = bags.write_bag(
            self.sources / "mixed.bag", [("/imu", 0.0, bags.imu()), ("/text", 1.0, text)]
        )
        self.assertEqual({topic for topic, *_ in bags.read_bag(self.convert(source, "mcap"))}, {"/imu"})
        self.assertEqual(
            self.skipped, [{"topic": "/text", "type": "std_msgs/msg/String", "messages": 1}]
        )
        self.convert(self.ros2_bag("mcap"), "sqlite3")
        self.assertEqual(self.skipped, [])

    def test_a_ros2_bag_changes_storage_without_changing_messages(self):
        for storage, target in (("mcap", "sqlite3"), ("sqlite3", "mcap")):
            for version in (8, 9):
                with self.subTest(target, version=version):
                    source = self.ros2_bag(storage, f"from_{storage}_{version}", version)
                    output = self.convert(source, target)
                    self.assertEqual(output, self.results / source.stem)
                    self.assertTrue((output / f"{source.stem}{SUFFIXES[target]}").is_file())
                    self.assertEqual(bags.format_version(output), 8)
                    self.assert_same_messages(source.parent, output)

    def test_quality_of_service_survives_a_storage_change(self):
        source = self.ros2_bag("mcap")
        output = self.convert(source, "sqlite3")
        with AnyReader([source.parent]) as old, AnyReader([output]) as new:
            before = {c.topic: c.ext.offered_qos_profiles for c in old.connections}
            after = {c.topic: c.ext.offered_qos_profiles for c in new.connections}
        self.assertEqual(after, before)
        (qos,) = after["/tf_static"]
        self.assertEqual((qos.durability.name, qos.depth), ("TRANSIENT_LOCAL", 3))

    def test_the_stored_frame_survives_a_storage_change(self):
        source = self.convert(
            bags.write_bag(self.sources / "scan.bag", [("/points", 0.0, bags.cloud(frame_id="lidar"))]),
            "mcap",
        )
        self.results = self.root / "second"
        self.assertEqual(
            bags.custom_data(self.convert(source / "scan.mcap", "sqlite3")),
            {"converted_from": "scan", "fixed_frame": "lidar"},
        )

    def test_a_ros2_bag_becomes_a_ros1_bag(self):
        for storage in SUFFIXES:
            with self.subTest(storage):
                source = self.ros2_bag(storage, f"from_{storage}")
                output = self.convert(source, "bag")
                self.assertEqual(output, self.results / f"from_{storage}.bag")
                self.assertTrue(output.read_bytes().startswith(b"#ROSBAG V2.0"))
                self.assert_same_messages(source.parent, output)
                with AnyReader([output]) as reader:
                    latching = {c.topic: bool(c.ext.latching) for c in reader.connections}
                self.assertEqual(latching, {"/imu": False, "/points": False, "/tf_static": True})

    def test_message_types_that_ros_does_not_know_are_kept(self):
        point = (1, 1.0, 2.0, 3.0, 4, 5, 6)
        folder = self.sources / "livox"
        bags.write_ros2_bag(folder, "mcap", [("/livox", 0.0, bags.livox([point], frame_id="l"))])
        for target in ("sqlite3", "bag"):
            with self.subTest(target):
                ((_, _, message),) = bags.read_bag(self.convert(folder / "livox.mcap", target))
                self.assertEqual(message.__msgtype__, "livox_ros_driver/msg/CustomMsg")
                self.assertEqual((message.points[0].offset_time, message.points[0].z), (1, 3.0))

    def test_all_files_of_a_split_recording_are_converted(self):
        first, second = self.ros2_bag("sqlite3", "part"), self.ros2_bag("sqlite3", "other")
        shutil.copy(second, first.with_name("part_1.db3"))
        bags.add_storage_file(first.parent, "part_1.db3")
        for source in (first, first.with_name("part_1.db3")):
            with self.subTest(source.name):
                shutil.rmtree(self.results, ignore_errors=True)
                self.assertEqual(len(bags.read_bag(self.convert(source, "mcap"))), 8)

    def test_a_recording_without_message_definitions_is_converted(self):
        source = self.ros2_bag("sqlite3")
        bags.remove_definitions(source)
        self.assert_same_messages(self.ros2_bag("mcap", "same"), self.convert(source, "mcap"))

    def range_bag(self, typestore, **fields) -> Path:
        message = bags.range_message(typestore, range=2.5, **fields)
        folder = self.sources / "sonar"
        bags.write_ros2_bag(folder, "sqlite3", [("/sonar", 0.0, message)], 8, typestore)
        return folder / "sonar.db3"

    def test_missing_definitions_come_from_the_release_that_leaves_them_out(self):
        """Range has another field since Jazzy, which stores definitions; Humble does not."""
        source = self.range_bag(bags.HUMBLE)
        for target, hashes in (("mcap", ("database", "metadata")), ("bag", ())):
            with self.subTest(target):
                bags.remove_definitions(source, hashes)
                ((_, _, message),) = bags.read_bag(self.convert(source, target))
                self.assertEqual((message.range, message.max_range), (2.5, 8.0))
                self.assertFalse(hasattr(message, "variance"))

    def test_the_caller_learns_which_fields_ros1_does_not_have(self):
        source = self.range_bag(bags.ROS2, variance=1.25)
        ((_, _, message),) = bags.read_bag(self.convert(source, "bag"))
        self.assertEqual((message.range, message.max_range), (2.5, 8.0))
        self.assertEqual(self.lost, ["sensor_msgs/msg/Range.variance"])
        self.convert(source, "mcap")
        self.assertEqual(self.lost, [])

    def test_lost_fields_of_nested_messages_are_reported(self):
        marker = default_message(bags.ROS2, "visualization_msgs/msg/Marker")
        markers = bags.ROS2.types["visualization_msgs/msg/MarkerArray"](markers=[marker])
        folder = self.sources / "markers"
        bags.write_ros2_bag(folder, "mcap", [("/markers", 0.0, markers)], typestore=bags.ROS2)
        self.convert(folder / "markers.mcap", "bag")
        fields = ("mesh_file", "texture", "texture_resource", "uv_coordinates")
        self.assertEqual(self.lost, [f"visualization_msgs/msg/Marker.{name}" for name in fields])

    def test_fields_that_only_changed_their_name_are_not_lost(self):
        camera = default_message(bags.ROS2, "sensor_msgs/msg/CameraInfo")
        camera.k[0] = 500.0
        folder = self.sources / "camera"
        bags.write_ros2_bag(folder, "mcap", [("/info", 0.0, camera)], typestore=bags.ROS2)
        ((_, _, message),) = bags.read_bag(self.convert(folder / "camera.mcap", "bag"))
        self.assertEqual(message.K[0], 500.0)
        self.assertEqual(self.lost, [])


    def test_custom_data_keeps_the_text_of_the_recorder(self):
        """rosbag2 writes text such as 'true' and '007' without quotes."""
        source = self.ros2_bag("mcap")
        path = source.with_name("metadata.yaml")
        lines = path.read_text(encoding="utf-8").splitlines()
        lines = [line for line in lines if "custom_data" not in line]
        lines += ["  custom_data:", "    robot: 007", "    outdoor: true", "    speed: 1.50"]
        path.write_text("\n".join(lines), encoding="utf-8")
        marks = bags.custom_data(self.convert(source, "sqlite3"))
        expected = {"robot": "007", "outdoor": "true", "speed": "1.50"}
        self.assertEqual({key: marks[key] for key in expected}, expected)


class RejectionTests(BagJobTestCase):
    def test_the_target_must_be_a_different_format(self):
        self.assert_rejected("already", self.ros1_bag(), "bag")
        self.assert_rejected("already", self.ros2_bag("mcap", "a"), "mcap")
        self.assert_rejected("already", self.ros2_bag("sqlite3", "b"), "sqlite3")

    def test_an_existing_output_is_never_replaced(self):
        ros1, ros2 = self.ros1_bag(), self.ros2_bag("mcap")
        for source, target in ((ros1, "mcap"), (ros2, "sqlite3"), (ros2, "bag")):
            with self.subTest(source.suffix, target=target):
                self.convert(source, target)
                self.assert_rejected("already exists", source, target)

    def test_overwrite_replaces_existing_converted_ros2_bags(self):
        ros1 = self.ros1_bag(count=1)
        out_mcap = self.convert(ros1, "mcap")
        self.assertEqual(len([m for m in bags.read_bag(out_mcap) if m[0] == "/imu"]), 1)
        ros1 = self.ros1_bag(count=2)
        self.assertEqual(self.convert(ros1, "mcap", overwrite=True), out_mcap)
        self.assertEqual(len([m for m in bags.read_bag(out_mcap) if m[0] == "/imu"]), 2)

        ros2 = self.ros2_bag("mcap")
        out_sqlite = self.convert(ros2, "sqlite3")
        updated = self.sources / "record"
        shutil.rmtree(updated)
        bags.write_ros2_bag(updated, "mcap", [("/imu", 0.5, bags.imu(9.0))])
        self.assertEqual(self.convert(updated / "record.mcap", "sqlite3", overwrite=True), out_sqlite)
        imu = [m for m in bags.read_bag(out_sqlite) if m[0] == "/imu"]
        self.assertEqual(len(imu), 1)
        self.assertEqual(imu[0][2].angular_velocity.x, 9.0)

    def test_overwrite_rejects_unmarked_folders_and_ros1_targets(self):
        ros1 = self.ros1_bag(count=1)
        other = self.results / "drive"
        other.mkdir(parents=True)
        (other / "notes.txt").write_text("keep")
        self.assert_rejected("not a converted bag", ros1, "mcap", overwrite=True)
        self.assertEqual((other / "notes.txt").read_text(), "keep")

        ros2 = self.ros2_bag("mcap")
        out_bag = self.convert(ros2, "bag")
        before = out_bag.read_bytes()
        self.assert_rejected("cannot be safely replaced", ros2, "bag", overwrite=True)
        self.assertEqual(out_bag.read_bytes(), before)

    def test_overwrite_rejects_linked_output(self):
        ros1 = self.ros1_bag(count=1)
        ros2 = self.ros2_bag("sqlite3", name="drive")
        real_root = self.root / "real_target"
        with contextlib.redirect_stdout(io.StringIO()):
            target = _bag_jobs.convert_file(ros1, real_root, "mcap").output
        before = contents(real_root)
        self.results.mkdir(parents=True, exist_ok=True)
        link = self.results / "drive"
        if os.name == "nt":
            try:
                link.symlink_to(target, target_is_directory=True)
            except OSError:
                import _winapi

                _winapi.CreateJunction(str(target), str(link))
        else:
            link.symlink_to(target, target_is_directory=True)
        for source in (ros1, ros2):
            with self.subTest(source.suffix):
                with self.assertRaisesRegex(ConversionError, "is a link and cannot be replaced"):
                    self.convert(source, "mcap", overwrite=True)
                self.assertEqual(contents(real_root), before)
                self.assertEqual([p.name for p in self.results.iterdir()], ["drive"])
        if link.is_symlink():
            link.unlink()
        else:
            link.rmdir()

    def test_nobody_is_told_to_delete_the_source(self):
        source = self.ros2_bag("mcap")
        self.results = source.parent.parent
        self.assert_rejected("is the source itself; save", source, "sqlite3")

    def test_files_that_are_not_bags_are_rejected(self):
        self.assert_rejected("does not exist", self.sources / "missing.bag", "mcap")
        self.assert_rejected("does not exist", self.sources / "missing.mcap", "bag")
        text = self.sources / "notes.txt"
        text.write_text("mine")
        self.assert_rejected(r"\.bag, \.mcap or \.db3", text, "mcap")
        broken = self.sources / "broken.bag"
        broken.write_text("mine")
        self.assert_rejected("cannot be read", broken, "mcap")

    def test_a_ros2_file_needs_its_metadata(self):
        source = self.ros2_bag("mcap")
        other = source.with_name("other.mcap")
        shutil.copy(source, other)
        self.assert_rejected("does not list other.mcap", other, "sqlite3")
        (source.parent / "metadata.yaml").unlink()
        self.assert_rejected("metadata.yaml is missing", source, "sqlite3")

    def test_a_damaged_ros2_file_is_rejected(self):
        for storage, target in (("mcap", "sqlite3"), ("sqlite3", "mcap")):
            source = self.ros2_bag(storage, f"half_{storage}")
            data = source.read_bytes()
            invalid_name = data.replace(b"/imu", b"/im\xff")
            for damaged in (data[: len(data) // 2], b"", b"mine" * 999, invalid_name):
                with self.subTest(storage, size=len(damaged)):
                    source.write_bytes(damaged)
                    self.assert_rejected("cannot be converted", source, target)

    def test_a_recording_with_lost_messages_is_rejected(self):
        source = self.ros2_bag("sqlite3")
        with contextlib.closing(sqlite3.connect(source)) as database:
            database.execute("DELETE FROM messages WHERE id = 2")
            database.commit()
        for target in ("mcap", "bag"):
            with self.subTest(target):
                self.assert_rejected("only 3 of 4 messages", source, target)

    def test_sqlite_paths_that_would_write_elsewhere_are_rejected(self):
        for name in ("run#1", "run%201"):
            with self.subTest(name):
                source = bags.write_bag(self.sources / f"{name}.bag", [("/imu", 0.0, bags.imu())])
                self.assert_rejected("'#'", source, "sqlite3")
                self.results = self.root / "results#1"
                self.assert_rejected("'#'", source, "sqlite3")
                self.assertFalse(self.results.exists())
                self.results = self.root / "results"
                self.assertEqual(len(bags.read_bag(self.convert(source, "mcap"))), 1)

    def test_sqlite_sources_that_rosbags_cannot_open_are_rejected(self):
        for name in ("run#1", "run%201"):
            with self.subTest(name):
                source = self.ros2_bag("sqlite3", "record")
                source.parent.rename(self.sources / name)
                self.assert_rejected("'#'", self.sources / name / source.name, "mcap")

    def test_a_split_file_that_rosbags_would_mix_up_is_rejected(self):
        """rosbags opens 'part 1.db3' instead of 'part%201.db3'."""
        source, second = self.ros2_bag("sqlite3", "record"), self.ros2_bag("sqlite3", "second")
        shutil.copy(second, source.with_name("part%201.db3"))
        shutil.copy(second, source.with_name("part 1.db3"))
        bags.add_storage_file(source.parent, "part%201.db3")
        for target in ("mcap", "bag"):
            with self.subTest(target):
                self.assert_rejected("'#'.*part%201", source, target)

    def test_a_storage_file_must_be_named_after_its_storage_type(self):
        for storage, other in (("sqlite3", "mcap"), ("mcap", "sqlite3")):
            source = self.ros2_bag(storage, f"named_{storage}")
            wrong = source.rename(source.with_suffix(SUFFIXES[other]))
            bags.edit_metadata(
                source.parent, lambda bag, name=wrong.name: bag.update(relative_file_paths=[name])
            )
            for target in {"mcap", "sqlite3", "bag"} - {other}:
                with self.subTest(storage, target=target):
                    self.assert_rejected(f"{wrong.name}.*{storage}", wrong, target)

    def test_sqlite_paths_are_checked_before_any_file_is_opened(self):
        source = self.ros2_bag("sqlite3")
        shutil.copy(source, source.with_name("part%201.db3"))
        bags.add_storage_file(source.parent, "part%201.db3")
        self.assert_rejected("'#'.*part%201", source, "mcap")

    def test_an_unknown_target_is_rejected(self):
        for source in (self.ros1_bag(), self.ros2_bag("mcap"), self.ros2_bag("sqlite3", "other")):
            for target in ("db3", "MCAP", ".bag", ""):
                with self.subTest(source.suffix, target=target):
                    self.assert_rejected("target", source, target)
        self.assertFalse(self.results.exists())

    def test_topics_that_metadata_does_not_list_are_not_dropped_silently(self):
        for storage in SUFFIXES:
            folder = self.sources / storage
            events = [("/imu", 0.0, bags.imu()), ("/other", 0.5, bags.imu())]
            bags.write_ros2_bag(folder, storage, events)

            def forget_other(bag):
                del bag["topics_with_message_count"][1]
                bag["message_count"] = 1

            bags.edit_metadata(folder, forget_other)
            for target in {"mcap", "sqlite3", "bag"} - {storage}:
                with self.subTest(storage, target=target):
                    source = folder / f"{storage}{SUFFIXES[storage]}"
                    self.assert_rejected("only 1 of 2 messages", source, target)

    def test_an_uppercase_ros1_suffix_is_explained(self):
        source = self.ros1_bag().rename(self.sources / "DRIVE.BAG")
        self.assert_rejected("lower case", source, "mcap")


class ProgressTests(BagJobTestCase):
    def jobs(self):
        ros1 = self.ros1_bag()
        mcap, sqlite = self.ros2_bag("mcap", "from_mcap"), self.ros2_bag("sqlite3", "from_sqlite3")
        targets = ((ros1, "mcap"), (ros1, "sqlite3"), (mcap, "sqlite3"), (sqlite, "mcap"))
        return (*targets, (sqlite, "bag"))

    def test_progress_counts_every_message(self):
        for source, target in self.jobs():
            with self.subTest(source.suffix, target=target):
                shutil.rmtree(self.results, ignore_errors=True)
                steps = []
                self.convert(source, target, on_progress=lambda *step: steps.append(step))
                self.assertEqual(steps, [(1, 4), (2, 4), (3, 4), (4, 4), (4, 4)])

    def test_cancel_leaves_nothing_behind(self):
        def cancel(done, total):
            if done == 2:
                raise _bag_jobs.Cancelled

        for source, target in self.jobs():
            with self.subTest(source.suffix, target=target):
                before = contents(self.sources)
                self.results.mkdir(exist_ok=True)
                (self.results / "other.txt").write_text("mine")
                with self.assertRaises(_bag_jobs.Cancelled):
                    self.convert(source, target, on_progress=cancel)
                self.assertEqual([p.name for p in self.results.iterdir()], ["other.txt"])
                self.assertEqual(contents(self.sources), before)

    def test_a_write_error_leaves_nothing_behind(self):
        for source, target in self.jobs():
            for error in (OSError("disk full"), sqlite3.OperationalError("disk full")):
                with self.subTest(source.suffix, target=target, error=type(error).__name__):
                    writer = "rosbag1" if target == "bag" else "rosbag2"
                    before = contents(self.sources)
                    with (
                        mock.patch(f"rosbags.{writer}.Writer.write", side_effect=error),
                        self.assertRaisesRegex(ConversionError, "disk full"),
                    ):
                        self.convert(source, target)
                    self.assertEqual(list(self.results.iterdir()), [])
                    self.assertEqual(contents(self.sources), before)


if __name__ == "__main__":
    unittest.main()
