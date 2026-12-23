#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Purpose: Convert a ROS 1 bag into a ROS 2 Jazzy MCAP bag for RViz2 and Unity.
# Usage:   python Tools/ros2_datasets/convert_bag.py --src <name>.bag

"""Convert a ROS 1 bag into a ROS 2 Jazzy MCAP bag."""

from __future__ import annotations

import argparse
import json
import math
import shutil
import sys
import tempfile
from collections.abc import Iterator
from dataclasses import dataclass, field
from heapq import merge
from itertools import chain, takewhile
from operator import itemgetter
from pathlib import Path

from rosbags.highlevel import AnyReader, AnyReaderError
from rosbags.interfaces import (
    Qos,
    QosDurability,
    QosHistory,
    QosLiveliness,
    QosReliability,
    QosTime,
)
from rosbags.rosbag2 import Reader, ReaderError, StoragePlugin, Writer, WriterError
from rosbags.typesys import Stores, get_typestore

import _converters as converters
from _converters import CLOUD, COMPRESSED_IMAGE, IMAGE, IMU, JAZZY, NANOSECONDS, ConversionError
from _dataset_root import resolve_dataset

LOG_PREFIX = "[convert-bag]"
TRANSFORMS = "tf2_msgs/msg/TFMessage"
LIVOX = ("livox_ros_driver/msg/CustomMsg", "livox_ros_driver2/msg/CustomMsg")
SUPPORTED_TYPES = (CLOUD, IMU, IMAGE, COMPRESSED_IMAGE, TRANSFORMS, *LIVOX)
CHECKED_JPEG_FRAMES = 5
CONVERTED_MARK = "converted_from"


@dataclass
class Topic:
    """One selected source topic and what is written for it."""

    name: str
    msgtype: str
    connections: list
    outputs: dict[str, str]
    messages: int = 0
    frame_ids: set[str] = field(default_factory=set)
    jpeg_check: dict | None = None
    findings: dict[str, dict] = field(default_factory=dict)

    @property
    def is_static(self) -> bool:
        return self.msgtype == TRANSFORMS and self.name.endswith("tf_static")


def parse_args(argv: list[str]) -> argparse.Namespace:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--src", required=True, help="ROS 1 .bag file, relative to the dataset root")
    parser.add_argument("--dst", help="output bag folder; default: <name> or <name>_<N>s")
    parser.add_argument(
        "--dataset-root", help="folder with the bags; default: U2F_DATASET_ROOT or <repo>/datasets"
    )
    parser.add_argument("--topics", nargs="+", help="convert only these source topics")
    parser.add_argument(
        "--topic-remap", action="append", default=[], metavar="OLD=NEW", help="rename a topic"
    )
    parser.add_argument("--duration-sec", type=float, help="convert only the first N seconds")
    parser.add_argument(
        "--jpeg-quality", type=int, default=90, choices=range(1, 101), metavar="1-100"
    )
    parser.add_argument("--compressed-suffix", default="/compressed", help="suffix of JPEG topics")
    parser.add_argument(
        "--keep-raw-image", action="store_true", help="also write the uncompressed images"
    )
    parser.add_argument("--camera-frame-id", help="frame_id for images that have none")
    parser.add_argument(
        "--drop-zero-points", action="store_true", help="remove empty and invalid Livox points"
    )
    parser.add_argument("--overwrite", action="store_true", help="replace an existing converted bag")
    parser.add_argument(
        "--dry-run", action="store_true", help="check every message without writing a bag"
    )
    parser.add_argument("--report-json", type=Path, help="write a report to this .json file")
    return parser.parse_args(argv)


