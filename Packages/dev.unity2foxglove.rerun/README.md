# Unity2Foxglove Rerun Adapter (`dev.unity2foxglove.rerun`)

Optional Rerun telemetry output Provider (`unity2foxglove.rerun`) for `dev.unity2foxglove.sdk`.

## Manual

- [Installation and Dependencies](Documentation~/en/01_Installation_and_Dependencies.md)
- [Multi Endpoint and Rerun Only Workflow](Documentation~/en/02_Multi_Endpoint_and_Rerun_Only_Workflow.md)
- [Time Coordinates and Custom Mappers](Documentation~/en/03_Time_Coordinates_and_Custom_Mappers.md)
- [Troubleshooting and Limitations](Documentation~/en/04_Troubleshooting_and_Limitations.md)
- [Multi-Endpoint Telemetry sample](Samples~/MultiEndpointTelemetry/README.md)

## Host Project Installation (Route A)

Use the SDK and adapter from the **same checkout**. The published SDK v1.9.7
lacks `IFoxRunOrdinaryValueSession`. The example assumes a Unity host at
`<checkout>/Host`. Put the dependencies in `Host/Packages/manifest.json`
and adjust both local paths if the host lives elsewhere. Keep the Rerun
Git URL in the host manifest. Update the adapter's SDK dependency together
with the core version before publishing a release.

```json
{
  "dependencies": {
    "dev.unity2foxglove.sdk": "file:../../Packages/dev.unity2foxglove.sdk",
    "dev.unity2rerun.sdk": "https://github.com/JianbinLiu-CFLab/unity-rerun-sdk.git?path=/Packages/dev.unity2rerun.sdk#2f302f1a567fd9a4068ea9dc3a479c2c1f09079f",
    "dev.unity2foxglove.rerun": "file:../../Packages/dev.unity2foxglove.rerun"
  }
}
```

The adapter's `package.json` declares `"dev.unity2foxglove.sdk": "1.9.7"`,
kept in step with the core version by `Scripts/release/bump_version.py`. It is
not an install target: published v1.9.7 predates `IFoxRunOrdinaryValueSession`.
Keep the local SDK path until a release that includes it is published.

When `dev.unity2foxglove.sdk` and `dev.unity2rerun.sdk` are installed in the same Unity project, add the following scripting define symbol in **Project Settings -> Player -> Scripting Define Symbols** for your target platform:

```text
UNITY2RERUN_USE_EXTERNAL_SHARED_DEPS
```

This disables the duplicate copies of `Google.Protobuf` (`3.29.3`), `K4os.Compression.LZ4` (`1.3.8`), and `K4os.Hash.xxHash` (`1.0.8`) bundled inside `dev.unity2rerun.sdk` so `dev.unity2foxglove.sdk` remains the sole active owner across Editor, Win64, and Linux64 targets.

## FoxRun output

Select the Foxglove Manager and tick **Rerun** under **Data Transport →
Publish Data → Publish Destinations**. The Manager adds the Rerun Transport
Provider to its GameObject and shows the provider settings there. To select
`unity2foxglove.rerun` only on individual topics, add the component yourself.
A topic without explicit IDs inherits the Manager defaults. The following
declaration selects both outputs even when the Manager defaults to WebSocket.

```csharp
[FoxRun("/robot/velocity", PublishTransportIds = new[] {
    FoxgloveWebSocketTransport.Id, "unity2foxglove.rerun"
})]
private float Velocity => _velocity;
```

To record without a WebSocket listener, select only the Rerun provider,
disable Foxglove output and use inherited topics. Rerun accepts publish
operations only. Explicit delivery policies and subscriptions are rejected.

| Captured value | Rerun output |
| --- | --- |
| Signed and unsigned integers, float, double | Scalar. Integers outside the inclusive range ±2^53 are rejected to prevent silent rounding. |
| bool | Scalar 0 or 1 |
| string | TextLog at INFO level, up to 64 KiB of valid UTF-8 |
| Vector2, Vector3 | Transform3D translation with identity rotation. Vector2 uses zero Z. |
| Quaternion, Pose | Transform3D with finite translation and unit rotation |

