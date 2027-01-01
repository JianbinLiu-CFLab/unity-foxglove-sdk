"""Independent pure-stdlib recomputation verifiers for MessagePack, JSON, and Protobuf payload vectors."""

from __future__ import annotations

import json
import math
import struct
from typing import Any


def _parse_float_token(raw: Any, label: str) -> float:
    """Parse a JSON float value or special string marker ('-0.0', '+inf', '-inf', 'nan')."""
    if isinstance(raw, (int, float)) and not isinstance(raw, bool):
        return float(raw)
    if isinstance(raw, str):
        lowered = raw.lower()
        if lowered == "-0.0":
            return -0.0
        if lowered in {"+inf", "inf", "+infinity", "infinity"}:
            return math.inf
        if lowered in {"-inf", "-infinity"}:
            return -math.inf
        if lowered in {"nan", "+nan", "-nan"}:
            return math.nan
    raise ValueError(f"{label}: unsupported float value {raw!r}")


def _encode_msgpack_uint(value: int) -> bytes:
    """Encode a non-negative integer using the shortest MessagePack unsigned format."""
    if value < 0 or value > 0xFFFFFFFFFFFFFFFF:
        raise ValueError(f"uint64 out of range: {value}")
    if value <= 0x7F:
        return bytes([value])
    if value <= 0xFF:
        return bytes([0xCC, value])
    if value <= 0xFFFF:
        return bytes([0xCD]) + struct.pack(">H", value)
    if value <= 0xFFFFFFFF:
        return bytes([0xCE]) + struct.pack(">I", value)
    return bytes([0xCF]) + struct.pack(">Q", value)


def _encode_msgpack_int(value: int) -> bytes:
    """Encode a signed integer using unsigned encoding when non-negative and shortest signed otherwise."""
    if value >= 0:
        return _encode_msgpack_uint(value)
    if value >= -32:
        return bytes([0xE0 | (value + 32)])
    if value >= -128:
        return bytes([0xD0]) + struct.pack(">b", value)
    if value >= -32768:
        return bytes([0xD1]) + struct.pack(">h", value)
    if value >= -2147483648:
        return bytes([0xD2]) + struct.pack(">i", value)
    if value >= -9223372036854775808:
        return bytes([0xD3]) + struct.pack(">q", value)
    raise ValueError(f"int64 out of range: {value}")


def _encode_msgpack_str(value: str) -> bytes:
    """Encode a UTF-8 string using the shortest MessagePack string header."""
    raw = value.encode("utf-8", errors="strict")
    length = len(raw)
    if length <= 31:
        return bytes([0xA0 | length]) + raw
    if length <= 0xFF:
        return bytes([0xD9, length]) + raw
    if length <= 0xFFFF:
        return bytes([0xDA]) + struct.pack(">H", length) + raw
    return bytes([0xDB]) + struct.pack(">I", length) + raw


def _encode_msgpack_bin(raw: bytes) -> bytes:
    """Encode raw bytes using the shortest MessagePack binary header."""
    length = len(raw)
    if length <= 0xFF:
        return bytes([0xC4, length]) + raw
    if length <= 0xFFFF:
        return bytes([0xC5]) + struct.pack(">H", length) + raw
    return bytes([0xC6]) + struct.pack(">I", length) + raw


def _encode_msgpack_array_header(count: int) -> bytes:
    """Encode an array header using the shortest MessagePack format."""
    if count <= 15:
        return bytes([0x90 | count])
    if count <= 0xFFFF:
        return bytes([0xDC]) + struct.pack(">H", count)
    return bytes([0xDD]) + struct.pack(">I", count)


def _encode_msgpack_map_header(count: int) -> bytes:
    """Encode a map header using the shortest MessagePack format."""
    if count <= 15:
        return bytes([0x80 | count])
    if count <= 0xFFFF:
        return bytes([0xDE]) + struct.pack(">H", count)
    return bytes([0xDF]) + struct.pack(">I", count)


