# Terun Publish, Subscribe, and Full Duplex

## 1. Purpose

Terun exposes small Unity fields and properties as generated transport
contracts. It supports outbound telemetry, inbound control values, and an
explicit full-duplex mode without handwritten publisher or subscriber
components.

Use it for debug state, numeric plots, commands, small DTOs, and explicit event
snapshots. Use dedicated publisher components for large images, point clouds,
meshes, or other high-throughput binary data.

## 2. Smallest Example

```csharp
using UnityEngine;
using Terun;
using Unity.FoxgloveSDK.Components;

public partial class RobotTelemetry : MonoBehaviour
{
    [Terun("/topic")]
    private Vector3 _position;

    private void Update()
    {
        _position = transform.position;
    }
}
```

`[Terun("/topic")]` means `Publish`, `FixedRate`, 10 Hz. The containing
class must be `partial`, the topic must start with `/`, and the value must have
a supported generated wire shape.

## 3. Declaration Grammar

Import the short flow and policy vocabularies in files that use explicit
options:

```csharp
using Terun;
using Unity.FoxgloveSDK.Components;
using static Terun.TerunFlow;
using static Terun.TerunPolicy;
```

Then declarations stay compact:

```csharp
[Terun("/robot/pose")]
private PoseState _pose;

[Terun("/robot/command", Mode = Subscribe, Policy = Change, Hz = 30)]
private RobotCommand _command;

[Terun("/debug/state", Mode = PublishAndSubscribe,
    Policy = FixedRate, Hz = 10,
    Encoding = TerunEncoding.Protobuf)]
private DebugState _debugState;
```

### Flows

| `Mode` | Meaning |
|---|---|
| `Publish` | Unity is the source and sends the current value. This is the default. |
| `Subscribe` | One selected external endpoint is the source; Unity applies accepted values on the main thread. |
| `PublishAndSubscribe` | Both directions are generated. This is intended for debugging and integration, not as the normal production default. |

One subscription declaration resolves to exactly one Provider ID. Publishing
may fan out to zero or more Provider IDs.

### Policies

| `Policy` | Publish behavior | Subscribe behavior |
|---|---|---|
| `FixedRate` | Sends the current value on each eligible cadence. | Applies when a newer staged value exists; it never reapplies stale state just because a timer fired. |
| `Change` without `Hz` | Sends the first value and later semantic changes. | Applies changed input at the next main-thread opportunity, bounded by the maximum subscribe rate. |
| `Change` with `Hz` | Sends changes plus a heartbeat at `Hz`. | Applies changes immediately and may refresh a newly received equal duplicate at `Hz`; it never invents a duplicate from stale input. |
| `Trigger` | Sends only when the generated publish trigger is called. | Keeps the newest staged value until the generated apply trigger is called. |

`Trigger` cannot be combined with an explicit positive `Hz`; the source
generator reports `TERUN609` instead of silently ignoring either setting.

`Tolerance` controls the change threshold for supported floating-point and
vector values. `Change + Hz` supplies the heartbeat without a second policy.
`OnlyIf` names one bool field, property, or zero-argument method and expresses
one positive gate. Members on the same topic must agree on `Policy`, `Hz`,
`Tolerance`, and `OnlyIf`; otherwise the generator reports `TERUN005`.

## 4. Rate and Admission Controls

`Hz` is a boundary cadence, not a transport discovery setting:

- Publish: maximum generated publication cadence.
- Subscribe: maximum main-thread application cadence after transport admission.
- PublishAndSubscribe: the same explicit value governs each direction
  independently.

When `Hz` is omitted, fixed-rate publish resolves to 10 Hz and fixed-rate subscribe inherits the
Manager's frozen **Default Subscribe Rate Hz** (10 Hz by default).

Under **Foxglove Manager > Data Transport > Subscribe Data > Subscription
Delivery**, two adjacent controls have different jobs:

- **Default Subscribe Rate Hz** is 10 Hz by default and is inherited only by
  fixed-rate declarations without a positive `Hz`.
