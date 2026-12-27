# U2R2 protocol authority

The normative byte and state ledger is
[`test/fixtures/u2r2_protocol_vectors.json`](test/fixtures/u2r2_protocol_vectors.json).
Both the extracted Bridge package C# codec and this sidecar's C++ codec read
that fixture independently and reproduce every listed v2 frame byte for byte.

The top-level 19-case v1 negative catalog remains byte-for-byte frozen to its
Phase186-A capture. Its versioned executable binding is
`v2.legacyV1NegativeExecution`: every catalog ID has a concrete mutation or
stream action, an expected failure stage, and explicit `csharp`/`cpp`
consumer roles. The binding lives in the permitted post-capture extension
object so adding executable evidence does not rewrite the frozen v1 source.

## Provenance and clean-room status

The Phase186-B protocol implementation is original. Design review used only
the architectural ideas listed in [the provenance ledger](PROVENANCE.json);
no implementation code or comments were copied from the inspected upstream
project.

The inspected reference was the official
[Unity-Technologies/ROS-TCP-Connector](https://github.com/Unity-Technologies/ROS-TCP-Connector.git)
repository at revision
`c27f00c6cf750d2d0564349b3039d19aa3925e7c`, commit date
`2022-02-02T09:25:06-08:00`, subject `Release 0.7.0`, under
`Apache-2.0`. [PROVENANCE.json](PROVENANCE.json) records the exact commit,
tree, LICENSE blob, inspected files, implementation hashes, and classifications.

## Frame envelope

`U2R2` is a framed loopback TCP protocol. Each frame starts with 16 bytes:

| Offset | Width | Meaning |
| --- | ---: | --- |
| 0 | 4 | ASCII `U2R2` |
| 4 | 1 | envelope version `1` |
| 5 | 3 | zero reserved flags |
| 8 | 4 | little-endian JSON-header length |
| 12 | 4 | little-endian payload length |

The JSON header must be one strict RFC 8259 UTF-8 object. Only double-quoted
strings and keys are accepted; comments, trailing commas, nonfinite/undefined
values, invalid escapes, and unpaired escaped surrogates are rejected. JSON
whitespace is limited to ASCII space, tab, carriage return, and line feed.
The header cannot start with a UTF-8 BOM. Its complete value domain is
objects, arrays, strings, Booleans, null, and unsigned 64-bit integers.
Integer tokens are exactly `0` or `[1-9][0-9]*`: negative signs (including
`-0`), fractions, exponents, and values above `18446744073709551615` are
invalid. The maximum JSON container depth is 64. Encoding and decoding apply
the same value-domain, depth, and UTF-8 checks. Duplicate properties,
replacement decoding, trailing JSON roots, truncated data, impossible
lengths, and trailing frame bytes are terminal `invalid_frame` errors.

Canonical writers sort object keys by the ordinal bytes of their unescaped
UTF-8 encoding and preserve array order. Output is ASCII-only: every
non-ASCII code point is escaped with lowercase `\uXXXX`, and non-BMP code
points use lowercase UTF-16 surrogate pairs such as `\ud83d\ude00`. Key
sorting happens before escaping.

## Dialects and identity

The sidecar classifies a connection from its first operation:

- v1 `health_ping` is a one-shot probe and does not take the data lease;
- v1 `prepare_publisher` or `publish` takes the sole data lease;
- v2 begins with `hello` and takes the sole data lease after successful
  capability negotiation. The request carries a nonempty set of offered
  capabilities; successful `hello_ack` carries a mandatory nonempty
  `capabilities` array containing the negotiated grant. The grant cannot add
  an unoffered capability or omit an offered capability;
- v2 `hello` with exactly the capabilities `publish` and `clock` opens the
  clock session. It runs beside the data session, so a large message there
  does not hold up `/clock`. It takes one of the `maxProbes` slots instead of
  the data lease.

There is at most one clock session; another one gets `busy`. It publishes only
`/clock`, and preparing another topic fails with `invalid_contract`. A
`/clock` subscription of the data session does not get its messages, like
those of any other publisher of the sidecar. `clock` without `publish` or
together with `subscribe` is an `invalid_frame`. An older sidecar rejects the
unknown capability and closes the connection, so a client must then publish
`/clock` on the data session, which stays valid.

One socket carries exactly one dialect. A v2 client cannot downgrade in
place; a legacy retry opens a new socket. Frozen v1 control requests retain
their string IDs.

v2 requests and responses use exactly correlated, nonzero unsigned 64-bit
`requestId` values. Data uses nonzero unsigned 64-bit `messageId` values.
Request IDs stop at `2^64 - 2`; `2^64 - 1` is an exhaustion sentinel that is
rejected terminally before the replay high-water mark changes. Request-ID
counters fault with `request_id_exhausted` before they can emit that sentinel;
data counters fault with `counter_exhausted` before wrap. `hello_ack` supplies a
fresh, sidecar-owned nonempty `sessionId` and a nonzero process-local
`connectionGeneration`; clients echo both on later session operations and
never synthesize them.

Header-field applicability is fail-closed. `requestId` occurs only on
requests and responses. `messageId` occurs on `publish`, successful
`publish_result`, and inbound `message`; `contractId` occurs on subscription
requests, successful subscription responses, and inbound `message`. Error
responses omit both IDs. `logTimeNs` is publish-only. `receiveTimeNs` and
`representation` are inbound-message-only. `encoding` is limited to
publisher preparation, publish, subscription registration, and inbound
message operations.
Contract topics are canonical ASCII ROS names no longer than 255 characters.

Response expectations are derived only from requests. Each request permits
its mapped success response plus `busy` and `fault`; a received response
cannot construct or broaden the expectation. Correlation checks request ID,
session ID, generation, and applicable contract/message IDs. Successful
`hello_ack` is the sole identity-assignment branch: its session ID must be
nonempty and its generation nonzero. `busy` or `fault` in response to
`hello` has no session identity. Every later response, including its error
branches, matches the request session identity exactly; error branches carry
no contract/message IDs.

The v2 ledger covers hello, health, publisher preparation, publish,
subscription registration/removal, inbound messages, busy rejection,
capability/protocol rejection, and terminal faults. Subscriptions require the
negotiated `subscribe` capability and therefore cannot use v1.

Inbound `message` events declare `encoding: "cdr"` and
`representation: "xcdr1-le"`, plus contract/message IDs, topic, canonical
type, per-contract sequence, and `receiveTimeNs`. The payload retains the
complete serialized bytes, including the four-byte `00 01 00 00`
little-endian XCDR1 encapsulation header. The decoder requires at least four
payload bytes and validates that exact prefix. Unsupported representations
are rejected.

## Frozen limits and implementation status

The stable error ledger binds all 23 codes to terminal classification and
legal wire responses. “local only” means the code is an internal authority
result and cannot be placed on the wire.

| Error code | Terminal | Allowed wire response |
| --- | --- | --- |
| `busy` | yes | `busy` |
| `unsupported_protocol` | yes | `fault` |
| `missing_capability` | yes | `fault` |
| `invalid_frame` | yes | `fault` |
| `invalid_contract` | no | `publisher_ready`, `publish_result`, `subscription_ready`, `subscription_removed` |
| `contract_identity_mismatch` | yes | local only |
| `publisher_unavailable` | no | `publisher_ready` |
| `invalid_request_id` | yes | local only |
| `request_id_exhausted` | yes | local only |
| `counter_exhausted` | yes | local only |
| `request_id_conflict` | yes | `fault` |
| `response_mismatch` | yes | local only |
| `request_in_flight` | no | `health_pong`, `publisher_ready`, `publish_result`, `subscription_ready`, `subscription_removed` |
| `stale_request` | no | `health_pong`, `publisher_ready`, `publish_result`, `subscription_ready`, `subscription_removed` |
| `capacity_exceeded` | no | `health_pong`, `publisher_ready`, `publish_result`, `subscription_ready`, `subscription_removed` |
| `contract_not_ready` | yes | local only |
| `unknown_contract` | yes | `subscription_removed`, `fault` |
| `contract_sequence_fault` | no | local only |
| `contract_sequence_exhausted` | no | local only |
| `invalid_configuration` | yes | local only |
| `dialect_downgrade` | yes | local only |
| `peer_closed` | yes | local only |
| `timeout` | yes | local only |

An `ok` response carries no error metadata. An `error` response requires
`errorCode`, `message`, and `terminal`. Requests and events carry none of the
response metadata fields. `busy` and `fault` always use `status: "error"`;
neither operation can be encoded as a successful response.

The Phase186-B authority freezes exactly 27 positive limits:

| Limit | Value |
| --- | ---: |
| `maxConnections` | 9 |
| `maxDataSessions` | 1 |
| `maxProbes` | 8 |
| `maxContracts` | 64 |
| `maxOutstandingRequests` | 8 |
| `maxReplayEntries` | 16 |
| `maxReplayBytes` | 67239968 |
| `maxTombstones` | 32 |
| `fixedFrameBytes` | 16 |
| `maxHeaderBytes` | 65536 |
| `maxPayloadBytes` | 67108864 |
| `maxTransientBytes` | 134348832 |
| `maxInFlightBytes` | 134348832 |
| `maxQueuedBytes` | 268697664 |
| `maxTotalQueueDepth` | 128 |
| `maxPerContractQueueDepth` | 8 |
| `maxPerContractQueueBytes` | 134348832 |
| `reservedControlQueueDepth` | 8 |
| `reservedControlQueueBytes` | 1048576 |
| `controlBurstLimit` | 2 |
| `handshakeTimeoutMs` | 5000 |
| `partialFrameTimeoutMs` | 2000 |
| `readTimeoutMs` | 5000 |
| `writeTimeoutMs` | 5000 |
| `joinTimeoutMs` | 5000 |
| `shutdownTimeoutMs` | 10000 |
| `maxJsonDepth` | 64 |

Configured header and payload limits must fit the unsigned 32-bit envelope
lengths, and configured JSON depth cannot exceed 64.

The production Bridge runtime consumes this v2 session, lease, replay, and
queue authority. C# and C++ tests consume the same frozen limits, errors, and
scenario fixtures; successful parsing alone is not treated as runtime
enforcement evidence. The JSON fixture is a test oracle, not runtime
configuration or generated production source; both implementations retain
reviewed constants and the cross-language gates detect drift.