Single members use `telemetry/<topic>`. Grouped members have a child
entity per field. Unsupported members produce a rejection and other fields
still publish. The capture thread uses the generated accessors and never
decodes Foxglove wire data. Unity positions become (x, y, -z) and rotations
become (-x, -y, z, w). Canonical Transform3D payloads are already right-handed.

The Manager supplies one nanosecond timestamp to the capture. Rerun stores it
as `source_time`. The `log_tick` timeline preserves a generated object
sequence when available. Other generated captures use a zero-based per-topic
counter that restarts with each Manager transport session. Ordinary sensor
publishers supply their own sequence starting at one. MCAP assigns a separate
per-channel sequence on recording. Drops and suppressed outputs can make
recorded message counts differ.

## Clocks and replay

| Clock | Recording contract |
| --- | --- |
| ROS header with an epoch stamp | RosHeader writes the sensor stamp to `source_time` as a timestamp. |
| ROS simulation or a bag with relative stamps | RosSimulation writes a duration to `sim_time`. A seek can move it backwards. |
| Unity elapsed time | Pass nanoseconds and `RerunTimeDomain.UnityMonotonic` to `RerunTimelineBuilder.TryBuild` for the `unity_time` duration. |
| Manager UTC | Ordinary and generated captures use `source_time` in Unix nanoseconds. |
| Rerun diagnostics | `log_time` records UTC when the adapter builds the snapshot. `log_tick` is the capture sequence described above. |
| MCAP | Compare message LogTime to `source_time` only for the same event in the same clock domain. |

The Native router uses the configured clock for its lifetime. Use separate
routers for different clocks. The adapter does not infer an epoch from a
value or subscribe to `/clock`. Matching recording timestamps establish
fidelity of the captured event, without measuring hardware synchronization.

Manual `PublishJson`, `PublishProto` and `PublishMsgPack` calls stay on the
Manager's existing channels, MCAP recorder and optional `IFoxgloveMirrorSink`.
The adapter leaves an installed mirror in place. Use a typed publisher or
generated source for Rerun. With **Disable Live Publishers** active during
MCAP replay, the Manager suppresses manual writes, ordinary and generated
fanout, and Native ingress. A selected recorder may create an empty stream.
Stopping only WebSocket leaves the other selected providers running.
Disable the Manager to retire all outputs before changing the selection.

## Live streaming and independent recording

`FileOnly` is the default. To send data to a Viewer, install the native
dependencies for Cysharp YetAnotherHttpHandler 1.11.5 in the host project
as described in the Rerun SDK prerequisites. Configure the provider before
starting the Manager. In the Editor, **Open Rerun Viewer** starts the installed
`rerun` command for a `rerun+http` endpoint on this computer. Start a Viewer on
another computer yourself. The provider never launches or closes a Viewer
process at runtime.

```csharp
provider.ConfigureOutput(
    Unity.RerunSDK.Core.RerunOutputMode.FileAndLive,
    "robot", "Captures/robot.rrd", viewerEndpoint,
    reconnect: true, maximumQueueMessages: 256,
    maximumQueueMegabytes: 16, shutdownTimeoutMilliseconds: 1000);
```

Use `rerun+http://127.0.0.1:<port>/proxy` with the port of the running
Viewer. Remote endpoints require HTTPS. Use `LiveOnly` with a null path
to omit local recording. File paths are unique per generation. Viewer
startup and reconnect run in the background. Each new connection receives
StoreInfo for the same recording. A disconnected Viewer can miss data.

Each sink has its own count and byte budget. If only one has capacity,
the other can drop the sample. The live sink also limits a single message
to 4 MiB. In LiveOnly, the ingress router checks the estimated size of the
point cloud against this limit before copying it. FileAndLive can still
record a larger cloud when the file budget permits. The queue budgets
exclude encoder scratch space and in-flight I/O.
The Manager reports a degraded session when only one output is ready.
Read `IRerunProviderDiagnosticsSource.OutputDiagnostics` from the captured
session for each sink. `File.Written` counts completed backend writes.
`LiveAccepted` counts admission, `Live.SentDataCount` counts completed
local stream writes and `LiveUnsent` counts failed in-flight writes.
`Live.DroppedCount` includes rejected and discarded queued data.
Only the receiver can confirm what arrived. Check `File.StopTimedOut`
and `LiveStopTimedOut` after stop. A blocked filesystem call can finish
after the shutdown budget expires.