- **Maximum Subscribe Rate Hz (per Topic)** is the hard source-neutral
  admission ceiling for every selected input Provider. Excess messages are
  dropped before avoidable DTO decode or transport-owned copy work.

A declaration override cannot exceed the admission ceiling. Accepted input is
bounded latest-wins: if Unity cannot apply every value, the newest owned value
replaces the older pending value.

### Performance Evidence

The repository performance baseline exercises the public admission path at a
bounded 1000 Hz ceiling. Large-payload evidence uses 1 MB payloads across one
and four WebSocket clients plus an uncompressed MCAP sink. The benchmark keeps
allocation and generation-collection ceilings finite so a regression fails the
gate instead of being hidden by an unlimited throughput-only run. A production
scene should still use explicit backpressure and admission controls for large
payloads rather than treating the benchmark as a delivery guarantee.

## 5. Subscribe Data

Subscribe Data is an external control surface and is disabled by default.
Enable **Terun Subscriptions** in the Manager before entering Play Mode.

Prefer an input-buffer member and validate it in normal Unity code:

```csharp
using UnityEngine;
using Terun;
using Unity.FoxgloveSDK.Components;
using static Terun.TerunFlow;
using static Terun.TerunPolicy;

public partial class SpeedController : MonoBehaviour
{
    [Terun("/control/target-speed", Mode = Subscribe,
        SubscribeTransportId = FoxgloveWebSocketTransport.Id,
        Policy = Change, Hz = 30,
        Encoding = TerunEncoding.JSON)]
    private float _requestedTargetSpeed;

    private void Update()
    {
        var safeTarget = Mathf.Clamp(_requestedTargetSpeed, 0f, 10f);
        ApplyValidatedTarget(safeTarget);
    }
}
```

Inbound targets must be writable. Generated allowlists, payload bounds,
encoding checks, Provider checks, transport admission, owned latest-wins
staging, and main-thread application all remain in force. A non-loopback
listener remains fail-closed unless the Manager's explicit remote-input and
authentication policy allows it.

## 6. Directional Providers and Encoding

Omit `PublishTransportIds`, `SubscribeTransportId`, or `Encoding` to inherit
the relevant frozen Manager profile. A full-duplex declaration may inherit
different Foxglove encodings for publish and subscribe; an explicit
`Encoding` applies to every Foxglove WebSocket direction selected by that
declaration.

```csharp
[Terun("/control/command", Mode = PublishAndSubscribe,
    Encoding = TerunEncoding.Protobuf)]
private DriveCommand _command;
```

`SubscribeTransportId` chooses the one input Provider.
`PublishTransportIds` accepts one or more stable Provider IDs and replaces,
rather than extends, the Publish Profile default:

```csharp
[Terun("/robot/state",
    PublishTransportIds = new[] { FoxgloveWebSocketTransport.Id })]
private RobotState _state;
```

The core SDK owns `foxglove.websocket`. Optional transport packages install
their own Provider component, stable ID, Inspector contribution, analyzer, and
transport-specific documentation. A missing, duplicate, unavailable, or
capability-incompatible Provider fails closed; it never falls back to another
route.

JSON, Protobuf, and MessagePack are Foxglove wire encodings. MessagePack
supports `Publish`, `Subscribe`, and `PublishAndSubscribe` on the Foxglove
WebSocket direction. Its live channels use `message_encoding=msgpack` with
empty schema fields. MCAP preserves the exact payload bytes on a channel with
schema id zero and no associated Schema record; unrelated JSON or Protobuf
channels in the same recording may still own valid Schema records.

Typed MessagePack field discovery and editing requires the maintained
**Terun Publish** extension. Built-in Foxglove panels do not currently
visualize or author typed MessagePack. Other Providers consume their own
transport contracts rather than MessagePack bytes.
Provider selection, encoding, delivery intent, copy budget, maximum subscribe
rate, and directional default rates are frozen for the corresponding enabled
session.

## 7. Transport-Neutral Delivery Intent

Terun exposes portable delivery intent without naming a transport, runtime,
distribution, or middleware:

