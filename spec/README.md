# Terun Conformance Specification

Version: `0.1.0` (see `VERSION`)

This directory defines the language-neutral Terun wire and coordinate contracts together with machine-readable conformance vectors and pure Python standard-library validation tools. It is intentionally self-contained so it can be extracted into a standalone `terun-spec` repository when a second SDK implementation begins.

## Comparison Levels

Each vector declares one `level`. Implementations must not relax a vector's level in test code.

| Level | Contract |
| --- | --- |
| `bytes` | Output bytes match `expected.hex` byte-for-byte. `NaN` values are forbidden in `bytes` vectors because quiet-NaN bit patterns vary across runtimes. |
| `decoded` | Decoded fields, types, and ordering match `expected`. Container IDs, wall-clock timestamps, chunking, and compression are ignored only where a chapter explicitly permits it. |
| `numeric` | Numeric outputs agree within the tolerance declared by the vector. For unit quaternions, `q` and `-q` represent the same rotation: check unit length within `tolerance`, align signs so `dot(q_actual, q_expected) >= 0`, and check 3D geodesic rotation angle error `4 * atan2(\|\|q_actual - q_expected\|\|, \|\|q_actual + q_expected\|\|) <= tolerance`. |
| `trace` | Given a deterministic clock and input sequence, the emitted event sequence matches `expected`. |
| `reject` | Malformed or out-of-range inputs must be rejected. Error message wording is not compared. |

## Vector Provenance (`source`)

| Source | Meaning |
| --- | --- |
| `spec` | Derived analytically from the normative text of the chapter. |
| `official` | Produced by a pinned upstream reference library or tool, recording its version or commit. |
| `captured` | Recorded from one implementation's output; valid as a conformance vector only after independent cross-checking. |

## Encoding Conventions

- 64-bit integers (`u64` and `i64`) are serialized as base-10 JSON strings so parsers that represent JSON numbers as IEEE-754 `double` do not lose precision above `2^53`.
- Byte sequences are serialized as lowercase hexadecimal strings without a `0x` prefix.
- Non-finite floating-point values, when needed outside `bytes`, are serialized as strings rather than bare JSON tokens.

## Capabilities

| Capability | Chapter | Status in `0.1.0` |
| --- | --- | --- |
| `frames.foxglove` | [chapters/frames.md](chapters/frames.md) | Specified with `numeric` vectors |
| `frames.rerun` | [chapters/frames.md](chapters/frames.md) | Specified with `numeric` vectors (position and rotation; angular velocity excluded because Rerun does not publish it) |
| `foxglove.ws` | [chapters/foxglove-ws.md](chapters/foxglove-ws.md) | Specified with `bytes`, `decoded`, and `reject` vectors |
| `foxglove.mcap` | [chapters/foxglove-mcap.md](chapters/foxglove-mcap.md) | Specified with `decoded` bidirectional container vector verified by `mcap==1.3.1` |
| `rerun.rrd` | [chapters/rerun-rrd.md](chapters/rerun-rrd.md) | Specified with `decoded` bidirectional container vector verified by `rerun-sdk==0.31.4` |
| `payload.msgpack` | [chapters/payloads.md](chapters/payloads.md) | Specified with `bytes` and `decoded` (`NaN`) vectors |
| `payload.json` | [chapters/payloads.md](chapters/payloads.md) | Specified with `decoded` and `reject` vectors |
| `payload.protobuf` | [chapters/payloads.md](chapters/payloads.md) | Specified with `decoded` and `reject` vectors |
| `payload.cdr` | [chapters/payloads.md](chapters/payloads.md) | Specified with `bytes` vectors (10 ROS 2 messages and primitive alignment) |
| `ros2.u2r2` | External index below | Owned and tested alongside the ROS 2 bridge sidecar |

`frames.foxglove` and `frames.rerun` are separate optional capabilities because the Foxglove and Rerun integrations are mutually exclusive packages that each implement only one output frame convention.

Each implementation maintains a small support manifest declaring which capabilities it implements and explaining any unsupported capabilities or vectors. Test runners must verify that every declared supported vector actually ran (count > 0) and must fail on unrecognized vector types rather than skipping them.

## External Index: U2R2 Protocol

The U2R2 bridge sidecar protocol specification and vectors remain co-located with the sidecar implementation:

- Specification: https://github.com/Brotarbeiter/csharp-terun-sdk/blob/main/Tools/ros2_bridge/unity2foxglove_ros2_bridge/U2R2_PROTOCOL.md
- Vectors: https://github.com/Brotarbeiter/csharp-terun-sdk/blob/main/Tools/ros2_bridge/unity2foxglove_ros2_bridge/test/fixtures/u2r2_protocol_vectors.json

## Change Process

1. Update the chapter text first.
2. Add or update vectors; never reuse an `id` whose meaning changes (mark superseded vectors with `"retired": true` and introduce a new `id`).
3. Update conforming implementations.
4. Keep the version in `0.x` until a second independent implementation passes all declared capabilities; only then publish `1.0`.

Anything not specified in a chapter is not a cross-language Terun promise.

## Layout

```text
spec/
  README.md
  VERSION
  vector.schema.json
  chapters/
    frames.md
    foxglove-ws.md
    foxglove-mcap.md
    rerun-rrd.md
    payloads.md
  vectors/
    frames.foxglove/*.json
    frames.rerun/*.json
    foxglove.ws/*.json
    foxglove.mcap/*.json
    foxglove.mcap/files/*.mcap
    rerun.rrd/*.json
    rerun.rrd/files/*.rrd
    payload.msgpack/*.json
    payload.json/*.json
    payload.protobuf/*.json
    payload.cdr/*.json
  tools/
    recompute_frames.py
    recompute_ws.py
    recompute_payloads.py
    recompute_cdr.py
    compare_mcap.py
    test_compare_mcap.py
    compare_rrd.py
    test_compare_rrd.py
    validate_spec.py
    test_validate_spec.py
```

## Running Validation

Using Python 3 standard library only (no `pip` packages required):

```bash
python3 -B -m unittest spec/tools/test_validate_spec.py
python3 -B spec/tools/validate_spec.py
```