def select_topics(reader: AnyReader, args: argparse.Namespace) -> tuple[list[Topic], list[dict]]:
    """Choose the topics to convert and list the unsupported ones that are skipped."""
    renames = {}
    for rename in args.topic_remap:
        old, separator, new = rename.partition("=")
        if not (old and separator and new):
            raise ConversionError(f"--topic-remap expects OLD=NEW, got {rename!r}")
        renames[old] = new

    by_topic: dict[str, list] = {}
    for connection in reader.connections:
        by_topic.setdefault(connection.topic, []).append(connection)
    missing = sorted({*(args.topics or ()), *renames} - by_topic.keys())
    if missing:
        raise ConversionError(
            f"topics not in the bag: {', '.join(missing)}; available: {', '.join(sorted(by_topic))}"
        )

    topics, skipped = [], []
    for name, connections in sorted(by_topic.items()):
        if args.topics and name not in args.topics:
            continue
        msgtypes = sorted({connection.msgtype for connection in connections})
        if len(msgtypes) > 1 or msgtypes[0] not in SUPPORTED_TYPES:
            if args.topics:
                raise ConversionError(f"{name} has an unsupported type: {', '.join(msgtypes)}")
            count = sum(connection.msgcount for connection in connections)
            skipped.append({"topic": name, "type": ", ".join(msgtypes), "messages": count})
            continue
        msgtype, target = msgtypes[0], renames.get(name, name)
        if msgtype == IMAGE:
            outputs = {target + args.compressed_suffix: COMPRESSED_IMAGE}
            if args.keep_raw_image:
                if target in outputs:
                    raise ConversionError("--keep-raw-image needs a non-empty --compressed-suffix")
                outputs[target] = IMAGE
        else:
            outputs = {target: CLOUD if msgtype in LIVOX else msgtype}
        topics.append(Topic(name, msgtype, connections, outputs))

    if not topics:
        raise ConversionError("the bag has no supported topics")
    writers: dict[str, str] = {}
    for topic in topics:
        for output in topic.outputs:
            if output in writers:
                raise ConversionError(
                    f"{output} would be written by both {writers[output]} and {topic.name}; "
                    "choose one with --topics, or change --topic-remap or --compressed-suffix"
                )
            writers[output] = topic.name
    return topics, skipped


def selected_messages(
    reader: AnyReader, topics: list[Topic], duration_sec: float | None
) -> Iterator[tuple]:
    """Yield (connection, bag time, raw bytes) in time order.

    Every static transform is kept. One outside the requested time window moves to its start.
    """
    fixed = [c for topic in topics if topic.is_static for c in topic.connections]
    moving = [c for topic in topics if not topic.is_static for c in topic.connections]
    # AnyReader treats an empty connection list as "all connections".
    fixed_messages = list(reader.messages(connections=fixed)) if fixed else []
    stream = reader.messages(connections=moving) if moving else iter(())
    if duration_sec is not None and (first := next(stream, None)):
        start = first[1]
        stop = start + round(duration_sec * NANOSECONDS)
        stream = takewhile(lambda item: item[1] < stop, chain([first], stream))
        fixed_messages = [
            (connection, time if start <= time < stop else start, raw)
            for connection, time, raw in fixed_messages
        ]
        fixed_messages.sort(key=itemgetter(1))
    return merge(fixed_messages, stream, key=itemgetter(1))


def static_transform_qos(depth: int) -> Qos:
    """Let late subscribers such as RViz2 receive every static transform."""
    unset = QosTime(0, 0)
    return Qos(
        QosHistory.KEEP_LAST,
        depth,
        QosReliability.RELIABLE,
        QosDurability.TRANSIENT_LOCAL,
        unset,
        unset,
        QosLiveliness.SYSTEM_DEFAULT,
        unset,
        False,
    )


def ros2_frame(name: str, report: dict) -> str:
    """Remove leading slashes: ROS 2 transforms reject such names."""
    stripped = name.lstrip("/")
    if stripped != name:
        report["renamed_frames"][name] = stripped
    return stripped


def convert_message(
    reader: AnyReader, topic: Topic, bag_time: int, raw: bytes, args: argparse.Namespace, report: dict
) -> dict[str, object]:
    """Convert one message, update the statistics and return {output topic: message}."""
    if topic.msgtype in LIVOX:
        message = converters.livox_to_pointcloud2(raw, args.drop_zero_points)
    else:
        message = reader.deserialize(raw, topic.msgtype)
    topic.messages += 1

    if topic.msgtype == TRANSFORMS:
        for transform in message.transforms:
            report["normalized_stamps"] += converters.normalize_stamp(transform.header)
            transform.header.frame_id = ros2_frame(transform.header.frame_id, report)
            transform.child_frame_id = ros2_frame(transform.child_frame_id, report)
            edge = [transform.header.frame_id, transform.child_frame_id]
            if topic.is_static and edge not in report["static_transforms"]:
                report["static_transforms"].append(edge)
        return dict.fromkeys(topic.outputs, message)

    header = message.header
    report["normalized_stamps"] += converters.normalize_stamp(header)
    if topic.msgtype == IMAGE and args.camera_frame_id and not header.frame_id:
        header.frame_id = args.camera_frame_id
    header.frame_id = ros2_frame(header.frame_id, report)
    topic.frame_ids.add(header.frame_id)
    for finding in converters.preflight(topic.name, bag_time, message):
        topic.findings.setdefault(finding["id"], {**finding, "messages": 0})["messages"] += 1
    if message.__msgtype__ == CLOUD:
        report["fixed_frame"] = report["fixed_frame"] or header.frame_id
    if topic.msgtype != IMAGE:
        return dict.fromkeys(topic.outputs, message)

    jpeg = converters.encode_jpeg(message, args.jpeg_quality)
    if topic.messages <= CHECKED_JPEG_FRAMES:
        size = converters.jpeg_size(jpeg)
        if size != (message.width, message.height):
            raise ConversionError(f"JPEG frame has size {size}, expected {message.width}x{message.height}")
        topic.jpeg_check = {"frames": topic.messages, "width": size[0], "height": size[1]}
    return {
        output: jpeg if msgtype == COMPRESSED_IMAGE else message
        for output, msgtype in topic.outputs.items()
    }


