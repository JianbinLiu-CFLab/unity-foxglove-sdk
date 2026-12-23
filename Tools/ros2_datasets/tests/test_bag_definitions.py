# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Tests that a ROS 2 bag is never converted with the wrong message definition."""

from __future__ import annotations

import contextlib
import shutil
import sqlite3
import sys
import unittest
from pathlib import Path

from rosbags.typesys import Stores, get_types_from_msg, get_typestore

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import _bag_jobs
from tests import bag_fixtures as bags
from tests.test_bag_jobs import SUFFIXES, BagJobTestCase


class DefinitionTests(BagJobTestCase):
    def test_an_unknown_message_type_without_definition_is_named(self):
        folder = self.sources / "livox"
        bags.write_ros2_bag(folder, "sqlite3", [("/livox", 0.0, bags.livox([]))])
        bags.remove_definitions(folder / "livox.db3")
        for target in ("mcap", "bag"):
            self.assert_rejected("livox_ros_driver/msg/CustomMsg", folder / "livox.db3", target)

    def test_messages_that_do_not_match_the_assumed_definition_are_rejected(self):
        folder = self.sources / "sonar"
        message = bags.range_message(bags.ROS2, range=2.5, variance=1.25)
        events = [("/sonar", 0.0, message)]
        bags.write_ros2_bag(folder, "sqlite3", events, typestore=bags.ROS2)
        bags.remove_definitions(folder / "sonar.db3")
        for target in ("mcap", "bag"):
            with self.subTest(target):
                self.assert_rejected("/sonar.*do not match", folder / "sonar.db3", target)

    def test_a_stored_type_hash_must_match_the_assumed_definition(self):
        """These bytes are valid for both definitions, but the value would change to -1."""
        other = get_typestore(Stores.EMPTY)
        other.register(get_types_from_msg("uint32 data", "std_msgs/msg/Int32"))
        message = other.types["std_msgs/msg/Int32"](data=2**32 - 1)
        for place in ("database", "metadata"):
            folder = self.sources / place
            bags.write_ros2_bag(folder, "sqlite3", [("/number", 0.0, message)], typestore=other)
            bags.remove_definitions(folder / f"{place}.db3", (place,))
            for target in ("mcap", "bag"):
                with self.subTest(place, target=target):
                    self.assert_rejected("std_msgs/msg/Int32", folder / f"{place}.db3", target)

    def split_bag(self, storage: str, msgtype: str, *files) -> list[Path]:
        """Write one bag for each (definition, message fields), then list all files in the first."""
        sources = []
        for index, (definition, fields) in enumerate(files):
            typestore = get_typestore(Stores.EMPTY)
            typestore.register(get_types_from_msg(definition, msgtype))
            folder = self.sources / f"split_{index}"
            events = [("/number", 0.0, fields(typestore.types))]
            bags.write_ros2_bag(folder, storage, events, typestore=typestore)
            sources.append(folder / f"{folder.name}{SUFFIXES[storage]}")
        return sources

    def join(self, first: Path, second: Path):
        shutil.copy(second, first.parent)
        bags.add_storage_file(first.parent, second.name)

    def assert_split_rejected(self, pattern: str, first: Path):
        others = {"mcap", "sqlite3", "bag"} - {_bag_jobs.FORMATS[first.suffix]}
        for target in sorted(others):
            with self.subTest(first.suffix, target=target):
                self.assert_rejected(pattern, first, target)
        shutil.rmtree(self.sources)
        self.sources.mkdir()

    def test_split_files_with_different_definitions_are_rejected(self):
        def number(value):
            return lambda types: types["std_msgs/msg/Int32"](data=value)

        first = ("int32 data", number(1))
        for storage in SUFFIXES:
            for second in (("uint32 data", number(2**32 - 1)), ("float64 data", number(0.5))):
                sources = self.split_bag(storage, "std_msgs/msg/Int32", first, second)
                self.join(*sources)
                self.assert_split_rejected("std_msgs/msg/Int32", sources[0])

    def test_split_files_with_different_nested_definitions_are_rejected(self):
        def file(kind, value):
            definition = f"Inner inner\n{'=' * 80}\nMSG: my_msgs/Inner\n{kind} data"
            types = "my_msgs/msg/Outer", "my_msgs/msg/Inner"
            return definition, lambda known: known[types[0]](inner=known[types[1]](data=value))

        for storage in SUFFIXES:
            files = file("int32", 1), file("uint32", 2**32 - 1)
            sources = self.split_bag(storage, "my_msgs/msg/Outer", *files)
            self.join(*sources)
            self.assert_split_rejected("my_msgs/msg/(Inner|Outer)", sources[0])

    def test_idl_definitions_are_compared_with_their_nested_types(self):
        def define(database, kind):
            module = "module my_msgs {{ module msg {{ struct {} {{ {}; }}; }}; }};"
            parts = {"Outer": "my_msgs::msg::Inner inner", "Inner": f"{kind} data"}
            text = "".join(
                f"{'=' * 80}\nIDL: my_msgs/msg/{name}\n{module.format(name, field)}\n"
                for name, field in parts.items()
            )
            with contextlib.closing(sqlite3.connect(database)) as connection:
                connection.execute(
                    "UPDATE message_definitions SET encoding = 'ros2idl', "
                    "encoded_message_definition = ?",
                    (text,),
                )
                connection.commit()

        def number(value):
            definition = f"Inner inner\n{'=' * 80}\nMSG: my_msgs/Inner\nint32 data"
            types = "my_msgs/msg/Outer", "my_msgs/msg/Inner"
            return definition, lambda known: known[types[0]](inner=known[types[1]](data=value))

        first, second = self.split_bag("sqlite3", "my_msgs/msg/Outer", number(1), number(2))
        self.join(first, second)
        second = first.with_name(second.name)
        define(first, "int32")
        define(second, "int32")
        messages = bags.read_bag(self.convert(first, "mcap"))
        self.assertEqual([message.inner.data for _, _, message in messages], [1, 2])
        shutil.rmtree(self.results)
        define(second, "uint32")
        self.assert_split_rejected("different definitions for my_msgs/msg/Outer.*Inner", first)

    def test_a_split_file_without_definitions_must_fit_those_of_the_others(self):
        def number(value):
            return lambda types: types["std_msgs/msg/Int32"](data=value)

        files = ("int32 data", number(1)), ("float64 data", number(0.5))
        sources = self.split_bag("sqlite3", "std_msgs/msg/Int32", *files)
        bags.remove_definitions(sources[1])
        self.join(*sources)
        self.assert_split_rejected("/number.*do not match", sources[0])


if __name__ == "__main__":
    unittest.main()
