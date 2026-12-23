# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Message conversions and dataset checks that rosbags does not provide."""

from __future__ import annotations

import io
import struct

import numpy as np
from PIL import Image
from rosbags.typesys import Stores, get_typestore

CLOUD = "sensor_msgs/msg/PointCloud2"
COMPRESSED_IMAGE = "sensor_msgs/msg/CompressedImage"
IMAGE = "sensor_msgs/msg/Image"
IMU = "sensor_msgs/msg/Imu"

NANOSECONDS = 10**9
CLOCK_OFFSET_LIMIT = 86_400 * NANOSECONDS
# Limits of the Unity PointCloud2 bridge and its PointCloud2InboundMapper.
UNITY_MAX_FRAME_BYTES = 4 * 1024 * 1024
UNITY_MAX_FIELDS = 128
UNITY_MAX_FIELD_NAME_BYTES = 256
UNITY_MAX_FIELD_METADATA_BYTES = 16 * 1024
UNITY_MAX_PADDED_ROWS = 1_048_576

JAZZY = get_typestore(Stores.ROS2_JAZZY)
_TYPES = JAZZY.types

_LIVOX_POINT = np.dtype(
    [
        ("t", "<u4"),
        ("x", "<f4"),
        ("y", "<f4"),
        ("z", "<f4"),
        ("reflectivity", "u1"),
        ("tag", "u1"),
        ("line", "u1"),
    ]
)
_CLOUD_FIELDS = (
    ("x", 0, 7),
    ("y", 4, 7),
    ("z", 8, 7),
    ("intensity", 12, 7),
    ("t", 16, 6),
    ("reflectivity", 20, 2),
    ("tag", 21, 2),
    ("line", 22, 2),
)
_NUMPY_FORMATS = {2: "u1", 6: "<u4", 7: "<f4"}
_CLOUD_POINT = np.dtype(
    {
        "names": [name for name, _, _ in _CLOUD_FIELDS],
        "formats": [_NUMPY_FORMATS[datatype] for _, _, datatype in _CLOUD_FIELDS],
        "offsets": [offset for _, offset, _ in _CLOUD_FIELDS],
        "itemsize": 24,
    }
)
_FIELD_WIDTHS = {1: 1, 2: 1, 3: 2, 4: 2, 5: 4, 6: 4, 7: 4, 8: 8}

# ROS encoding: (Pillow mode, order of the stored bytes)
_IMAGE_MODES = {"rgb8": ("RGB", "RGB"), "bgr8": ("RGB", "BGR"), "mono8": ("L", "L")}


class ConversionError(Exception):
    """A bag or message that cannot be converted safely."""


def livox_to_pointcloud2(raw: bytes, drop_zero_points: bool = False):
    """Convert a serialized ROS 1 Livox CustomMsg (driver v1 or v2) to PointCloud2.

    The raw bytes are parsed directly because rosbags creates one Python object per point.
    """
    try:
        sec, nanosec, name_length = struct.unpack_from("<4xiII", raw)
        offset = 16 + name_length
        frame_id = raw[16:offset].decode()
        point_num, count = struct.unpack_from("<8xI4xI", raw, offset)
    except (struct.error, UnicodeDecodeError) as error:
        raise ConversionError(f"Livox message header is damaged: {error}") from error
    offset += 20
    if point_num != count or len(raw) != offset + count * _LIVOX_POINT.itemsize:
        raise ConversionError(
            f"Livox message is inconsistent: point_num={point_num}, points={count}, bytes={len(raw)}"
        )

    source = np.frombuffer(raw[offset:], _LIVOX_POINT)
    if drop_zero_points:
        xyz = np.stack([source["x"], source["y"], source["z"]])
        source = source[np.isfinite(xyz).all(axis=0) & (xyz != 0).any(axis=0)]
    points = np.zeros(len(source), _CLOUD_POINT)
    for name in _LIVOX_POINT.names:
        points[name] = source[name]
    points["intensity"] = source["reflectivity"]

    stamp = _TYPES["builtin_interfaces/msg/Time"](sec=sec, nanosec=nanosec)
    field = _TYPES["sensor_msgs/msg/PointField"]
    return _TYPES[CLOUD](
        header=_TYPES["std_msgs/msg/Header"](stamp=stamp, frame_id=frame_id),
        height=1,
        width=len(points),
        fields=[field(name=n, offset=o, datatype=d, count=1) for n, o, d in _CLOUD_FIELDS],
        is_bigendian=False,
        point_step=_CLOUD_POINT.itemsize,
        row_step=points.nbytes,
        data=np.frombuffer(points.tobytes(), np.uint8),
        is_dense=drop_zero_points,
    )


