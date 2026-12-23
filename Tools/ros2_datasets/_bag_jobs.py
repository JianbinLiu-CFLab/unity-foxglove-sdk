# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Convert one bag file to any other format, with progress and cancel."""

from __future__ import annotations

from collections.abc import Callable
from pathlib import Path
from typing import NamedTuple

from rosbags import rosbag1, rosbag2
from rosbags.convert.converter import create_connections_converters
from rosbags.highlevel import AnyReader
from rosbags.typesys import Stores, get_typestore

import convert_bag
from _bag_output import CONVERTED_MARK, check_sqlite_path, new_bag, ros2_writer, with_progress
from _converters import JAZZY, ConversionError

ROS1 = "bag"
FORMATS = {".bag": ROS1, ".mcap": "mcap", ".db3": "sqlite3"}


class Cancelled(Exception):
    """Raise this from on_progress to cancel a conversion."""


class Converted(NamedTuple):
    """The new bag, and the ROS 1 topics that are not in it because their type is not supported."""

    output: Path
    skipped_topics: list[dict]


def convert_file(
    source: Path,
    folder: Path,
    target: str,
    keep_raw_image: bool = False,
    on_progress: Callable[[int, int], None] | None = None,
) -> Converted:
    """Convert source into a new bag in folder, which is named after the source.

    target is a value of FORMATS. A ROS 2 bag is selected by one of its storage files.
    keep_raw_image also writes the uncompressed images of a ROS 1 source.
    The only errors are ConversionError and Cancelled.
    """
    source = source.resolve()
    if not source.is_file():
        raise ConversionError(f"{source} does not exist")
    source_format = FORMATS.get(source.suffix.lower())
    if source_format is None:
        raise ConversionError(f"{source} is not a {', '.join(list(FORMATS)[:-1])} or .db3 file")
    if source_format == target:
        raise ConversionError(f"{source} already has this format")
    name = source.stem if source_format == ROS1 else source.parent.name
    output = folder.resolve() / (f"{name}.bag" if target == ROS1 else name)
    if output.exists():
        raise ConversionError(f"{output} already exists; choose another folder or delete it first")
    try:
        if source_format == ROS1:
            args = ["--src", str(source), "--dst", str(output), "--storage", target]
            args += ["--keep-raw-image"] * keep_raw_image
            report = convert_bag.run(convert_bag.parse_args(args), on_progress)
            return Converted(output, report["skipped_topics"])
        convert_ros2(source, output, target, on_progress)
        return Converted(output, [])
    except (ConversionError, Cancelled):
        raise
    except Exception as error:
        # A damaged file can cause almost any error inside rosbags.
        raise ConversionError(
            f"{source} cannot be converted: {type(error).__name__}: {error}"
        ) from error


def convert_ros2(source: Path, output: Path, target: str, on_progress: Callable | None) -> None:
    """Copy the messages of a ROS 2 bag; only a ROS 1 target changes their encoding."""
    bag = source.parent
    if not (bag / "metadata.yaml").is_file():
        raise ConversionError(
            f"metadata.yaml is missing next to {source}; create it with 'ros2 bag reindex'"
        )
    if FORMATS[source.suffix.lower()] == "sqlite3":
        check_sqlite_path(source)
    with AnyReader([bag], default_typestore=JAZZY) as reader:
        storage = reader.readers[0].storage
        if source.name not in {file.path.name for file in storage.storages}:
            raise ConversionError(f"{bag / 'metadata.yaml'} does not list {source.name}")
        unknown = {c.msgtype for c in reader.connections} - reader.typestore.fielddefs.keys()
        if unknown:
            raise ConversionError(
                f"{source} has no definition for these message types: {', '.join(sorted(unknown))}"
            )
        with new_bag(output) as path:
            if target == ROS1:
                with rosbag1.Writer(path) as writer:
                    copy_messages(reader, writer, on_progress)
            else:
                with ros2_writer(path, target) as writer:
                    copy_messages(reader, writer, on_progress)
                    marks = {**(storage.metadata.custom or {}), CONVERTED_MARK: bag.name}
                    for key, value in marks.items():
                        writer.set_custom_data(key, value)


def copy_messages(
    reader: AnyReader, writer: rosbag1.Writer | rosbag2.Writer, on_progress: Callable | None
) -> None:
    typestore = get_typestore(Stores.ROS1_NOETIC) if isinstance(writer, rosbag1.Writer) else None
    targets, converters = create_connections_converters(reader.connections, typestore, reader, writer)
    copied, total = 0, reader.message_count
    for connection, bag_time, data in with_progress(reader.messages(), total, on_progress):
        target = targets[connection.id, connection.owner]
        writer.write(target, bag_time, converters[connection.msgtype](data))
        copied += 1
    if copied != total:
        raise ConversionError(
            f"only {copied} of {total} messages could be read: the file is damaged, "
            "or metadata.yaml is outdated and needs 'ros2 bag reindex'"
        )