## Unity sensor output

Choose `unity2foxglove.rerun` in the Manager default publish list. Ordinary
publishers use this list even when an unrelated FoxRun topic overrides it.
Enable recording on the Foxglove output for paired MCAP and RRD captures.
For RRD alone, disable Foxglove output and leave the Rerun provider enabled.
A selected sensor reuses the same capture timestamp and payload for its
outputs. The adapter reads typed values before wire serialization.

| Input | Rerun representation | Limits |
| --- | --- | --- |
| FrameTransform | Transform3D at `frames/<child>` with an explicit parent frame | Use distinct, nonempty parent and child IDs. Parent transforms may arrive later. |
| JPEG camera | EncodedImage below `frames/<frame>/optical/pinhole/image/<topic>` | Preserves compressed bytes. Raw RGB and H.264/H.265 are unsupported. |
| Camera calibration | Pinhole under the same optical frame as the image | Use matching frame IDs, positive focal lengths, zero skew and zero distortion. Empty, none and plumb_bob models are accepted. Each calibration retains its timestamp, even when a delayed sample arrives between two identical calibrations. |
| Raw and packed point clouds | Points3D with the same XYZ and color rules as Native PointCloud2 below | Identity pose for raw clouds. VirtualLidar uses forward-left-up data. Packed scans skip declared missing rays with NaN in all three coordinates. A sparse scan with all slots missing clears earlier points. A count mismatch rejects the scan. Draco is unsupported. |
| LaserScan | Points3D in the scan frame | Identity pose. The projection ignores invalid and nonpositive ranges while preserving beam angles. A nonempty scan with no usable ranges clears earlier points. |
| VirtualImu | Angular velocity and linear acceleration as scalar axes, plus valid orientation as Transform3D | The absolute world orientation is recorded under `sensors/imu/<frame>/<topic>/orientation` outside the moving frame hierarchy. Components use the shared sensor clock and enter the queue separately. |
| SceneUpdate | Boxes3D with half sizes and LineStrips3D with transformed vertices | Named, permanent entities with `frame_locked=true`. Enable **Frame Locked** on the cube publisher to follow its frame. The default is off. Rerun rejects the whole update if any entity needs a fixed pose at its capture time. An entity ID keeps its first frame on a topic; Rerun rejects a later update that moves it to another frame, and rejects an update that repeats an entity ID. Built-in cubes keep Unity XYZ sizes. Canonical forward-left-up sizes map to YZX. Each replacement writes both child paths, using empty batches to clear removed boxes or lines. Use unindexed line strips with a single color. No deletion, expiry, indexed geometry, line width or other primitives. |

For a packed VirtualLidar scan, `ReplaceOutput` sends the deskewed frame
to the selected providers at its reference time, even without a Native
listener. The deskew rate limit still applies. `RawAndDeskewedTopic`
keeps the raw frame in Rerun and the separate deskewed topic on Native.

Sensor topic segments omit one leading slash for absolute names. Relative
names start with `_R`. All other slashes are encoded as `_2F`, so `/front`,
`front` and `/front/` have distinct histories.

Frame path segments keep ASCII letters and digits. Other UTF-8 bytes use
`_HH` escapes. Forward-left-up coordinates map to `(-y, z, -x)`. The
camera optical frame rotates 180 degrees about X. A delayed JPEG that predates
the first optical transform also records the rotation at capture time.
Each repeated calibration adds a Pinhole row. If a different calibration
arrives late, the next recorded sample restores the correct intrinsics
at its original timestamp. Check the provider
diagnostic `RERUN_SENSOR` for unsupported modes and invalid input. It
clears when a value of the rejected type is accepted, or 5 seconds after
the last rejection, for example after a camera switches from H.264 to
JPEG. One
rejected shape rejects the scene update before writing. Queue saturation
can still drop individual rows of a multi-row measurement.

### Mapping an application value

Register an exact type on the provider before enabling its Manager. For a
project type named `Distance` with a `Millimeters` property, use

```csharp
provider.Mappings.RegisterScalar<Distance>(d => d.Millimeters * 0.001);
```