def _encode_msgpack_value(node: dict[str, Any]) -> bytes:
    """Encode one typed vector node into canonical MessagePack bytes."""
    kind = node["type"]
    if kind == "nil":
        return b"\xC0"
    if kind == "bool":
        return b"\xC3" if node["value"] else b"\xC2"
    if kind == "int32":
        return _encode_msgpack_int(int(node["value"]))
    if kind == "i64":
        raw = node["value"]
        if not isinstance(raw, str):
            raise ValueError("i64 value must be a base-10 string")
        return _encode_msgpack_int(int(raw, 10))
    if kind == "u64":
        raw = node["value"]
        if not isinstance(raw, str):
            raise ValueError("u64 value must be a base-10 string")
        return _encode_msgpack_uint(int(raw, 10))
    if kind == "float32":
        value = _parse_float_token(node["value"], "float32")
        if math.isnan(value):
            raise ValueError("NaN is forbidden in MessagePack bytes encoding")
        return b"\xCA" + struct.pack(">f", value)
    if kind == "float64":
        value = _parse_float_token(node["value"], "float64")
        if math.isnan(value):
            raise ValueError("NaN is forbidden in MessagePack bytes encoding")
        return b"\xCB" + struct.pack(">d", value)
    if kind == "string":
        return _encode_msgpack_str(node["value"])
    if kind == "bin":
        return _encode_msgpack_bin(bytes.fromhex(node["hex"]))
    if kind == "array":
        items = [_encode_msgpack_value(item) for item in node["items"]]
        return _encode_msgpack_array_header(len(items)) + b"".join(items)
    if kind == "map":
        entries = sorted(node["entries"], key=lambda e: e["key"].encode("utf-16-be"))
        encoded = [_encode_msgpack_str(e["key"]) + _encode_msgpack_value(e["value"]) for e in entries]
        return _encode_msgpack_map_header(len(entries)) + b"".join(encoded)
    if kind == "vector2":
        return _encode_msgpack_map_header(2) + _encode_msgpack_str("x") + b"\xCA" + struct.pack(">f", node["x"]) + _encode_msgpack_str("y") + b"\xCA" + struct.pack(">f", node["y"])
    if kind == "vector3":
        return (
            _encode_msgpack_map_header(3)
            + _encode_msgpack_str("x") + b"\xCA" + struct.pack(">f", node["x"])
            + _encode_msgpack_str("y") + b"\xCA" + struct.pack(">f", node["y"])
            + _encode_msgpack_str("z") + b"\xCA" + struct.pack(">f", node["z"])
        )
    if kind == "quaternion":
        return (
            _encode_msgpack_map_header(4)
            + _encode_msgpack_str("x") + b"\xCA" + struct.pack(">f", node["x"])
            + _encode_msgpack_str("y") + b"\xCA" + struct.pack(">f", node["y"])
            + _encode_msgpack_str("z") + b"\xCA" + struct.pack(">f", node["z"])
            + _encode_msgpack_str("w") + b"\xCA" + struct.pack(">f", node["w"])
        )
    if kind == "color":
        return (
            _encode_msgpack_map_header(4)
            + _encode_msgpack_str("r") + b"\xCA" + struct.pack(">f", node["r"])
            + _encode_msgpack_str("g") + b"\xCA" + struct.pack(">f", node["g"])
            + _encode_msgpack_str("b") + b"\xCA" + struct.pack(">f", node["b"])
            + _encode_msgpack_str("a") + b"\xCA" + struct.pack(">f", node["a"])
        )
    raise ValueError(f"unsupported MessagePack node type {kind!r}")