```csharp
[Terun("/robot/state",
    Reliability = TerunDeliveryReliability.BestEffort,
    Durability = TerunDeliveryDurability.TransientLocal,
    History = TerunDeliveryHistory.KeepLast,
    Depth = 7)]
private RobotState _state;
```

Reliability is `Reliable`, `BestEffort`, or `SystemDefault`; durability is
`Volatile`, `TransientLocal`, or `SystemDefault`; history is `KeepLast`,
`KeepAll`, or `SystemDefault`. `Depth` must be positive and is legal only with
Keep Last. Each selected Provider either maps the frozen intent or rejects the
session; core does not infer transport-specific defaults.

## 8. Explicit Triggers

Publish triggers set the value first and then call the generated
`Terun_Publish_<member>()` method:

```csharp
using UnityEngine;
using Terun;
using Unity.FoxgloveSDK.Components;
using static Terun.TerunPolicy;

public partial class StateReporter : MonoBehaviour
{
    [Terun("/events/state", Policy = Trigger)]
    private string _state;

    private void OnEnable()
    {
        _state = "enabled";
        Terun_Publish_state();
    }
}
```

Subscribe triggers stage the newest input without changing the Unity member
until user code calls `Terun_Apply_<member>()`. Generated trigger methods are
main-thread-oriented; worker callbacks should marshal to the Unity main thread
before invoking them.

## 9. Full Duplex

`PublishAndSubscribe` generates independent publish and apply schedules from
one declaration. Applying an inbound value marks that exact version so it is
not immediately echoed as a fresh outbound change; a later local mutation can
publish normally. Use this mode for debug loops and integration probes where
both sides understand the ownership rule. Prefer separate `Publish` and
`Subscribe` declarations for production authority boundaries.

## 10. Bounded Input Streams

Ordinary subscribed fields are bounded latest-wins state. Use the explicitly
opted-in `TerunStream<T>` shape when user code needs an ordered, finite batch
of high-rate input:

```csharp
using Terun;
using Unity.FoxgloveSDK.Components;
using static Terun.TerunFlow;

public partial class ControlSamples : MonoBehaviour
{
    [Terun("/control/samples", Mode = Subscribe,
        SubscribeTransportId = FoxgloveWebSocketTransport.Id)]
    private TerunStream<ControlSample> _samples =
        new TerunStream<ControlSample>(
            new TerunStreamOptions(
                capacity: 32,
                maxInputHz: 1000,
                maxBatch: 16,
                overflow: TerunStreamOverflowPolicy.DropOldest));

    private void Update()
    {
        _samples.Drain(sample => Process(sample));
    }
}
```

A stream declaration is one initialized, non-static field with exactly one
`Subscribe` attribute. `SubscribeTransportId`, Foxglove `Encoding`, and
transport-neutral delivery intent are legal. `PublishTransportIds`, `Policy`,
`Hz`, `Tolerance`, and `OnlyIf` are not: stream admission and user-driven
consumption replace ordinary field scheduling.

For MessagePack input, a topic may contain ordinary members or exactly one
`TerunStream<T>`. Mixed ordinary/stream and multi-stream topologies are
unavailable. A multi-member publish or subscribe direction must also resolve
one normalized `Policy`, explicit/effective `Hz`, `Tolerance`, and `OnlyIf`
schedule tuple.

The parameterless stream uses capacity 1024, a finite 1000 Hz admission
ceiling, maximum batch 128, and `DropOldest`. `Drain(Action<T>)` retains stream
ownership, invokes at most `MaxBatch` callbacks, and disposes each value after
its callback; the callback must not retain the value. `TryTake` and
`TryTakeLatest` instead transfer one `TerunStreamSample<T>` lease to the
caller, which must dispose it. `Stats` exposes saturating received, admitted,
drained, taken, overflow, rate-drop, high-water, clear, and disposal
diagnostics without per-message logging. Streams remain Subscribe-only.

## 11. Aggregate Messages

`[TerunMessage]` remains an aggregate publish form. It uses the same `Policy`
vocabulary but does not expose a partial inbound mode.

