# Foxglove WebSocket v1 Binary Frames

## Normative Reference

Frame layouts follow the pinned upstream Foxglove SDK reference:

- Repository: `https://github.com/foxglove/foxglove-sdk`
- Commit: `ce6d8cd4f8833a8a98c8f8aceff4717d10535711`
- Protocol modules: `rust/foxglove/src/protocol/common` and `rust/foxglove/src/protocol/v1`

All multi-byte integers and IEEE-754 floating-point numbers are encoded in **little-endian** byte order. Strings are encoded as UTF-8 without a byte-order mark or trailing NUL terminator. All 64-bit unsigned integers (`u64`) are represented in vector JSON as base-10 strings.

## Server-to-Client Frames

Wire level: `bytes`.

### MessageData

`opcode = 1`

```text
opcode(u8 = 1) + subscriptionId(u32 LE) + logTimeNs(u64 LE) + payload(bytes)
```

Total header size: `13` bytes.

### Time

`opcode = 2`

```text
opcode(u8 = 2) + timestampNs(u64 LE)
```

Total frame size: `9` bytes.

### ServiceCallResponse

`opcode = 3`

```text
opcode(u8 = 3) + serviceId(u32 LE) + callId(u32 LE) + encodingLen(u32 LE) + encoding(utf8) + payload(bytes)
```

Total header size: `13` bytes before `encoding`.

### FetchAssetResponse

`opcode = 4`

```text
opcode(u8 = 4) + requestId(u32 LE) + status(u8) + errorMessageLen(u32 LE) + body(bytes)
```

Total header size: `10` bytes before `body`.

- `status = 0` (success): `errorMessageLen` is `0` and `body` is raw asset bytes.
- `status = 1` (error): `body` is the UTF-8 error message of length `errorMessageLen`.

### PlaybackState

`opcode = 5`

```text
opcode(u8 = 5) + status(u8) + currentTimeNs(u64 LE) + playbackSpeed(f32 LE) + didSeek(u8: 0|1) + requestIdLen(u32 LE) + requestId(utf8)
```

Total header size: `19` bytes before `requestId`.

- `status` values: `0 = Playing`, `1 = Paused`, `2 = Buffering`, `3 = Ended`.
- When `requestId` is absent (`null`), `requestIdLen` is `0` and zero bytes follow.

## Client-to-Server Frames

Wire level: `decoded`.

### Client MessageData

`opcode = 1`

```text
opcode(u8 = 1) + channelId(u32 LE) + payload(bytes)
```

Total header size: `5` bytes. Unlike server `MessageData`, there is no `logTimeNs` field.

### ServiceCallRequest

`opcode = 2`

```text
opcode(u8 = 2) + serviceId(u32 LE) + callId(u32 LE) + encodingLen(u32 LE) + encoding(utf8) + payload(bytes)
```

Total header size: `13` bytes before `encoding`. `encoding` must be valid UTF-8 and fit within the remaining frame bytes.

### PlaybackControlRequest

`opcode = 3`

```text
opcode(u8 = 3) + command(u8) + playbackSpeed(f32 LE) + hasSeek(u8: 0|1) + seekTimeNs(u64 LE) + requestIdLen(u32 LE) + requestId(utf8)
```

Total header size: `19` bytes before `requestId`.

- `command` values in valid vectors: `0 = Play`, `1 = Pause`.
- When `hasSeek` is `0`, `seekTimeNs` bytes are still present on the wire (encoded as `0`) and ignored by decoders.
- Valid vectors use non-empty UTF-8 `requestId` values of at most 256 UTF-8 bytes.

## Shared Rejection Rules

Wire level: `reject`.

Rejection vectors cover only malformed frames that both the C# implementation and the pinned upstream Rust parser reject:

- Frame shorter than the fixed header length for its opcode (`Client MessageData < 5`, `ServiceCallRequest < 13`, `PlaybackControlRequest < 19`).
- Declared `encodingLen` or `requestIdLen` exceeds the remaining bytes in the frame.
- `encoding` bytes in `ServiceCallRequest` or `requestId` bytes in `PlaybackControlRequest` are not valid UTF-8.

## Unspecified Divergences

The following three behaviors currently differ between the C# implementation and the pinned upstream Rust implementation. Per Terun specification rules, they are **unspecified** (no conformance vectors are defined and neither implementation is required to match the other):

1. **Trailing bytes in `PlaybackControlRequest`**: the C# decoder rejects frames where `requestIdLen` does not exactly match the remaining byte count; the upstream Rust parser consumes `requestIdLen` bytes and ignores any trailing bytes.
2. **`requestId` longer than 256 UTF-8 bytes in `PlaybackControlRequest` / `PlaybackState`**: the C# implementation enforces a 256-byte limit; the upstream Rust parser imposes no 256-byte limit.
3. **Unknown `command` byte in `PlaybackControlRequest`**: the C# decoder accepts arbitrary `command` bytes; the upstream Rust parser rejects values other than `0` (`Play`) and `1` (`Pause`).
4. **Empty `requestId` in `PlaybackControlRequest`**: when `requestIdLen` is `0`, the C# decoder returns `null` while the upstream Rust parser returns an empty string (`""`).