def encode_jpeg(image, quality: int):
    """Encode a raw rgb8, bgr8 or mono8 Image as a JPEG CompressedImage."""
    if image.encoding not in _IMAGE_MODES:
        raise ConversionError(
            f"image encoding {image.encoding!r} is not supported; "
            f"supported encodings: {', '.join(_IMAGE_MODES)}"
        )
    mode, stored = _IMAGE_MODES[image.encoding]
    row_bytes = image.width * len(mode)
    if (
        not (row_bytes and image.height)
        or image.step < row_bytes
        or len(image.data) != image.step * image.height
    ):
        raise ConversionError(
            f"image size is inconsistent: {image.width}x{image.height} {image.encoding}, "
            f"step={image.step}, bytes={len(image.data)}"
        )
    size, jpeg = (image.width, image.height), io.BytesIO()
    try:
        pixels = Image.frombuffer(mode, size, image.data, "raw", stored, image.step, 1)
        pixels.save(jpeg, "JPEG", quality=quality)
    except (OSError, ValueError) as error:
        raise ConversionError(f"the image cannot be stored as JPEG: {error}") from error
    data = np.frombuffer(jpeg.getvalue(), np.uint8)
    return _TYPES[COMPRESSED_IMAGE](header=image.header, format="jpeg", data=data)


def jpeg_size(message) -> tuple[int, int]:
    """Decode a JPEG CompressedImage and return its width and height."""
    try:
        with Image.open(io.BytesIO(message.data)) as decoded:
            decoded.load()
            return decoded.size
    except (OSError, Image.DecompressionBombError) as error:
        raise ConversionError(f"a written JPEG frame cannot be decoded: {error}") from error


def normalize_stamp(header) -> bool:
    """Carry nanoseconds beyond one second into seconds; return whether that was needed."""
    stamp = header.stamp
    if stamp.nanosec < NANOSECONDS:
        return False
    stamp.sec += stamp.nanosec // NANOSECONDS
    stamp.nanosec %= NANOSECONDS
    return True


def preflight(topic: str, bag_time: int, message) -> list[dict[str, str]]:
    """Report properties of one message that matter to RViz2 or Unity.

    Pass a Livox message after its conversion to PointCloud2 and an Image before JPEG encoding.
    """
    findings = []

    def add(finding_id: str, level: str, detail: str) -> None:
        findings.append({"id": finding_id, "level": level, "topic": topic, "detail": detail})

    if message.__msgtype__ == IMAGE:
        add("RAW_IMAGE_TO_COMPRESSED", "INFO", f"{message.encoding} image is written as JPEG")
    if not message.header.frame_id:
        add("EMPTY_FRAME_ID", "WARN", "header.frame_id is empty")
    if message.__msgtype__ == IMU:
        q = message.orientation
        norm = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w
        if norm < 1e-12 and message.orientation_covariance[0] >= 0:
            add(
                "ZERO_IMU_ORIENTATION_WITH_ZERO_COV",
                "WARN",
                "orientation is all zero but marked available; check its length before using it",
            )
    stamp = message.header.stamp
    offset = bag_time - (stamp.sec * NANOSECONDS + stamp.nanosec)
    if abs(offset) > CLOCK_OFFSET_LIMIT:
        add(
            "HEADER_VS_BAG_CLOCK_OFFSET",
            "INFO",
            f"header.stamp and bag time differ by {abs(offset) / NANOSECONDS:.0f} s; both are kept",
        )
    if message.__msgtype__ == CLOUD and (problem := _unity_cloud_problem(message)):
        add("POINTCLOUD2_INBOUND_INCOMPATIBLE", "WARN", f"Unity will reject this cloud: {problem}")
    return findings


def _unity_cloud_problem(cloud) -> str | None:
    """Return the first rule of the Unity PointCloud2 bridge that this cloud breaks."""
    if len(cloud.fields) > UNITY_MAX_FIELDS:
        return f"{len(cloud.fields)} fields exceed the limit of {UNITY_MAX_FIELDS}"
    metadata_bytes = 0
    for field in cloud.fields:
        name_bytes = len(field.name.encode())
        if name_bytes > UNITY_MAX_FIELD_NAME_BYTES:
            return f"a field name has more than {UNITY_MAX_FIELD_NAME_BYTES} bytes"
        metadata_bytes += name_bytes + 16
        if metadata_bytes > UNITY_MAX_FIELD_METADATA_BYTES:
            return f"field descriptions exceed {UNITY_MAX_FIELD_METADATA_BYTES} bytes"
        if field.count != 1:
            return f"field {field.name!r} has count {field.count}"
        width = _FIELD_WIDTHS.get(field.datatype)
        if width is None:
            return f"field {field.name!r} has unknown datatype {field.datatype}"
        if field.offset + width > cloud.point_step:
            return f"field {field.name!r} ends after point_step {cloud.point_step}"
    if cloud.is_bigendian:
        return "data is big-endian"
    if not (cloud.height and cloud.width and cloud.point_step):
        return "cloud is empty"
    if cloud.row_step < cloud.width * cloud.point_step:
        return "row_step is smaller than width * point_step"
    if cloud.row_step > cloud.width * cloud.point_step and cloud.height > UNITY_MAX_PADDED_ROWS:
        return f"{cloud.height} padded rows exceed the limit of {UNITY_MAX_PADDED_ROWS}"
    if len(cloud.data) != cloud.height * cloud.row_step:
        return "data length is not height * row_step"
    if len(cloud.data) > UNITY_MAX_FRAME_BYTES:
        return f"{len(cloud.data)} bytes exceed the default 4 MiB frame limit"
    if cloud.header.stamp.sec < 0:
        return "header.stamp is negative"
    return None
