# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Convert one bag file to any other format, with progress and cancel."""

from __future__ import annotations

import re
from collections.abc import Callable
from itertools import chain
from pathlib import Path, PurePath
from typing import NamedTuple

from rosbags import rosbag1, rosbag2
from rosbags.convert.converter import create_connections_converters, is_same_wireformat
from rosbags.highlevel import AnyReader, AnyReaderError
from rosbags.interfaces import MessageDefinition, MessageDefinitionFormat, Nodetype
from rosbags.typesys import (
    Stores,
    TypesysError,
    get_types_from_idl,
    get_types_from_msg,
    get_typestore,
)
from ruamel.yaml import YAML

import convert_bag
from _bag_output import CONVERTED_MARK, check_sqlite_path, new_bag, ros2_writer, with_progress
from _converters import ConversionError

ROS1 = "bag"
FORMATS = {".bag": ROS1, ".mcap": "mcap", ".db3": "sqlite3"}


class Cancelled(Exception):
    """Raise this from on_progress to cancel a conversion."""


class Converted(NamedTuple):
    """The new bag and what it does not contain.

    skipped_topics are ROS 1 topics with an unsupported type. lost_fields are the fields, such as
    "sensor_msgs/msg/Range.variance", that a ROS 2 message has but the same ROS 1 message has not.
    """

    output: Path
    skipped_topics: list[dict]
    lost_fields: list[str]


def convert_file(
    source: Path,
    folder: Path,
    target: str,
    keep_raw_image: bool = False,
    on_progress: Callable[[int, int], None] | None = None,
    overwrite: bool = False,
) -> Converted:
    """Convert source into a new bag in folder, which is named after the source.

    target is a value of FORMATS. A ROS 2 bag is selected by one of its storage files.
    Bags from releases before Humble are only converted if their messages fit the Humble types.
    keep_raw_image also writes the uncompressed images of a ROS 1 source.
    overwrite replaces an existing ROS 2 bag that this converter created.
    on_progress(done, total) is called while the partial folder exists: after each message, and
    again when the file is closed, just before the new bag gets its name.
    The only errors are ConversionError and Cancelled.
    """
    source = source.resolve()
    if not source.is_file():
        raise ConversionError(f"{source} does not exist")
    source_format = FORMATS.get(source.suffix.lower())
    if source_format is None:
        raise ConversionError(f"{source} is not a {', '.join(list(FORMATS)[:-1])} or .db3 file")
    if target not in FORMATS.values():
        raise ConversionError(f"the target must be {', '.join(FORMATS.values())}, not {target!r}")
    if source_format == target:
        raise ConversionError(f"{source} already has this format")
    output = output_path(source, folder, target)
    if output == source.parent:
        raise ConversionError(f"{output} is the source itself; save the new bag in another folder")
    if output.is_symlink() or (hasattr(output, "is_junction") and output.is_junction()):
        raise ConversionError(
            f"{output} is a link and cannot be replaced; choose another folder or remove it first"
        )
    if output.exists():
        if not overwrite:
            raise ConversionError(
                f"{output} already exists; choose another folder, delete it first, or enable Replace existing"
            )
        if target == ROS1:
            raise ConversionError(
                f"{output} is a ROS 1 .bag file and cannot be safely replaced; choose another folder or delete it first"
            )
    try:
        if source_format == ROS1:
            args = ["--src", str(source), "--dst", str(output), "--storage", target]
            args += ["--keep-raw-image"] * keep_raw_image
            args += ["--overwrite"] * overwrite
            report = convert_bag.run(convert_bag.parse_args(args), on_progress)
            return Converted(output, report["skipped_topics"], [])
        return Converted(output, [], convert_ros2(source, output, target, on_progress, overwrite))
    except (ConversionError, Cancelled):
        raise
    except Exception as error:
        # A damaged file can cause almost any error inside rosbags.
        raise ConversionError(
            f"{source} cannot be converted: {type(error).__name__}: {error}"
        ) from error


def output_path(source: Path, folder: Path, target: str) -> Path:
    """Return where convert_file writes the new bag."""
    name = source.stem if FORMATS.get(source.suffix.lower()) == ROS1 else source.parent.name
    return folder.resolve() / (f"{name}.bag" if target == ROS1 else name)


