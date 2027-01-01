"""Independent binary codec and validator for Foxglove WebSocket v1 frame vectors."""

from __future__ import annotations

import math
import struct

SERVER_OPCODE_MESSAGE_DATA = 1
SERVER_OPCODE_TIME = 2
SERVER_OPCODE_SERVICE_CALL_RESPONSE = 3
SERVER_OPCODE_FETCH_ASSET_RESPONSE = 4
SERVER_OPCODE_PLAYBACK_STATE = 5

CLIENT_OPCODE_MESSAGE_DATA = 1
CLIENT_OPCODE_SERVICE_CALL_REQUEST = 2
CLIENT_OPCODE_PLAYBACK_CONTROL_REQUEST = 3
MAX_PLAYBACK_REQUEST_ID_BYTES = 256


class _SharedRejectError(ValueError):
    """Raised for malformed frames that both C# and upstream Rust must reject."""


class _UnspecifiedDivergenceError(ValueError):
    """Raised for behaviors where C# and upstream Rust diverge and vectors are forbidden."""


def _parse_u64(value: object, field_name: str) -> int:
    """Parse a base-10 string u64 value and enforce its unsigned 64-bit bounds."""
    if not isinstance(value, str) or not value.isdigit():
        raise ValueError(f"{field_name} must be a base-10 unsigned integer string")
    parsed = int(value, 10)
    if parsed < 0 or parsed > 0xFFFFFFFFFFFFFFFF:
        raise ValueError(f"{field_name} out of u64 range: {parsed}")
    return parsed


def _parse_u32(value: object, field_name: str) -> int:
    """Validate and return an unsigned 32-bit integer."""
    if isinstance(value, bool) or not isinstance(value, int) or value < 0 or value > 0xFFFFFFFF:
        raise ValueError(f"{field_name} must be a u32 integer")
    return value


def _parse_f32(value: object, field_name: str) -> float:
    """Validate a finite IEEE-754 float32 value for binary frame vectors."""
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        raise ValueError(f"{field_name} must be a finite number")
    number = float(value)
    if not math.isfinite(number):
        raise ValueError(f"{field_name} must be finite for bytes vectors")
    return number


def _encode_server_frame(inp: dict[str, object]) -> bytes:
    """Encode a server-to-client Foxglove WS v1 binary frame from vector input."""
    frame_type = inp["frameType"]
    if frame_type == "server.message-data":
        sub_id = _parse_u32(inp["subscriptionId"], "subscriptionId")
        log_time = _parse_u64(inp["logTimeNs"], "logTimeNs")
        payload = bytes.fromhex(str(inp["payloadHex"]))
        return struct.pack("<BIQ", SERVER_OPCODE_MESSAGE_DATA, sub_id, log_time) + payload
    if frame_type == "server.time":
        timestamp = _parse_u64(inp["timestampNs"], "timestampNs")
        return struct.pack("<BQ", SERVER_OPCODE_TIME, timestamp)
    if frame_type == "server.service-call-response":
        service_id = _parse_u32(inp["serviceId"], "serviceId")
        call_id = _parse_u32(inp["callId"], "callId")
        encoding = str(inp["encoding"]).encode("utf-8", errors="strict")
        payload = bytes.fromhex(str(inp["payloadHex"]))
        return struct.pack("<BIII", SERVER_OPCODE_SERVICE_CALL_RESPONSE, service_id, call_id, len(encoding)) + encoding + payload
    if frame_type == "server.fetch-asset-response":
        request_id = _parse_u32(inp["requestId"], "requestId")
        status = inp["status"]
        if status == "success":
            payload = bytes.fromhex(str(inp["payloadHex"]))
            return struct.pack("<BIBI", SERVER_OPCODE_FETCH_ASSET_RESPONSE, request_id, 0, 0) + payload
        if status == "error":
            err_bytes = str(inp["errorMessage"]).encode("utf-8", errors="strict")
            return struct.pack("<BIBI", SERVER_OPCODE_FETCH_ASSET_RESPONSE, request_id, 1, len(err_bytes)) + err_bytes
        raise ValueError(f"unsupported fetch-asset-response status: {status}")
    if frame_type == "server.playback-state":
        status_byte = _parse_u32(inp["status"], "status")
        if status_byte > 3:
            raise ValueError(f"invalid playback status: {status_byte}")
        current_time = _parse_u64(inp["currentTimeNs"], "currentTimeNs")
        speed = _parse_f32(inp["playbackSpeed"], "playbackSpeed")
        did_seek = 1 if inp["didSeek"] else 0
        req_id = inp["requestId"]
        req_bytes = b"" if req_id is None else str(req_id).encode("utf-8", errors="strict")
        return struct.pack("<BBQfBI", SERVER_OPCODE_PLAYBACK_STATE, status_byte, current_time, speed, did_seek, len(req_bytes)) + req_bytes
    raise ValueError(f"unsupported server frameType: {frame_type}")


