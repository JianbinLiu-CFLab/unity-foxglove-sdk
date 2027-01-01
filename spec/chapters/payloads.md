# Typed Payload Encodings

This chapter specifies the cross-language wire representations for Terun typed payloads (`payload.msgpack`, `payload.json`, `payload.protobuf`, and `payload.cdr`).

## MessagePack Canonical Bytes

Capability: `payload.msgpack`, level: `bytes`, normative specification: MessagePack (`https://github.com/msgpack/msgpack/blob/master/spec.md`).

All multi-byte integers, length headers, and IEEE-754 floating-point values are encoded in **big-endian** byte order.

- **Top-level topic container**: a MessagePack map whose keys are the field names declared under the topic. Key casing is supplied by the topic declaration; the specification does not enforce a casing convention.
- **Map key order**:
  - Topic-level maps and general object maps order keys by ascending **UTF-16 code-unit order** (matching ordinal code-unit comparison; identical to UTF-8 byte order for ASCII keys, and ordering supplementary-plane characters such as `U+1F600` (`0xD83D 0xDE00`) before `U+E000` (`0xE000`)). Changing to UTF-8 byte order before `1.0` would require updating both this chapter and conforming encoders together.
  - Built-in geometry and color structures preserve component order: `x`, `y` (2D vector), `x`, `y`, `z` (3D vector), `x`, `y`, `z`, `w` (4D vector / quaternion), `r`, `g`, `b`, `a` (color).
- **Integers**: use the shortest MessagePack representation. Non-negative integers always use unsigned encodings (`0x00..0x7f`, `0xcc`, `0xcd`, `0xce`, `0xcf`) even when declared with a signed type. Negative integers use `0xe0..0xff` (`-32..-1`), `0xd0` (`-128..-33`), `0xd1` (`-32768..-129`), `0xd2` (`-2147483648..-32769`), or `0xd3` (remaining `i64` values down to `-9223372036854775808`).
- **Floating-point values**:
  - `float32` is always encoded with format byte `0xca` followed by 4 big-endian IEEE-754 binary32 bytes; it is never shortened.
  - `float64` is always encoded with format byte `0xcb` followed by 8 big-endian IEEE-754 binary64 bytes; it is never shortened to `float32`.
  - `-0.0`, `+inf`, and `-inf` have fixed IEEE-754 bit patterns and are valid in `bytes` vectors (represented as `"-0.0"`, `"+inf"`, and `"-inf"` strings in vector JSON).
- **Strings, binary, arrays, maps, booleans, and nil**:
  - `nil` is encoded as `0xc0`.
  - `bool` is encoded as `0xc2` (`false`) or `0xc3` (`true`).
  - Strings use strict UTF-8 with the shortest header (`0xa0..0xbf`, `0xd9`, `0xda`, `0xdb`). Unpaired surrogates must be rejected.
  - Binary sequences use the shortest header (`0xc4`, `0xc5`, `0xc6`).
  - Arrays use the shortest header (`0x90..0x9f`, `0xdc`, `0xdd`).
  - Maps use the shortest header (`0x80..0x8f`, `0xde`, `0xdf`).
- **Enums**: encoded using their declared integer value (aliases encode identically to the shared integer value). Undeclared enum values must be rejected.

## MessagePack NaN Decoded

Capability: `payload.msgpack`, level: `decoded`.

Because quiet-NaN bit patterns differ across runtimes (for example `0xffc00000` vs `0x7fc00000` for `float32`), `NaN` values are verified at level `decoded` instead of `bytes`. An encoder must emit a `0xca` (`float32`) or `0xcb` (`float64`) IEEE-754 NaN value, and decoding that value must yield `NaN` with the declared width.

## JSON Decoded

Capability: `payload.json`, level: `decoded`, normative specification: RFC 8259.

JSON payloads are UTF-8 encoded objects keyed by each topic's declared field names. Implementations are compared at level `decoded` rather than byte-for-byte because object key formatting and floating-point shortest round-trip strings differ across runtimes (for example Unity Mono vs .NET 10).