def convert_ros2(
    source: Path,
    output: Path,
    target: str,
    on_progress: Callable | None,
    overwrite: bool = False,
) -> list[str]:
    """Copy the messages of a ROS 2 bag and return the lost fields, which only a ROS 1 bag has."""
    bag = source.parent
    if not (bag / "metadata.yaml").is_file():
        raise ConversionError(
            f"metadata.yaml is missing next to {source}; create it with 'ros2 bag reindex'"
        )
    metadata = read_metadata(source)
    check_storage_files(source, metadata)
    # Only Humble and older releases write .db3 files that contain no message definitions.
    with AnyReader([bag], default_typestore=get_typestore(Stores.ROS2_HUMBLE)) as reader:
        # rosbags uses one definition for each type, but every storage file can have its own.
        files = reader.readers[0].storage.storages
        listed = [*reader.connections, *chain(*(file.connections for file in files))]
        assumed = {c.msgtype for c in listed if c.msgdef.format == MessageDefinitionFormat.NONE}
        total = max(reader.message_count, sum(file.metadata.message_count for file in files))
        unknown = {c.msgtype for c in listed} - reader.typestore.fielddefs.keys()
        if unknown:
            raise ConversionError(
                f"{source} has no definition for these message types: {', '.join(sorted(unknown))}"
            )
        for msgtype, definition in {(c.msgtype, c.msgdef) for c in listed}:
            check_definition(reader.typestore, msgtype, definition)
        for msgtype, digest in {(c.msgtype, c.digest) for c in listed if c.digest}:
            if digest != reader.typestore.hash_rihs01(msgtype):
                raise ConversionError(
                    f"{source}: a type hash of {msgtype} does not match its definition in the bag, "
                    "or the ROS 2 Humble definition if the bag has none"
                )
        with new_bag(output, target, overwrite) as path:
            if target == ROS1:
                with rosbag1.Writer(path) as writer:
                    lost = copy_messages(reader, writer, assumed, total, on_progress)
            else:
                with ros2_writer(path, target) as writer:
                    lost = copy_messages(reader, writer, assumed, total, on_progress)
                    custom = metadata.get("custom_data")
                    # An empty mapping is written as "~".
                    marks = custom if isinstance(custom, dict) else {}
                    for key, value in {**marks, CONVERTED_MARK: bag.name}.items():
                        writer.set_custom_data(key, value)
            if on_progress:
                on_progress(total, total)
    return lost


def read_metadata(source: Path) -> dict:
    """Return the bag information as text, after checking that it lists source."""
    path = source.with_name("metadata.yaml")
    metadata = YAML(typ="base").load(path.read_text(encoding="utf-8"))
    metadata = metadata["rosbag2_bagfile_information"]
    if source.name not in storage_names(metadata):
        raise ConversionError(f"{path} does not list {source.name}")
    return metadata


def storage_names(metadata: dict) -> list[str]:
    return [PurePath(name).name for name in metadata["relative_file_paths"]]


def check_storage_files(source: Path, metadata: dict) -> None:
    """Check that rosbags opens the files of this bag, and opens them as the right type.

    It uses the storage type in metadata.yaml, so the suffix of a file must be the same type.
    """
    storage = metadata["storage_identifier"]
    for name in storage_names(metadata):
        if FORMATS.get(PurePath(name).suffix.lower()) != storage:
            raise ConversionError(f"{source.with_name(name)} is not named like a {storage} file")
        if storage == "sqlite3":
            check_sqlite_path(source.with_name(name))


def check_definition(typestore, msgtype: str, definition: MessageDefinition) -> None:
    """Check that the types in a definition, also the nested ones, are those in the typestore."""
    types = {}
    if definition.format == MessageDefinitionFormat.MSG:
        types = get_types_from_msg(definition.data, msgtype)
    elif definition.format == MessageDefinitionFormat.IDL:
        # Each part starts with a line of "=" and a line "IDL: <type>".
        for part in re.split(r"^={80}\nIDL: .*\n", definition.data, flags=re.MULTILINE):
            types.update(get_types_from_idl(part) if part.strip() else {})
    try:
        typestore.register(types)
    except TypesysError as error:
        raise ConversionError(f"the bag has different definitions for {msgtype}: {error}") from error


def copy_messages(
    reader: AnyReader,
    writer: rosbag1.Writer | rosbag2.Writer,
    assumed: set[str],
    total: int,
    on_progress: Callable | None,
) -> list[str]:
    """Copy all messages; those of an assumed type must match the definition in the typestore."""
    typestore = get_typestore(Stores.ROS1_NOETIC) if isinstance(writer, rosbag1.Writer) else None
    targets, converters = create_connections_converters(reader.connections, typestore, reader, writer)
    copied = 0
    for connection, bag_time, data in with_progress(reader.messages(), total, on_progress):
        if connection.msgtype in assumed:
            check_assumed_definition(reader, connection, data)
        target = targets[connection.id, connection.owner]
        writer.write(target, bag_time, converters[connection.msgtype](data))
        copied += 1
    if copied != total:
        raise ConversionError(
            f"only {copied} of {total} messages could be read: the file is damaged, "
            "or metadata.yaml is outdated and needs 'ros2 bag reindex'"
        )
    if typestore is None:
        return []
    msgtypes = {connection.msgtype for connection in writer.connections}
    return sorted(set().union(*(lost_fields(reader.typestore, typestore, name) for name in msgtypes)))


def check_assumed_definition(reader: AnyReader, connection, data: bytes) -> None:
    """Never store a definition that does not fit, because nothing could read the messages again."""
    try:
        reader.deserialize(data, connection.msgtype)
    except AnyReaderError as error:
        raise ConversionError(
            f"{connection.topic}: a file has no definition for {connection.msgtype}, and the "
            "messages do not match the one of the other files or of ROS 2 Humble: "
            f"{error}"
        ) from error


def lost_fields(source, target, msgtype: str) -> set[str]:
    """Return the fields of a message, and of the messages in it, that the target type has not."""
    if is_same_wireformat(source, target, msgtype, msgtype):
        return set()
    kept = {name for name, _ in target.fielddefs[msgtype][1]}
    lost = set()
    for name, (kind, details) in source.fielddefs[msgtype][1]:
        if kind in (Nodetype.ARRAY, Nodetype.SEQUENCE):
            kind, details = details[0]
        if name not in kept:
            lost.add(f"{msgtype}.{name}")
        elif kind == Nodetype.NAME:
            lost |= lost_fields(source, target, details)
    return lost