`RegisterText<T>` and `RegisterUnityPose<T>` accept converters returning
`string` and `UnityEngine.Pose`. These mappings apply to typed values supplied
by ordinary publishers and compatible generated producers. A session takes
a snapshot of its provider's mappings. Later registrations apply on the
next capture. Built-in mappings cannot be replaced.

## ROS2 sensor input

On a Windows host with ROS2 For Unity enabled, add `Ros2ForUnityIngressRouter`
to the Manager object and select `unity2foxglove.rerun` in the Manager's
default publish list. Assign the desired Native inbound bridges in the
Inspector before enabling the router. It can also find bridges on its own
GameObject. Keep one router per source. Disable Foxglove output to record
without opening a WebSocket. A Rerun selection on an unrelated explicit
FoxRun topic does not enable this route.

| Input | Coverage | Recorded representation |
| --- | --- | --- |
| ROS2 Native PointCloud2 | Supported | Little-endian XYZ by field offset and stride, with row padding removed by the bridge. Non-finite coordinates reject the cloud. Packed PCL rgb or rgba supplies color. Otherwise intensity is clamped to 0–255 and truncated for grayscale. The original intensity channel is not archived. |
| ROS2 Native CompressedImage | Supported | JPEG or PNG bytes and MIME type, without decoding or recompression. |
| ROS2 Native Imu | Supported | Available angular velocity and linear acceleration axes as scalars, plus a normalized orientation transform when valid. A covariance marker of -1 suppresses its measurement. All-zero covariance leaves it available. |
| ROS2 Bridge | Outside this route | Generated subscriptions deliver CDR to registered input callbacks. They do not raise the three Native frame events. |

ROS forward-left-up becomes right-up-back `(-y, z, -x)` once, including
the vector part of an IMU quaternion. Entities use
`ros2/<topic>/<points|image|imu>/frame_<frame_id>`. Non-alphanumeric UTF-8
bytes in the frame ID use `_HH` hex escapes. The ingress limit is 256
UTF-8 bytes. With the default RosHeader setting, `source_time` keeps the
ROS header nanoseconds delivered by the bridge, including zero. Select
RosSimulation before the router first starts for a simulated clock.
`log_tick` counts input captures per router
and session generation. Measurements from the same sample share a tick.

The router copies cloud and image bytes inside the bridge callback under
the bridge's `MaxFrameBytes` limit. Providers must treat the shared copy
as read-only. Only selected `IFoxRunIngressSession` receivers participate.
The source endpoint and the originating provider are excluded. The
existing Unity frame events remain independent of the recording. Disabling
the router or Rerun provider, stopping the Manager, or suppressing live
publishers during replay stops this delivery. Inspect `LastResult` and
`LastError` on the router for the most recent dispatch. A queue rejection
can leave a partial multi-axis sample since the writer admits each
component separately.

Rerun checks point clouds before requesting a shared copy or converting
points. Each captured provider session shares a single budget across its
routers. A cloud costs the larger of its point count and its compact
data length divided by 32 bytes, rounded up. This includes padding within
each point. By default the budget starts full at 262,144 units (at most
8 MiB) and refills by 1,000,000 units (at most 32,000,000 bytes) per
second of monotonic time. The Native bridge's separate frame limit still
applies. ROS timestamps do not replenish the budget. Set
**Maximum Ingress Points Per Frame** and **Maximum Ingress Points Per Second**
on the provider before starting the session. The writer queue byte limit
also applies. An oversized cloud or one without enough available units
is rejected in full for Rerun. Other selected receivers, images and IMU
samples can still proceed. The Native bridge's initial copy and
`FrameReceived` delivery are independent of this budget.

## Recording lifecycle

Invalid configuration rejects registry capture. The registry freezes all
selected configurations before starting the outputs. An RRD open failure
appears in the Rerun publish status as `Failed` with diagnostic
`RERUN_OUTPUT`. Other providers stay available. A direct
`TryCaptureSession` call still requires a running output.

Each generation records to a unique
`<stem>.<yyyyMMdd-HHmmssfff>-g<generation>-<guid>.rrd` file.
The writer queue caps both bytes and message count. Slow disks can cause
drops, which appear in the session diagnostics. Shutdown has a bounded wait.
On timeout, the worker retains ownership and releases its resources when
the outstanding write returns (unity-rerun-sdk PR #24).