def verify_msgpack_payload_vector(vector: dict[str, Any]) -> list[str]:
    """Verify one payload.msgpack bytes or decoded NaN vector."""
    vid = vector["id"]
    level = vector["level"]
    inp = vector["input"]
    exp = vector["expected"]
    kind = inp["kind"]

    if level == "bytes":
        if kind == "topic-map":
            entries = sorted(inp["entries"], key=lambda e: e["key"].encode("utf-16-be"))
            actual = _encode_msgpack_map_header(len(entries)) + b"".join(
                _encode_msgpack_str(e["key"]) + _encode_msgpack_value(e["value"]) for e in entries
            )
        elif kind == "value":
            actual = _encode_msgpack_value(inp["value"])
        else:
            return [f"{vid}: unsupported msgpack bytes input kind {kind!r}"]
        actual_hex = actual.hex()
        expected_hex = exp["hex"]
        if actual_hex != expected_hex:
            return [f"{vid}: msgpack bytes mismatch: expected {expected_hex}, got {actual_hex}"]
        return []

    if level == "decoded" and kind == "nan-map":
        if len(inp["entries"]) != len(exp["entries"]):
            return [f"{vid}: nan-map entry count mismatch"]
        for in_e, exp_e in zip(inp["entries"], exp["entries"]):
            val = _parse_float_token(in_e["value"], f"{vid}.{in_e['key']}")
            exp_val = _parse_float_token(exp_e["value"], f"{vid}.expected.{exp_e['key']}")
            if in_e["key"] != exp_e["key"] or in_e["type"] != exp_e["type"] or not (math.isnan(val) and math.isnan(exp_val)):
                return [f"{vid}: nan-map entry mismatch for {in_e['key']}"]
            if in_e["type"] == "float32":
                encoded = b"\xCA" + struct.pack(">f", val)
                decoded = struct.unpack(">f", encoded[1:])[0]
            elif in_e["type"] == "float64":
                encoded = b"\xCB" + struct.pack(">d", val)
                decoded = struct.unpack(">d", encoded[1:])[0]
            else:
                return [f"{vid}: unsupported nan-map type {in_e['type']!r}"]
            if not math.isnan(decoded):
                return [f"{vid}: decoded value for {in_e['key']} is not NaN"]
        return []

    return [f"{vid}: unsupported payload.msgpack level/kind {level!r}/{kind!r}"]


def _json_equal_number(a: float, b: float, width: str) -> bool:
    """Compare two finite floats at their declared IEEE-754 width, treating -0 == 0."""
    if width == "float32":
        fa = struct.unpack(">f", struct.pack(">f", a))[0]
        fb = struct.unpack(">f", struct.pack(">f", b))[0]
        return fa == fb
    if width == "float64":
        return float(a) == float(b)
    raise ValueError(f"unsupported float width {width!r}")


