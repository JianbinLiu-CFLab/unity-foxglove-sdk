"""Independent pure-stdlib OMG XCDR1 little-endian recomputation verifier for payload.cdr vectors."""

from __future__ import annotations

import math
import struct
from typing import Any


class _Xcdr1Writer:
    """Minimal OMG XCDR1 plain little-endian writer aligned from byte offset 4."""

    def __init__(self) -> None:
        """Initialize the buffer with the RTPS CDR_LE encapsulation header."""
        self.buf = bytearray(b"\x00\x01\x00\x00")

    def align(self, alignment: int) -> None:
        """Pad with zero bytes so offset relative to byte 4 is a multiple of alignment."""
        relative = (len(self.buf) - 4) % alignment
        if relative:
            self.buf.extend(b"\x00" * (alignment - relative))

    def write_bool(self, value: bool) -> None:
        """Write a bool as 1 or 0."""
        self.write_u8(1 if value else 0)

    def write_u8(self, value: int) -> None:
        """Write an unsigned 8-bit integer."""
        if not (0 <= value <= 0xFF):
            raise ValueError(f"uint8 out of range: {value}")
        self.buf.append(value)

    def write_i16(self, value: int) -> None:
        """Write a little-endian signed 16-bit integer aligned to 2 bytes."""
        self.align(2)
        self.buf.extend(struct.pack("<h", value))

    def write_u16(self, value: int) -> None:
        """Write a little-endian unsigned 16-bit integer aligned to 2 bytes."""
        self.align(2)
        self.buf.extend(struct.pack("<H", value))

    def write_i32(self, value: int) -> None:
        """Write a little-endian signed 32-bit integer aligned to 4 bytes."""
        self.align(4)
        self.buf.extend(struct.pack("<i", value))

    def write_u32(self, value: int) -> None:
        """Write a little-endian unsigned 32-bit integer aligned to 4 bytes."""
        self.align(4)
        self.buf.extend(struct.pack("<I", value))

    def write_i64(self, value: int) -> None:
        """Write a little-endian signed 64-bit integer aligned to 8 bytes."""
        self.align(8)
        self.buf.extend(struct.pack("<q", value))

    def write_u64(self, value: int) -> None:
        """Write a little-endian unsigned 64-bit integer aligned to 8 bytes."""
        self.align(8)
        self.buf.extend(struct.pack("<Q", value))

    def write_f32(self, value: float) -> None:
        """Write a little-endian IEEE-754 binary32 aligned to 4 bytes."""
        self.align(4)
        self.buf.extend(struct.pack("<f", value))

    def write_f64(self, value: float) -> None:
        """Write a little-endian IEEE-754 binary64 aligned to 8 bytes."""
        self.align(8)
        self.buf.extend(struct.pack("<d", value))

    def write_string(self, value: str) -> None:
        """Write a UTF-8 string prefixed by its NUL-inclusive byte length."""
        raw = value.encode("utf-8", errors="strict") + b"\x00"
        self.write_u32(len(raw))
        self.buf.extend(raw)

    def write_bytes(self, raw: bytes) -> None:
        """Write a uint8 sequence prefixed by its byte length."""
        self.write_u32(len(raw))
        self.buf.extend(raw)

    def write_time(self, unix_ns: int) -> None:
        """Write builtin_interfaces/Time from Unix nanoseconds."""
        sec = unix_ns // 1_000_000_000
        nsec = unix_ns % 1_000_000_000
        self.write_i32(sec)
        self.write_u32(nsec)

    def write_vec3(self, xyz: list[Any]) -> None:
        """Write three float64 coordinates."""
        self.write_f64(_parse_float(xyz[0]))
        self.write_f64(_parse_float(xyz[1]))
        self.write_f64(_parse_float(xyz[2]))

    def write_quat(self, xyzw: list[Any]) -> None:
        """Write four float64 quaternion components."""
        self.write_f64(_parse_float(xyzw[0]))
        self.write_f64(_parse_float(xyzw[1]))
        self.write_f64(_parse_float(xyzw[2]))
        self.write_f64(_parse_float(xyzw[3]))

    def write_identity_pose(self) -> None:
        """Write an identity geometry_msgs/Pose."""
        self.write_vec3([0.0, 0.0, 0.0])
        self.write_quat([0.0, 0.0, 0.0, 1.0])

    def write_f64_seq(self, values: list[Any]) -> None:
        """Write a length-prefixed sequence of float64 values."""
        self.write_u32(len(values))
        for value in values:
            self.write_f64(_parse_float(value))

    def write_f64_fixed(self, values: list[Any], expected: int) -> None:
        """Write a fixed-length array of float64 values."""
        if len(values) != expected:
            raise ValueError(f"expected {expected} float64 values, got {len(values)}")
        for value in values:
            self.write_f64(_parse_float(value))