def _decode_client_frame(frame_type: str, data: bytes) -> dict[str, object]:
    """Strictly decode a client-to-server Foxglove WS v1 binary frame."""
    if frame_type == "client.message-data":
        if len(data) < 5 or data[0] != CLIENT_OPCODE_MESSAGE_DATA:
            raise _SharedRejectError("buffer too short or opcode mismatch")
        (channel_id,) = struct.unpack_from("<I", data, 1)
        return {"channelId": channel_id, "payloadHex": data[5:].hex()}
    if frame_type == "client.service-call-request":
        if len(data) < 13 or data[0] != CLIENT_OPCODE_SERVICE_CALL_REQUEST:
            raise _SharedRejectError("buffer too short or opcode mismatch")
        service_id, call_id, enc_len = struct.unpack_from("<III", data, 1)
        if enc_len > len(data) - 13:
            raise _SharedRejectError("encoding length exceeds frame")
        try:
            encoding = data[13 : 13 + enc_len].decode("utf-8", errors="strict")
        except UnicodeDecodeError as exc:
            raise _SharedRejectError(f"invalid UTF-8 encoding: {exc}") from exc
        payload = data[13 + enc_len :]
        return {
            "serviceId": service_id,
            "callId": call_id,
            "encoding": encoding,
            "payloadHex": payload.hex(),
        }
    if frame_type == "client.playback-control-request":
        if len(data) < 19 or data[0] != CLIENT_OPCODE_PLAYBACK_CONTROL_REQUEST:
            raise _SharedRejectError("buffer too short or opcode mismatch")
        command, speed, has_seek_byte, seek_time, req_len = struct.unpack_from("<BfBQI", data, 1)
        if req_len > len(data) - 19:
            raise _SharedRejectError("requestId length exceeds frame")
        if command not in (0, 1):
            raise _UnspecifiedDivergenceError(f"unknown playback command: {command}")
        if req_len > MAX_PLAYBACK_REQUEST_ID_BYTES:
            raise _UnspecifiedDivergenceError(
                f"requestId length {req_len} exceeds {MAX_PLAYBACK_REQUEST_ID_BYTES}-byte C# limit"
            )
        if req_len != len(data) - 19:
            raise _UnspecifiedDivergenceError("trailing bytes are unspecified and forbidden in vectors")
        try:
            request_id = data[19 : 19 + req_len].decode("utf-8", errors="strict")
        except UnicodeDecodeError as exc:
            raise _SharedRejectError(f"invalid UTF-8 requestId: {exc}") from exc
        has_seek = has_seek_byte != 0
        return {
            "command": command,
            "playbackSpeed": speed,
            "hasSeek": has_seek,
            "seekTimeNs": str(seek_time if has_seek else 0),
            "requestId": request_id,
        }
    raise ValueError(f"unsupported client frameType: {frame_type}")


def verify_foxglove_ws_vector(vector: dict[str, object]) -> list[str]:
    """Recompute and verify one foxglove.ws vector against the normative binary layout."""
    vid = str(vector["id"])
    level = vector["level"]
    inp = vector["input"]
    exp = vector["expected"]
    assert isinstance(inp, dict) and isinstance(exp, dict)
    frame_type = str(inp["frameType"])

    if level == "bytes":
        recomputed_hex = _encode_server_frame(inp).hex()
        if recomputed_hex != str(exp["hex"]):
            return [f"{vid}: bytes mismatch expected={exp['hex']} recomputed={recomputed_hex}"]
        return []
    if level == "decoded":
        frame = bytes.fromhex(str(inp["hex"]))
        decoded = _decode_client_frame(frame_type, frame)
        if decoded != exp:
            return [f"{vid}: decoded mismatch expected={exp} recomputed={decoded}"]
        return []
    if level == "reject":
        frame = bytes.fromhex(str(inp["hex"]))
        try:
            _decode_client_frame(frame_type, frame)
        except _UnspecifiedDivergenceError as exc:
            return [f"{vid}: unspecified divergence cannot be used as a reject vector ({exc})"]
        except _SharedRejectError:
            return []
        return [f"{vid}: reject vector was unexpectedly accepted"]
    return [f"{vid}: unsupported foxglove.ws level={level}"]