```csharp
using Terun;
using Unity.FoxgloveSDK.Components;
using static Terun.TerunPolicy;

[TerunMessage("/robot/summary", Policy = Change)]
public partial class RobotSummary
{
    [TerunField("battery")]
    private float _battery;
}
```

## 12. Foxglove Workflow

1. Add the component and a `FoxgloveManager` to the scene.
2. Configure Publish Data and, when needed, Subscribe Data before Play Mode.
3. Enter Play Mode.
4. Connect Foxglove to `ws://127.0.0.1:8765`.
5. Use Topics, Raw Messages, or Plot for output.
6. Use the optional **Terun Publish** extension for generated writable JSON,
   Protobuf, and MessagePack subscription contracts.

The panel discovers contracts through `/terun/subscription-contracts`; it
does not guess topics or encodings. Protobuf and MessagePack input use binary
MessageData and do not fall back to JSON. MessagePack rows retain a logical
type shape for the custom panel while their wire schema fields remain empty.
When a legacy manifest predates version 3, the service returns an empty catalog
and a `catalogUnavailableReason`. Regenerate the Terun manifest to enable
discovery. Previously generated input routes can still receive messages.

## 13. Generated Evidence and Player Builds

The Roslyn generator is the authoring authority. Editor Play Mode refreshes the
canonical descriptor, manifest, hashes, and runtime schema info, and so does the
step before a Player build. The generated partial classes exist only in memory:
Unity runs the generator for the Editor and for the Player, in every assembly that
references `Unity.FoxgloveSDK`, including your own asmdefs. No reference to an
Editor assembly is needed. If the asmdef uses **Override References**, also add
`Newtonsoft.Json.dll` for `[TerunService]` and `Google.Protobuf.dll` for Protobuf
types. These
artifacts describe the resolved contract and support replay governance; they do
not create a second runtime declaration model.

The canonical manifest is deterministic governance evidence. Report-only
timestamps and warnings are excluded from its contract fingerprints, while the
generated manifest, descriptor, and hashes remain ignored
machine-local build state rather than versioned authoring input.

Editor Play Mode registers runtime schema info carrying the manifest hash used
as MCAP metadata and later replay drift evidence.

MCAP stores this evidence as `terun.schema`, including
`globalManifestHash`. A replay schema mismatch is handled by the Manager's
configured schema-identity guard instead of silently applying incompatible
Terun data.

The broader SDK schema manifest also catalogs Protobuf and installed Provider
contributions. That aggregate inventory is separate from replay governance,
which uses the Terun contract identity recorded with the MCAP.

The debug overlay is non-contract diagnostics. It is not included in canonical
hashes and is not a replay guard key.

During IL2CPP preprocessing, expect logs such as:

```text
[TerunBuildPreprocess] Generating Terun build artifacts...
```

MCAP records the external boundary representation. Replay compares the
recorded Terun schema identity with the current generated identity and
suppresses live Provider fanout while replay is authoritative.

## 14. Troubleshooting

| Symptom | Check |
|---|---|
| No topic appears | The class is `partial`, the topic starts with `/`, the component is enabled, and Play Mode is running. |
| Subscribe receives nothing | Enable subscriptions, verify the selected Provider and encoding, and inspect transport-admission diagnostics. |
| Input arrives but applies slowly | Check declaration `Hz` or the Manager's **Default Subscribe Rate Hz**. |
| Messages are dropped | Check **Maximum Subscribe Rate Hz (per Topic)**, payload bounds, encoding, and native copy budget. |
| Stream drops or retains fewer samples than offered | Check its finite `MaxInputHz`, capacity, overflow policy, `MaxBatch`, and `Stats`; every stream is intentionally bounded. |
| Trigger value does not move | Call the correct generated publish or apply trigger from the Unity main thread. |
| Full-duplex value does not echo immediately | One-shot suppression of the just-applied inbound version is intentional. |
| Editor works but Player does not | Inspect the build-preprocess logs and the compiler messages of the Player build. |

See [09_IL2CPP_Build_Guide](09_IL2CPP_Build_Guide.md) for Player verification
and [10_Architecture](10_Architecture.md) for generator and runtime ownership.