def _parse_float(raw: Any) -> float:
    """Parse a finite JSON float or '-0.0'/'+'/'-' infinity string marker."""
    if isinstance(raw, (int, float)) and not isinstance(raw, bool):
        val = float(raw)
    elif isinstance(raw, str):
        lowered = raw.lower()
        if lowered == "-0.0":
            return -0.0
        if lowered in {"+inf", "inf", "+infinity", "infinity"}:
            return math.inf
        if lowered in {"-inf", "-infinity"}:
            return -math.inf
        raise ValueError(f"unsupported CDR float marker {raw!r}")
    else:
        raise ValueError(f"unsupported CDR float value {raw!r}")
    if math.isnan(val):
        raise ValueError("NaN is forbidden in CDR bytes vectors")
    return val


def _encode_primitives(ops: list[dict[str, Any]]) -> bytes:
    """Encode an ordered list of primitive XCDR1 operations."""
    writer = _Xcdr1Writer()
    for op in ops:
        otype = op["type"]
        val = op["value"]
        if otype == "bool":
            writer.write_bool(bool(val))
        elif otype == "uint8":
            writer.write_u8(int(val))
        elif otype == "int16":
            writer.write_i16(int(val))
        elif otype == "uint16":
            writer.write_u16(int(val))
        elif otype == "int32":
            writer.write_i32(int(val))
        elif otype == "uint32":
            writer.write_u32(int(val))
        elif otype == "i64":
            if not isinstance(val, str):
                raise ValueError("i64 must be a base-10 string")
            writer.write_i64(int(val, 10))
        elif otype == "u64":
            if not isinstance(val, str):
                raise ValueError("u64 must be a base-10 string")
            writer.write_u64(int(val, 10))
        elif otype == "float32":
            writer.write_f32(_parse_float(val))
        elif otype == "float64":
            writer.write_f64(_parse_float(val))
        elif otype == "string":
            writer.write_string(str(val))
        else:
            raise ValueError(f"unsupported CDR primitive op {otype!r}")
    return bytes(writer.buf)