def verify_json_payload_vector(vector: dict[str, Any]) -> list[str]:
    """Verify one payload.json decoded or reject vector."""
    vid = vector["id"]
    level = vector["level"]
    inp = vector["input"]
    exp = vector["expected"]
    kind = inp["kind"]

    if level == "decoded":
        if kind == "scalar":
            ftype = inp["type"]
            if ftype in {"float32", "float64"}:
                if exp["type"] != ftype or not _json_equal_number(inp["value"], exp["value"], ftype):
                    return [f"{vid}: float value mismatch"]
                for candidate in inp.get("wireCandidates", []):
                    parsed = json.loads(candidate)
                    if not _json_equal_number(parsed[inp["field"]], exp["value"], ftype):
                        return [f"{vid}: wireCandidate {candidate!r} does not decode to expected {ftype}"]
                return []
            if ftype == "string":
                encoded = json.dumps({inp["field"]: inp["value"]}, ensure_ascii=True)
                parsed = json.loads(encoded)
                if parsed[inp["field"]] != exp["value"]:
                    return [f"{vid}: string round-trip mismatch"]
                return []
            return [f"{vid}: unsupported scalar type {ftype!r}"]
        if kind == "negative-zero":
            for candidate in inp["wireCandidates"]:
                parsed = json.loads(candidate)
                if parsed[inp["field"]] != exp["value"]:
                    return [f"{vid}: negative-zero candidate {candidate!r} mismatch"]
            return []
        if kind == "non-finite-map":
            expected_obj = exp["json"]
            for entry in inp["entries"]:
                val = _parse_float_token(entry["value"], f"{vid}.{entry['key']}")
                if math.isfinite(val):
                    return [f"{vid}: expected non-finite entry for {entry['key']}"]
                if expected_obj.get(entry["key"], object()) is not None:
                    return [f"{vid}: non-finite entry {entry['key']} must map to null"]
            return []
        if kind == "int64-map":
            in_entries = inp["entries"]
            exp_entries = exp["entries"]
            if not in_entries or len(in_entries) != len(exp_entries):
                return [f"{vid}: int64-map entry count mismatch ({len(in_entries)} != {len(exp_entries)})"]
            for in_e, exp_e in zip(in_entries, exp_entries):
                if in_e != exp_e:
                    return [f"{vid}: int64-map entry mismatch"]
                val = int(in_e["value"], 10)
                if in_e["type"] == "i64" and not (-(1 << 63) <= val <= (1 << 63) - 1):
                    return [f"{vid}: i64 out of range: {val}"]
                if in_e["type"] == "u64" and not (0 <= val <= (1 << 64) - 1):
                    return [f"{vid}: u64 out of range: {val}"]
                wire = "{\"" + in_e["key"] + "\":" + in_e["value"] + "}"
                parsed = json.loads(wire)
                if parsed[in_e["key"]] != val:
                    return [f"{vid}: exact int64 round-trip failed for {in_e['key']}"]
            return []
        if kind == "geometry-map":
            for gkey in ("vector2", "vector3", "quaternion", "color"):
                if inp[gkey] != exp[gkey]:
                    return [f"{vid}: geometry mismatch on {gkey}"]
            return []
        return [f"{vid}: unsupported payload.json decoded kind {kind!r}"]

    if level == "reject":
        raw = bytes.fromhex(inp["hex"])
        field = inp["field"]
        if kind == "raw-string":
            try:
                raw.decode("utf-8", errors="strict")
            except UnicodeDecodeError:
                return []
            return [f"{vid}: expected invalid UTF-8 rejection"]
        try:
            obj = json.loads(raw.decode("utf-8", errors="strict"))
        except (UnicodeDecodeError, ValueError):
            return []
        if not isinstance(obj, dict) or set(obj.keys()) != {field}:
            return []
        value = obj[field]
        if kind in {"raw-float32", "raw-float64"}:
            if not isinstance(value, (int, float)) or isinstance(value, bool) or not math.isfinite(float(value)):
                return []
        return [f"{vid}: expected JSON reject vector to be rejected"]

    return [f"{vid}: unsupported payload.json level {level!r}"]


def _pb_write_varint(value: int) -> bytes:
    """Encode an unsigned integer up to 64 bits as a Protobuf varint."""
    if value < 0:
        value &= (1 << 64) - 1
    out = bytearray()
    while value >= 0x80:
        out.append((value & 0x7F) | 0x80)
        value >>= 7
    out.append(value)
    return bytes(out)


def _pb_read_varint(buf: bytes, pos: int) -> tuple[int, int]:
    """Decode one Protobuf varint from buf at pos, returning (value, new_pos)."""
    value = 0
    for shift in range(0, 64, 7):
        if pos >= len(buf):
            raise ValueError("truncated varint")
        byte = buf[pos]
        pos += 1
        if shift == 63 and (byte & 0xFE) != 0:
            raise ValueError("varint overflow")
        value |= (byte & 0x7F) << shift
        if (byte & 0x80) == 0:
            return value, pos
    raise ValueError("varint too long")