def convert(
    reader: AnyReader, topics: list[Topic], args: argparse.Namespace, report: dict, writer: Writer | None
) -> None:
    """Convert all selected messages; without a writer they are only checked."""
    targets = {}
    if writer:
        for topic in topics:
            depth = sum(connection.msgcount for connection in topic.connections)
            qos = [static_transform_qos(depth)] if topic.is_static else []
            for output, msgtype in topic.outputs.items():
                targets[output] = writer.add_connection(
                    output, msgtype, typestore=JAZZY, offered_qos_profiles=qos
                )
    by_connection = {c.id: topic for topic in topics for c in topic.connections}
    for connection, bag_time, raw in selected_messages(reader, topics, args.duration_sec):
        topic = by_connection[connection.id]
        try:
            messages = convert_message(reader, topic, bag_time, raw, args, report)
        except ConversionError as error:
            raise ConversionError(
                f"{topic.name}: {error} (use --topics to leave this topic out)"
            ) from error
        if writer:
            for output, message in messages.items():
                data = JAZZY.serialize_cdr(message, topic.outputs[output])
                writer.write(targets[output], bag_time, data)
    if writer:
        writer.set_custom_data(CONVERTED_MARK, report["source"])
        if report["fixed_frame"]:
            writer.set_custom_data("fixed_frame", report["fixed_frame"])


def partial_folder(output: Path) -> Path:
    """Holds the new bag while it is written, and keeps other runs away from the output."""
    return output.with_name(f".{output.name}.partial")


def backup_folder(output: Path) -> Path:
    """Holds the old bag while it is replaced; deleted only after the new bag is in place."""
    return output.with_name(f".{output.name}.old")


def check_report_path(report: Path, output: Path) -> None:
    """Keep the report away from recordings and converted bags."""
    if report.suffix.lower() != ".json":
        raise ConversionError(f"--report-json needs a .json file, got {report}")
    for folder in (output, partial_folder(output), backup_folder(output)):
        if report.is_relative_to(folder):
            raise ConversionError(f"--report-json cannot write into {folder}")


def write_report(path: Path, report: dict) -> None:
    """Replace the file instead of writing into it, because it can be a hard link to a recording."""
    path.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix=".report-", dir=path.parent) as folder:
        new = Path(folder) / path.name
        new.write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
        new.replace(path)


def check_output(output: Path, overwrite: bool) -> None:
    """Refuse to replace anything except a converted bag, and only when asked to."""
    backup = backup_folder(output)
    if backup.exists():
        raise ConversionError(
            f"{backup} is the old bag of an interrupted run; "
            f"rename it to {output.name} if that is missing, or delete it"
        )
    if not output.exists():
        return
    if not overwrite:
        raise ConversionError(f"{output} already exists; add --overwrite to replace it")
    if not is_converted_bag(output):
        raise ConversionError(f"{output} is not a converted bag, so it is not replaced")


def is_converted_bag(folder: Path) -> bool:
    """Accept only a marked bag that holds exactly the files listed in its metadata."""
    entries = {path.name: path.is_file() for path in folder.iterdir()} if folder.is_dir() else {}
    if "metadata.yaml" not in entries or not all(entries.values()):
        return False
    try:
        with Reader(folder) as bag:
            files = {"metadata.yaml", *(file["path"] for file in bag.storage.files)}
            marks = bag.storage.metadata.custom or {}
            return CONVERTED_MARK in marks and entries.keys() == files
    except ReaderError:
        return False


def restore(backup: Path, output: Path, cause: OSError) -> None:
    try:
        backup.rename(output)
    except OSError as error:
        raise ConversionError(
            f"{cause}; the old bag is safe in {backup}, rename it to {output.name}"
        ) from error


def write_bag(
    reader: AnyReader, topics: list[Topic], args: argparse.Namespace, report: dict, output: Path
) -> None:
    """Write next to the output first, so a failure never leaves or destroys a bag."""
    partial, backup = partial_folder(output), backup_folder(output)
    partial.parent.mkdir(parents=True, exist_ok=True)
    try:
        partial.mkdir()
    except FileExistsError:
        raise ConversionError(
            f"{partial} already exists: another run is writing this bag, or a run was stopped; "
            "delete the folder if no other run is active"
        ) from None
    try:
        check_output(output, args.overwrite)
        with Writer(partial / output.name, version=9, storage_plugin=StoragePlugin.MCAP) as writer:
            convert(reader, topics, args, report, writer)
        # Other programs may have changed the folder during a long conversion.
        check_output(output, args.overwrite)
        replace_bag(partial / output.name, output, backup)
    finally:
        # Other runs can start as soon as this folder is gone, so this must be the last step.
        shutil.rmtree(partial, ignore_errors=True)