def _encode_ros2_message(inp: dict[str, Any]) -> bytes:
    """Encode one supported ROS 2 message vector into XCDR1 little-endian bytes."""
    writer = _Xcdr1Writer()
    schema = inp["schemaName"]
    sample_ns = int(inp["sampleTimeNs"], 10)
    if schema == "foxglove_msgs/msg/FrameTransform":
        writer.write_time(sample_ns)
        writer.write_string(inp["parentFrameId"])
        writer.write_string(inp["childFrameId"])
        writer.write_vec3(inp["translation"])
        writer.write_quat(inp["rotationXyzw"])
    elif schema == "foxglove_msgs/msg/SceneUpdate":
        writer.write_u32(0)
        writer.write_u32(1)
        writer.write_time(sample_ns)
        writer.write_string(inp["frameId"])
        writer.write_string(inp["entityId"])
        writer.write_i32(0)
        writer.write_u32(0)
        writer.write_bool(False)
        writer.write_u32(0)
        writer.write_u32(0)
        writer.write_u32(1)
        writer.write_identity_pose()
        writer.write_vec3(inp["cubeSize"])
        for channel in inp["cubeColorRgba"]:
            writer.write_f64(_parse_float(channel))
        for _ in range(6):
            writer.write_u32(0)
    elif schema == "foxglove_msgs/msg/CompressedImage":
        writer.write_time(sample_ns)
        writer.write_string(inp["frameId"])
        writer.write_bytes(bytes.fromhex(inp["dataHex"]))
        writer.write_string(inp["format"])
    elif schema == "foxglove_msgs/msg/CameraCalibration":
        writer.write_time(sample_ns)
        writer.write_string(inp["frameId"])
        writer.write_u32(int(inp["width"]))
        writer.write_u32(int(inp["height"]))
        writer.write_string(inp["distortionModel"])
        writer.write_f64_seq(inp["d"])
        writer.write_f64_fixed(inp["k"], 9)
        writer.write_f64_fixed(inp["r"], 9)
        writer.write_f64_fixed(inp["p"], 12)
    elif schema == "sensor_msgs/msg/CompressedImage":
        writer.write_time(sample_ns)
        writer.write_string(inp["frameId"])
        writer.write_string(inp["format"])
        writer.write_bytes(bytes.fromhex(inp["dataHex"]))
    elif schema == "sensor_msgs/msg/CameraInfo":
        writer.write_time(sample_ns)
        writer.write_string(inp["frameId"])
        writer.write_u32(int(inp["height"]))
        writer.write_u32(int(inp["width"]))
        writer.write_string(inp["distortionModel"])
        writer.write_f64_seq(inp["d"])
        writer.write_f64_fixed(inp["k"], 9)
        writer.write_f64_fixed(inp["r"], 9)
        writer.write_f64_fixed(inp["p"], 12)
        for _ in range(6):
            writer.write_u32(0)
        writer.write_bool(False)
    elif schema == "foxglove_msgs/msg/LaserScan":
        writer.write_time(sample_ns)
        writer.write_string(inp["frameId"])
        writer.write_identity_pose()
        writer.write_f64(_parse_float(inp["startAngle"]))
        writer.write_f64(_parse_float(inp["endAngle"]))
        writer.write_f64_seq(inp["ranges"])
        writer.write_f64_seq(inp["intensities"])
    elif schema in {"foxglove_msgs/msg/PointCloud", "sensor_msgs/msg/PointCloud2"}:
        points = inp["points"]
        packed = b"".join(struct.pack("<4f", *[_parse_float(v) for v in pt]) for pt in points)
        fields = [("x", 0, 7), ("y", 4, 7), ("z", 8, 7), ("intensity", 12, 7)]
        writer.write_time(sample_ns)
        writer.write_string(inp["frameId"])
        if schema == "foxglove_msgs/msg/PointCloud":
            writer.write_identity_pose()
            writer.write_u32(16)
            writer.write_u32(len(fields))
            for name, offset, datatype in fields:
                writer.write_string(name)
                writer.write_u32(offset)
                writer.write_u8(datatype)
            writer.write_bytes(packed)
        else:
            writer.write_u32(1)
            writer.write_u32(len(points))
            writer.write_u32(len(fields))
            for name, offset, datatype in fields:
                writer.write_string(name)
                writer.write_u32(offset)
                writer.write_u8(datatype)
                writer.write_u32(1)
            writer.write_bool(False)
            writer.write_u32(16)
            writer.write_u32(16 * len(points))
            writer.write_bytes(packed)
            writer.write_bool(True)
    elif schema == "foxglove_msgs/msg/CompressedPointCloud":
        writer.write_time(sample_ns)
        writer.write_string(inp["frameId"])
        writer.write_identity_pose()
        writer.write_bytes(bytes.fromhex(inp["dataHex"]))
        writer.write_string(inp["format"])
    else:
        raise ValueError(f"unsupported ROS 2 CDR schema {schema!r}")
    return bytes(writer.buf)


def verify_cdr_payload_vector(vector: dict[str, Any]) -> list[str]:
    """Verify one payload.cdr bytes vector by independent XCDR1 recomputation."""
    vid = vector["id"]
    if vector["level"] != "bytes":
        return [f"{vid}: payload.cdr only supports level 'bytes', got {vector['level']!r}"]
    inp = vector["input"]
    kind = inp["kind"]
    if kind == "primitives":
        actual = _encode_primitives(inp["ops"])
    elif kind == "ros2-message":
        actual = _encode_ros2_message(inp)
    else:
        return [f"{vid}: unsupported payload.cdr input kind {kind!r}"]
    actual_hex = actual.hex()
    expected_hex = vector["expected"]["hex"]
    if actual_hex != expected_hex:
        return [f"{vid}: cdr bytes mismatch: expected {expected_hex}, got {actual_hex}"]
    return []