def _pb_write_field(number: int, ftype: str, value: Any) -> bytes:
    """Encode one Protobuf v3 field, omitting default values."""
    if ftype == "bool":
        return (_pb_write_varint((number << 3) | 0) + _pb_write_varint(1)) if value else b""
    if ftype in {"int32", "uint32", "i64", "u64"}:
        iv = int(value, 10) if isinstance(value, str) else int(value)
        return (_pb_write_varint((number << 3) | 0) + _pb_write_varint(iv)) if iv != 0 else b""
    if ftype == "float32":
        fv = _parse_float_token(value, "float32")
        if fv == 0.0:
            return b""
        return _pb_write_varint((number << 3) | 5) + struct.pack("<f", fv)
    if ftype == "float64":
        dv = _parse_float_token(value, "float64")
        if dv == 0.0:
            return b""
        return _pb_write_varint((number << 3) | 1) + struct.pack("<d", dv)
    if ftype == "string":
        if not value:
            return b""
        raw = value.encode("utf-8", errors="strict")
        return _pb_write_varint((number << 3) | 2) + _pb_write_varint(len(raw)) + raw
    if ftype in {"vector2", "vector3", "quaternion", "color"}:
        comp_map = {
            "vector2": ("x", "y"),
            "vector3": ("x", "y", "z"),
            "quaternion": ("x", "y", "z", "w"),
            "color": ("r", "g", "b", "a"),
        }
        nested = b"".join(_pb_write_field(idx + 1, "float32", value[name]) for idx, name in enumerate(comp_map[ftype]))
        if not nested:
            return b""
        return _pb_write_varint((number << 3) | 2) + _pb_write_varint(len(nested)) + nested
    raise ValueError(f"unsupported Protobuf field type {ftype!r}")


def _pb_parse_fields(buf: bytes) -> dict[int, tuple[int, bytes]]:
    """Parse raw Protobuf wire bytes into the last occurrence per field number."""
    pos = 0
    parsed: dict[int, tuple[int, bytes]] = {}
    while pos < len(buf):
        tag, pos = _pb_read_varint(buf, pos)
        number = tag >> 3
        wire_type = tag & 7
        if number == 0 or number > 536870911:
            raise ValueError("invalid field number")
        if wire_type == 0:
            start = pos
            _, pos = _pb_read_varint(buf, pos)
            data = buf[start:pos]
        elif wire_type == 1:
            if pos + 8 > len(buf):
                raise ValueError("truncated fixed64")
            data = buf[pos : pos + 8]
            pos += 8
        elif wire_type == 2:
            length, pos = _pb_read_varint(buf, pos)
            if pos + length > len(buf):
                raise ValueError("truncated length-delimited field")
            data = buf[pos : pos + length]
            pos += length
        elif wire_type == 5:
            if pos + 4 > len(buf):
                raise ValueError("truncated fixed32")
            data = buf[pos : pos + 4]
            pos += 4
        else:
            raise ValueError(f"unsupported wire type {wire_type}")
        parsed[number] = (wire_type, data)
    return parsed


_PB_EXPECTED_WIRE_TYPES = {
    "bool": 0,
    "int32": 0,
    "uint32": 0,
    "i64": 0,
    "u64": 0,
    "float64": 1,
    "string": 2,
    "vector2": 2,
    "vector3": 2,
    "quaternion": 2,
    "color": 2,
    "float32": 5,
}