- **Floating-point precision**: decoded numbers are compared at their declared width (`float32` vs `float64`). For example, `1/3` as `float32` may format as `0.33333334` or `0.333333343`, both of which parse to the same IEEE-754 binary32 value.
- **Signed zero**: `-0` and `0` are considered equal in JSON `decoded` comparison.
- **Non-finite floats**: `NaN`, `+inf`, and `-inf` for both `float32` and `float64` (including components of geometry/color structs and nullable fields) serialize as JSON `null`.
- **64-bit integers**: on the JSON wire, Terun currently encodes `int64` and `uint64` as unquoted base-10 JSON integers (not strings). Cross-language decoders must parse integer fields with exact 64-bit integer precision instead of converting through IEEE-754 `double`. (Inside conformance vector JSON files, 64-bit integer values remain base-10 strings per repository vector rules.)
- **String escaping**: `"`, `\`, `\b`, `\f`, `\n`, `\r`, `\t`, control characters below `U+0020`, and non-ASCII characters may use standard JSON escapes as long as decoding produces the exact Unicode string.
- **Geometry and color objects**: `vector2` uses `{"x","y"}`, `vector3` uses `{"x","y","z"}`, `quaternion` uses `{"x","y","z","w"}`, and `color` uses `{"r","g","b","a"}`.

## JSON Rejection

Capability: `payload.json`, level: `reject`.

Inbound JSON decoding must reject malformed or out-of-range inputs including:

- String markers such as `"NaN"` or `"Infinity"` where a finite floating-point number is required.
- Numeric literals that overflow the target floating-point type (for example `1e400`).
- Unexpected root properties outside the declared topic field envelope.
- Invalid UTF-8 byte sequences.

## Protobuf Field Numbers

Capability: `payload.protobuf`, level: `decoded`.

When a field declares an explicit field number (`explicitFieldNumber != 0`), it must lie in `1..536870911` and outside the reserved range `19000..19999`.

When automatic numbering is requested (`explicitFieldNumber == 0`), the field number is derived deterministically from an ASCII `canonicalIdentity` string using 32-bit FNV-1a (`offsetBasis = 2166136261`, `prime = 16777619`):

1. Compute `hash` over each code unit of `canonicalIdentity`: `hash = ((hash ^ codeUnit) * prime) mod 2^32`.
2. Set `candidate = (hash mod 536870911) + 1`.
3. While `19000 <= candidate <= 19999`, increment `candidate` (wrapping from `536870911` back to `1`).

## Protobuf Decoded

Capability: `payload.protobuf`, level: `decoded`, normative specification: Protocol Buffers v3 wire encoding.

Protobuf payloads are never required to match byte-for-byte across implementations or versions. Conformance checks decoded field values, wire types, and default restoration:

- **Wire types**:
  - `varint` (wire type `0`): `bool` (`0`/`1`), `int32` (negative values sign-extended to 64-bit two's-complement 10-byte varint), `uint32`, `int64`, `uint64`.
  - `fixed64` (wire type `1`): little-endian IEEE-754 binary64 (`float64`).
  - `length-delimited` (wire type `2`): UTF-8 `string`, raw `bytes`, and nested geometry/color submessages (`vector2`: fields 1=`x`, 2=`y`; `vector3`: 1=`x`, 2=`y`, 3=`z`; `quaternion`: 1=`x`, 2=`y`, 3=`z`, 4=`w`; `color`: 1=`r`, 2=`g`, 3=`b`, 4=`a`).
  - `fixed32` (wire type `5`): little-endian IEEE-754 binary32 (`float32`).
- **Default omission**: encoders omit proto3 default values (`false`, `0`, `0.0`, `-0.0`, empty string, empty bytes). Decoders restore omitted fields to their default values and must also accept explicit default values written on the wire.
- **Field ordering**: decoders must accept fields appearing in any valid wire order.
- **Floating-point values**: `NaN`, `+inf`, and `-inf` are valid in `decoded` vectors; decoders verify `NaN` via `isNaN` rather than bit identity, and `-0.0` compares equal to `0.0`.

## Protobuf Rejection

Capability: `payload.protobuf`, level: `reject`.

Decoders must reject malformed Protobuf wire inputs, including truncated varints, invalid UTF-8 in `string` fields, out-of-range field numbers (`0` or `> 536870911`), and wire-type mismatches.

## CDR XCDR1 Bytes

Capability: `payload.cdr`, level: `bytes`, normative specification: OMG RTPS / XCDR1 plain little-endian (`CDR_LE`).

- **Encapsulation header**: every payload begins with the 4-byte RTPS header `00 01 00 00`.
- **Alignment origin**: member alignment is measured from byte offset `4` (immediately after the encapsulation header), up to a maximum alignment of `8` bytes (`bool`/`uint8`: `1`, `int16`/`uint16`: `2`, `int32`/`uint32`/`float32`/length prefixes: `4`, `int64`/`uint64`/`float64`: `8`).
- **Padding**: alignment gaps are zero-filled (`0x00`). No trailing padding is appended after the last member.
- **Byte order**: all multi-byte integers and IEEE-754 floating-point values are encoded **little-endian**.
- **Strings**: encoded as a 4-byte aligned `uint32` byte length **including the trailing NUL byte (`0x00`)**, followed by strict UTF-8 bytes and a single `0x00`. An empty string encodes as `01 00 00 00 00`.
- **Sequences and byte arrays**: encoded as a 4-byte aligned `uint32` element count followed by each encoded element (`uint8` sequences pack bytes contiguously with no per-byte padding).
- **Floating-point values**: `-0.0`, `+inf`, and `-inf` have fixed IEEE-754 bit patterns and are valid in `bytes` vectors (represented as `"-0.0"`, `"+inf"`, and `"-inf"` strings in vector JSON). `NaN` is forbidden in `bytes` vectors.
- **Timestamps and durations**: `sec` is `int32` and `nsec` is `uint32` (`0..999999999`).
- **ROS 2 message layouts**: vectors cover `foxglove_msgs/msg/FrameTransform`, `foxglove_msgs/msg/SceneUpdate`, `foxglove_msgs/msg/CompressedImage`, `foxglove_msgs/msg/CameraCalibration`, `sensor_msgs/msg/CompressedImage`, `sensor_msgs/msg/CameraInfo`, `foxglove_msgs/msg/LaserScan`, `foxglove_msgs/msg/PointCloud`, `sensor_msgs/msg/PointCloud2` (packed little-endian points, `is_bigendian = false`), and `foxglove_msgs/msg/CompressedPointCloud`. Note `foxglove_msgs/msg/CameraCalibration` encodes `(width, height)` whereas `sensor_msgs/msg/CameraInfo` encodes `(height, width)`, and `foxglove_msgs/msg/CompressedImage` encodes `(data, format)` whereas `sensor_msgs/msg/CompressedImage` encodes `(format, data)`.
