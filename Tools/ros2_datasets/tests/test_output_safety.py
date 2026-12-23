# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Tests that a conversion never damages recordings, other bags or the work of another run."""

from __future__ import annotations

import os
import shutil
import sys
import unittest
from pathlib import Path
from unittest import mock

import numpy as np
from rosbags.rosbag2 import StoragePlugin, Writer

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import convert_bag
from tests import bag_fixtures as bags
from tests.test_convert_bag import ConvertBagTestCase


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

    def test_a_finished_run_does_not_delete_the_backup_of_the_next_run(self):
        remove = shutil.rmtree

        def start_the_next_run(folder, **kwargs):
            remove(folder, **kwargs)
            if Path(folder).name.startswith(".out.partial"):
                (self.root / "out").rename(self.root / ".out.old")

        with mock.patch.object(shutil, "rmtree", start_the_next_run):
            self.convert_file("in.bag", 1.0)
        self.assertEqual(bags.read_bag(self.root / ".out.old")[0][2].angular_velocity.x, 1.0)

    def test_the_backup_of_an_active_run_is_not_called_a_leftover(self):
        self.convert_file("in.bag", 1.0)
        rename, second = Path.rename, []

        def run_again_after_the_backup(path, target):
            moved = rename(path, target)
            if Path(target).name == ".out.old":
                second.append(self.convert_file("in.bag", 1.0, "--overwrite"))
                second.append(self.stderr.getvalue())
            return moved

        with mock.patch.object(Path, "rename", run_again_after_the_backup):
            self.assertEqual(self.convert_file("new.bag", 2.0, "--overwrite"), 0)
        self.assertEqual(second[0], 1)
        self.assertIn(".out.partial", second[1])
        self.assertNotIn(".out.old", second[1])
        self.assertEqual(bags.read_bag(self.root / "out")[0][2].angular_velocity.x, 2.0)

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

    def test_a_damaged_bag_is_not_replaced(self):
        for storage, suffix in (("mcap", "mcap"), ("sqlite3", "db3")):
            with self.subTest(storage):
                shutil.rmtree(self.root / "out", ignore_errors=True)
                self.convert_file("in.bag", 1.0, "--storage", storage)
                stored = self.root / "out" / f"out.{suffix}"
                stored.write_bytes(stored.read_bytes().replace(b"/imu", b"/im\xff"))
                self.assert_rejected(
                    "not a converted bag", "--src", "in.bag", "--dst", "out", "--overwrite"
                )
                self.assertEqual(self.names(), ["in.bag", "out"])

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
            if path.name == ".out.old" or path.parent.name == ".out.partial":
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

    def test_overwrite_needs_exactly_the_files_of_the_converted_bag(self):
        def folder(path):
            path.mkdir()
            (path / "notes.txt").write_text("mine")

        def file(path):
            path.write_text("mine")

        for name, create in (("archive.mcap", folder), ("out.mcap", folder), ("other.mcap", file)):
            with self.subTest(name, create=create.__name__):
                shutil.rmtree(self.root / "out", ignore_errors=True)
                self.convert_file("in.bag", 1.0)
                (self.root / "out" / "out.mcap").unlink()
                create(self.root / "out" / name)
                self.assert_rejected(
                    "not a converted bag", "--src", "in.bag", "--dst", "out", "--overwrite"
                )
                self.assertTrue((self.root / "out" / name).exists())


if __name__ == "__main__":
    unittest.main()
