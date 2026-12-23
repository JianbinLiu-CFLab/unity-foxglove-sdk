# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Build small ROS 1 bags and messages for the dataset tool tests."""

from __future__ import annotations

import struct
from pathlib import Path

import numpy as np
from rosbags.highlevel import AnyReader
from rosbags.rosbag1 import Writer
from rosbags.typesys import Stores, get_types_from_msg, get_typestore

SECOND = 10**9
BAG_START = 1_700_000_000 * SECOND
STAMP_SEC = 1_700_000_000
MCAP_MAGIC = b"\x89MCAP0\r\n"

ROS1 = get_typestore(Stores.ROS1_NOETIC)
ROS1.register(
    get_types_from_msg("geometry_msgs/TransformStamped[] transforms", "tf2_msgs/msg/TFMessage")
)
for _driver in ("livox_ros_driver", "livox_ros_driver2"):
    ROS1.register(
        get_types_from_msg(
            "uint32 offset_time\nfloat32 x\nfloat32 y\nfloat32 z\n"
            "uint8 reflectivity\nuint8 tag\nuint8 line",
            f"{_driver}/msg/CustomPoint",
        )
    )
    ROS1.register(
        get_types_from_msg(
            "Header header\nuint64 timebase\nuint32 point_num\nuint8 lidar_id\n"
            "uint8[3] rsvd\nCustomPoint[] points",
            f"{_driver}/msg/CustomMsg",
        )
    )
T = ROS1.types


def header(frame_id: str = "sensor", sec: int = STAMP_SEC, nanosec: int = 0):
    stamp = T["builtin_interfaces/msg/Time"](sec=sec, nanosec=nanosec)
    return T["std_msgs/msg/Header"](seq=0, stamp=stamp, frame_id=frame_id)


def imu(value: float = 0.0, orientation=(0.0, 0.0, 0.0, 1.0), covariance: float = 0.0, **head):
    vector = T["geometry_msgs/msg/Vector3"]
    orientation_covariance = np.zeros(9)
    orientation_covariance[0] = covariance
    return T["sensor_msgs/msg/Imu"](
        header=header(**head),
        orientation=T["geometry_msgs/msg/Quaternion"](*orientation),
        orientation_covariance=orientation_covariance,
        angular_velocity=vector(value, 0.0, 0.0),
        angular_velocity_covariance=np.zeros(9),
        linear_acceleration=vector(0.0, 0.0, 9.8),
        linear_acceleration_covariance=np.zeros(9),
    )


def cloud(points: int = 4, count: int = 1, **head):
    field = T["sensor_msgs/msg/PointField"]
    return T["sensor_msgs/msg/PointCloud2"](
        header=header(**head),
        height=1,
        width=points,
        fields=[field(name=n, offset=o, datatype=7, count=count) for n, o in zip("xyz", (0, 4, 8))],
        is_bigendian=False,
        point_step=12,
        row_step=12 * points,
        data=np.arange(12 * points, dtype=np.uint8),
        is_dense=True,
    )


def image(pixels: np.ndarray, encoding: str, padding: int = 0, **head):
    """Build an image; pixels is height x width x channels, padding is bytes per row."""
    height, width, channels = pixels.shape
    rows = np.full((height, width * channels + padding), 255, np.uint8)
    rows[:, : width * channels] = pixels.reshape(height, -1)
    return T["sensor_msgs/msg/Image"](
        header=header(**head),
        height=height,
        width=width,
        encoding=encoding,
        is_bigendian=0,
        step=rows.shape[1],
        data=rows.reshape(-1),
    )


def red(channels_order: str = "rgb", size: tuple[int, int] = (16, 24)) -> np.ndarray:
    pixels = np.zeros((*size, 3), np.uint8)
    pixels[:, :, channels_order.index("r")] = 255
    return pixels


def livox(points, driver: str = "livox_ros_driver", point_num: int | None = None, **head):
    """Build a Livox message; each point is (offset_time, x, y, z, reflectivity, tag, line)."""
    point = T[f"{driver}/msg/CustomPoint"]
    return T[f"{driver}/msg/CustomMsg"](
        header=header(**head),
        timebase=123,
        point_num=len(points) if point_num is None else point_num,
        lidar_id=1,
        rsvd=np.zeros(3, np.uint8),
        points=[point(*values) for values in points],
    )


def static_transform(parent: str, child: str, nanosec: int = 0):
    vector, quaternion = T["geometry_msgs/msg/Vector3"], T["geometry_msgs/msg/Quaternion"]
    transform = T["geometry_msgs/msg/Transform"](vector(1.0, 2.0, 3.0), quaternion(0.0, 0.0, 0.0, 1.0))
    return T["tf2_msgs/msg/TFMessage"](
        transforms=[
            T["geometry_msgs/msg/TransformStamped"](
                header=header(parent, nanosec=nanosec), child_frame_id=child, transform=transform
            )
        ]
    )


def raw(message) -> bytes:
    return bytes(ROS1.serialize_ros1(message, message.__msgtype__))


def write_bag(path: Path, events) -> Path:
    """Write (topic, seconds after BAG_START, message[, publisher]) events in the given order."""
    path.unlink(missing_ok=True)
    connections = {}
    with Writer(path) as writer:
        for topic, seconds, message, *publisher in events:
            key = (topic, *publisher)
            if key not in connections:
                connections[key] = writer.add_connection(
                    topic, message.__msgtype__, typestore=ROS1, callerid="/".join(publisher) or None
                )
            writer.write(connections[key], BAG_START + round(seconds * SECOND), raw(message))
    return path


def read_bag(path: Path) -> list[tuple[str, float, object]]:
    """Read a converted bag as (topic, seconds after BAG_START, message)."""
    with AnyReader([path]) as reader:
        return [
            (c.topic, (time - BAG_START) / SECOND, reader.deserialize(data, c.msgtype))
            for c, time, data in reader.messages()
        ]


def stored_times(path: Path) -> list[float]:
    """Return message times in file order; the rosbags reader would sort them."""

    def records(data: bytes, offset: int = 0):
        while offset + 9 <= len(data):
            opcode, size = struct.unpack_from("<BQ", data, offset)
            offset += 9
            yield opcode, data[offset : offset + size]
            offset += size

    times = []
    data = next(path.glob("*.mcap")).read_bytes()
    for opcode, content in records(data[: -len(MCAP_MAGIC)], len(MCAP_MAGIC)):
        if opcode == 0x06:
            (name_length,) = struct.unpack_from("<I", content, 28)
            assert name_length == 0, "converted bags are expected to be uncompressed"
            for inner, message in records(content[40:]):
                if inner == 0x05:
                    times.append((struct.unpack_from("<Q", message, 6)[0] - BAG_START) / SECOND)
    return times