def replace_bag(new: Path, output: Path, backup: Path) -> None:
    has_old_bag = output.exists()
    # Moving fails without damage when the old bag is in use; deleting would not.
    if has_old_bag:
        output.rename(backup)
    try:
        new.rename(output)
    except OSError as error:
        if has_old_bag:
            restore(backup, output, error)
        raise
    if has_old_bag:
        shutil.rmtree(backup, ignore_errors=True)
        if backup.exists():
            print(f"{LOG_PREFIX} The new bag is complete, but delete the old one yourself: {backup}")


def finish_report(report: dict, topics: list[Topic]) -> None:
    report["topics"] = [
        {
            "source_topic": topic.name,
            "source_type": topic.msgtype,
            "output_topic": output,
            "output_type": msgtype,
            "messages": topic.messages,
            "frame_ids": sorted(topic.frame_ids),
        }
        for topic in topics
        for output, msgtype in topic.outputs.items()
    ]
    report["preflight_warnings"] = [
        {**finding, "topic_messages": topic.messages}
        for topic in topics
        for finding in topic.findings.values()
    ]
    report["jpeg_checks"] = [
        {"topic": next(iter(topic.outputs)), **topic.jpeg_check} for topic in topics if topic.jpeg_check
    ]


def print_summary(report: dict) -> None:
    for topic in report["topics"]:
        frames = ", ".join(repr(name) for name in topic["frame_ids"])
        print(
            f"  {topic['output_topic']}  {topic['output_type']}  {topic['messages']} messages"
            + (f"  frame_id: {frames}" if frames else "")
        )
    for parent, child in report["static_transforms"]:
        print(f"  static transform: {parent} -> {child}")
    for old, new in report["renamed_frames"].items():
        print(f"  frame {old!r} is written as {new!r}")
    for topic in report["skipped_topics"]:
        print(f"  skipped: {topic['topic']}  {topic['type']} is not supported")
    for warning in report["preflight_warnings"]:
        print(
            f"  {warning['level']} {warning['id']} {warning['topic']}: {warning['detail']} "
            f"({warning['messages']} of {warning['topic_messages']} messages)"
        )


def run(args: argparse.Namespace) -> None:
    source = resolve_dataset(args.src, args.dataset_root)
    if not source.exists():
        raise ConversionError(f"{source} does not exist")
    if not source.is_file() or source.suffix != ".bag":
        raise ConversionError(
            f"{source} is not a ROS 1 .bag file; ROS 2 bags do not need this tool "
            "(use 'ros2 bag convert' to turn .db3 into .mcap)"
        )
    if args.duration_sec is not None and not 0 < args.duration_sec < math.inf:
        raise ConversionError("--duration-sec must be a positive number")
    suffix = "" if args.duration_sec is None else f"_{args.duration_sec:g}s"
    output = resolve_dataset(args.dst or source.stem + suffix, args.dataset_root)
    if args.report_json:
        check_report_path(args.report_json.resolve(), output)

    report = {
        "source": source.name,
        "output": None if args.dry_run else output.name,
        "duration_sec": args.duration_sec,
        "fixed_frame": "",
        "normalized_stamps": 0,
        "renamed_frames": {},
        "static_transforms": [],
    }
    print(f"{LOG_PREFIX} Reading {source}")
    try:
        with AnyReader([source], default_typestore=get_typestore(Stores.ROS1_NOETIC)) as reader:
            topics, report["skipped_topics"] = select_topics(reader, args)
            if args.dry_run:
                convert(reader, topics, args, report, None)
            else:
                write_bag(reader, topics, args, report, output)
    except AnyReaderError as error:
        hint = "; repair it with 'rosbag reindex' from ROS 1" if "not indexed" in str(error) else ""
        raise ConversionError(f"{source.name} cannot be read: {error}{hint}") from error

    finish_report(report, topics)
    print_summary(report)
    if args.report_json:
        write_report(args.report_json, report)
    print(f"{LOG_PREFIX} " + ("Dry run finished; no bag was written" if args.dry_run else f"Wrote {output}"))


def main(argv: list[str] | None = None) -> int:
    try:
        run(parse_args(sys.argv[1:] if argv is None else argv))
    except (ConversionError, WriterError, OSError) as error:
        print(f"{LOG_PREFIX} FAIL: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