def _pb_decode_match(parsed: dict[int, tuple[int, bytes]], spec: dict[str, Any]) -> bool:
    """Return True if parsed Protobuf wire fields match the expected wire type and typed value."""
    num = spec["number"]
    ftype = spec["type"]
    expected = spec["value"]
    if ftype not in _PB_EXPECTED_WIRE_TYPES:
        raise ValueError(f"unsupported Protobuf field type {ftype!r}")
    entry = parsed.get(num)
    if entry is not None and entry[0] != _PB_EXPECTED_WIRE_TYPES[ftype]:
        return False
    if ftype == "bool":
        return (False if entry is None else (_pb_read_varint(entry[1], 0)[0] != 0)) is bool(expected)
    if ftype in {"int32", "uint32", "i64", "u64"}:
        exp_int = int(expected, 10) if isinstance(expected, str) else int(expected)
        if entry is None:
            return exp_int == 0
        raw, _ = _pb_read_varint(entry[1], 0)
        if ftype == "int32":
            raw &= 0xFFFFFFFF
            if raw >= 0x80000000:
                raw -= 0x100000000
        elif ftype == "uint32":
            raw &= 0xFFFFFFFF
        elif ftype == "i64" and raw >= (1 << 63):
            raw -= 1 << 64
        return raw == exp_int
    if ftype == "float32":
        exp_f = _parse_float_token(expected, "float32")
        val = 0.0 if entry is None else struct.unpack("<f", entry[1])[0]
        return (math.isnan(val) and math.isnan(exp_f)) or (val == exp_f)
    if ftype == "float64":
        exp_d = _parse_float_token(expected, "float64")
        val = 0.0 if entry is None else struct.unpack("<d", entry[1])[0]
        return (math.isnan(val) and math.isnan(exp_d)) or (val == exp_d)
    if ftype == "string":
        val = "" if entry is None else entry[1].decode("utf-8", errors="strict")
        return val == expected
    if ftype in {"vector2", "vector3", "quaternion", "color"}:
        comp_map = {
            "vector2": ("x", "y"),
            "vector3": ("x", "y", "z"),
            "quaternion": ("x", "y", "z", "w"),
            "color": ("r", "g", "b", "a"),
        }
        nested = {} if entry is None else _pb_parse_fields(entry[1])
        return all(_pb_decode_match(nested, {"number": idx + 1, "type": "float32", "value": expected[name]}) for idx, name in enumerate(comp_map[ftype]))
    raise ValueError(f"unsupported Protobuf field type {ftype!r}")


def _resolve_pb_field_number(identity: str, explicit: int) -> int:
    """Resolve an explicit Protobuf field number or derive one via 32-bit FNV-1a."""
    if explicit != 0:
        if explicit < 1 or explicit > 536870911 or 19000 <= explicit <= 19999:
            raise ValueError(f"invalid explicit field number {explicit}")
        return explicit
    h = 2166136261
    for ch in identity:
        h = ((h ^ ord(ch)) * 16777619) & 0xFFFFFFFF
    candidate = (h % 536870911) + 1
    while 19000 <= candidate <= 19999:
        candidate += 1
        if candidate > 536870911:
            candidate = 1
    return candidate


def verify_protobuf_payload_vector(vector: dict[str, Any]) -> list[str]:
    """Verify one payload.protobuf decoded or reject vector."""
    vid = vector["id"]
    level = vector["level"]
    inp = vector["input"]
    exp = vector["expected"]
    kind = inp["kind"]

    if level == "decoded":
        if kind == "fields":
            wire = b"".join(_pb_write_field(f["number"], f["type"], f["value"]) for f in inp["fields"])
            if exp.get("expectEmptyWire", False) and wire:
                return [f"{vid}: expected empty wire for default values, got {wire.hex()}"]
            parsed = _pb_parse_fields(wire)
            for spec in exp["fields"]:
                if not _pb_decode_match(parsed, spec):
                    return [f"{vid}: protobuf decoded mismatch for field {spec['number']}"]
            return []
        if kind == "raw-decode":
            parsed = _pb_parse_fields(bytes.fromhex(inp["hex"]))
            for spec in exp["fields"]:
                if not _pb_decode_match(parsed, spec):
                    return [f"{vid}: protobuf raw-decode mismatch for field {spec['number']}"]
            return []
        if kind == "field-numbers":
            actual = [_resolve_pb_field_number(c["canonicalIdentity"], c["explicit"]) for c in inp["cases"]]
            if actual != exp["numbers"]:
                return [f"{vid}: field numbers mismatch: expected {exp['numbers']}, got {actual}"]
            return []
        return [f"{vid}: unsupported payload.protobuf decoded kind {kind!r}"]

    if level == "reject":
        try:
            parsed = _pb_parse_fields(bytes.fromhex(inp["hex"]))
            if kind == "raw-reject-string":
                entry = parsed.get(inp["number"])
                if entry is not None and entry[0] == 2:
                    entry[1].decode("utf-8", errors="strict")
                return [f"{vid}: expected invalid UTF-8 string rejection"]
        except ValueError:
            return []
        return [f"{vid}: expected Protobuf reject vector to be rejected"]

    return [f"{vid}: unsupported payload.protobuf level {level!r}"]
