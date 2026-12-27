# Unity2Foxglove

[![License](https://img.shields.io/badge/license-Apache%202.0-blue.svg)](LICENSE)
[![Unity](https://img.shields.io/badge/Unity-6000.0%2B-black?logo=unity)](https://unity.com/)
[![.NET tests](https://img.shields.io/badge/.NET%20tests-10.0-purple?logo=dotnet)](https://dotnet.microsoft.com/)
[![Release](https://img.shields.io/badge/release-v1.9.8-green)](https://github.com/JianbinLiu-CFLab/unity-foxglove-sdk/releases)
[![DOI](https://zenodo.org/badge/DOI/10.5281/zenodo.20112833.svg)](https://doi.org/10.5281/zenodo.20112833)
[![Tests](https://github.com/JianbinLiu-CFLab/unity-foxglove-sdk/actions/workflows/dotnet-tests.yml/badge.svg)](https://github.com/JianbinLiu-CFLab/unity-foxglove-sdk/actions/workflows/dotnet-tests.yml)
[![Docs Check](https://github.com/JianbinLiu-CFLab/unity-foxglove-sdk/actions/workflows/docs-check.yml/badge.svg)](https://github.com/JianbinLiu-CFLab/unity-foxglove-sdk/actions/workflows/docs-check.yml)

Unity2Foxglove is a Unity-focused SDK for live Foxglove visualization and control, MCAP recording/replay, generated FoxRun bindings, and optional ROS2 data exchange. The server runs in-process in Unity; the project is independent and is not an official Foxglove product.

![Unity live streaming to Foxglove](Pictures/Foxglove_Real_Streaming.gif)

## Quick Start

Unity2Foxglove does not require ROS for its core WebSocket, MCAP, Replay, or FoxRun workflows.

1. Add the package in Unity Package Manager with `Add package from disk...` and select:

   ```text
   Packages/dev.unity2foxglove.sdk/package.json
   ```

   Or use the Git URL:

   ```text
   https://github.com/JianbinLiu-CFLab/unity-foxglove-sdk.git?path=/Packages/dev.unity2foxglove.sdk#v1.9.8
   ```

2. Add `FoxgloveManager` to a scene and enter Play Mode.
3. In Foxglove, open a **Foxglove WebSocket** connection to `ws://127.0.0.1:8765`.
4. Add Topics, Plot, 3D, Camera, Parameters, or Service Call panels for the data you need.

For a ready-made project, open the `Unity2Foxglove` directory in Unity Hub. The Unity2Foxglove demo project contains the full manual-acceptance and combined-package workflows.

## What It Provides

| Area | Current capability |
| --- | --- |
| Live protocol | In-process managed WebSocket/WSS server with schemas, channels, time, status, graph, client publish, assets, parameters, services, and playback control. |
| FoxRun | AOT-safe generated field/property bindings for publish, subscribe, and debug-oriented full duplex; JSON, Protobuf, or typed MessagePack over Foxglove WebSocket, plus multi-sink output, single-source input, and main-thread apply. |
| MCAP | Indexed recording with LZ4/Zstd, attachments, schema evidence, bounded reading, seek/history, and Unity scene reproduction. |
| Foxglove replay control | Remote files plus the `Unity Replay Sync` panel let Foxglove Timeline and Plot seek drive the Unity scene. |
| Sensors | Transform, scene primitives, camera, IMU, laser scan, point cloud, camera calibration, raw/compressed point-cloud, and high-rate pipeline controls. |
| Data exchange | Independent Foxglove WebSocket, optional ROS2 Bridge, and optional ROS2 Native Providers; each supported Provider can publish and subscribe where the generated contract permits it. |

### FoxRun in One Minute

```csharp
using UnityEngine;
using Unity.FoxgloveSDK.Components;

public partial class RobotStateView : MonoBehaviour
{
    [FoxRun("/topic")]
    private RobotState _state;
}
```

That minimum declaration publishes at the frozen Publish Profile cadence
(10 Hz by default). The current direction, endpoint, QoS, trigger,
full-duplex, and stream grammar stays explicit:

```csharp
[FoxRun("/robot/command", Mode = FoxRunFlow.Subscribe,
    SubscribeTransportId = FoxgloveWebSocketTransport.Id)]
private RobotCommand _command;

[FoxRun("/robot/state",
    PublishTransportIds = new[]
    {
        FoxgloveWebSocketTransport.Id,
        "unity2foxglove.r2fu",
        "unity2foxglove.ros2bridge"
    })]
private RobotState _fanoutState;

[FoxRun("/events/reset", Policy = FoxRunPolicy.Trigger)]
private ResetEvent _reset;

[FoxRun("/debug/state", Mode = FoxRunFlow.PublishAndSubscribe)]
private DebugState _debugState;

[FoxRun("/control/samples", Mode = FoxRunFlow.Subscribe,
    SubscribeTransportId = FoxgloveWebSocketTransport.Id)]
private FoxRunStream<ControlSample> _samples = new FoxRunStream<ControlSample>();

private bool PublishReset() => FoxRun_Publish_reset();
```

One subscribed member resolves exactly one `SubscribeTransportId`; published
data may select zero or more `PublishTransportIds`. A configured missing,
duplicate, unavailable, or capability-incompatible Provider fails closed with
no fallback. Trigger declarations generate direction-specific
`FoxRun_Publish_*` and `FoxRun_Apply_*` methods. Full duplex is intended for
debug and integration loops; use separate one-way declarations for production
authority. `FoxRunStream<T>` is Subscribe-only, finite, and user-drained.

FoxRun MessagePack supports `Publish`, `Subscribe`, and
`PublishAndSubscribe` on the Foxglove WebSocket direction. Its live and MCAP
channels use `message_encoding=msgpack`, empty wire-schema fields, schema id
zero, and the exact generated payload bytes. Typed discovery and editing use
the maintained **FoxRun Publish** extension; built-in Foxglove panels do not
visualize or author typed MessagePack. ROS2 Native and ROS2 Bridge continue to
use generated ROS2 DTO/CDR contracts and never consume MessagePack bytes.
MessagePack input permits ordinary fields or exactly one `FoxRunStream<T>` per
topic, not a mixed or multi-stream topology; multi-member directions must also
share one normalized schedule.

The normal Foxglove WebSocket path needs only `dev.unity2foxglove.sdk`. Add
`dev.unity2foxglove.ros2bridge` for loopback sidecar publish and subscribe; it
does not require R2FU. Add the optional R2FU facade and exactly one runtime
only for direct in-process ROS2 Native input or output. The Bridge sidecar is
manually operated and is not a remote gateway.

See the [FoxRun user guide](Packages/dev.unity2foxglove.sdk/Documentation~/en/07_FoxRun_Zero_Code_Publishing.md)
for Subscribe, Providers, delivery intent, triggers, full duplex, and stream examples, and
the [shared-emitter architecture](docs/research-shared-emitter-architecture.md)
for the AOT boundary.

### Replay in One Minute

1. In `FoxgloveManager > MCAP Record & Replay`, choose a replay file.
2. Enable `Foxglove as Replay Timeline` and enter Play Mode.
3. Open the generated Foxglove URL as a Remote file.
4. Add `Unity Replay Sync` and keep sync enabled.
5. Play, scrub the Timeline, or seek from Plot; Unity follows the Foxglove cursor.

Foxglove owns interactive time. Unity applies ordered forward ranges during normal playback and latest-at snapshots for seeks; it does not claim deterministic physics/input simulation. See [Foxglove-owned timeline and scene reproduction](docs/research-remote-timeline-scene-reproduction.md).

## Package Combinations

**Most projects need only `dev.unity2foxglove.sdk`.** It is the complete
ROS-free product for Foxglove WebSocket streaming, FoxRun over WebSocket, MCAP
recording/replay, sensors, and services. Add the independent optional Bridge
package only when the project needs the loopback ROS2 sidecar.
Do not add a ROS2 runtime merely because a project publishes data to Foxglove.
ROS2 Bridge routing is independent from WebSocket routing and unselected by default.

The repository contains candidate packages for optional capabilities. A package
folder on disk is not an instruction to add it to a Unity project: only the
packages resolved by that project's `Packages/manifest.json` are active.

| Role | Package | Add it only when you need it |
| --- | --- | --- |
| Core | `dev.unity2foxglove.sdk` | Always, except for a Rerun project. This is the normal and sufficient Foxglove installation. |
| ROS2 Bridge | `dev.unity2foxglove.ros2bridge` | Loopback sidecar ROS2 publish and subscribe. It depends only on the core SDK and does not require R2FU. |
| Remote gateway | `dev.unity2foxglove.remotegateway.win64` | Preview Windows x64 Foxglove Cloud remote-access gateway. It depends on the core SDK and needs a Foxglove Pro or Enterprise plan. |
| ROS2 facade | `dev.unity2foxglove.ros2forunity` | Direct native ROS2 communication through ROS2 For Unity. It depends on the core SDK but has no runtime by itself. |
| ROS2 runtime | One of `dev.unity2foxglove.ros2forunity.runtime.humble.win64`, `dev.unity2foxglove.ros2forunity.runtime.jazzy.win64`, or `dev.unity2foxglove.ros2forunity.runtime.lyrical.win64` | Direct native ROS2 on Windows x64. Select exactly one distro. Lyrical Fast DDS versus Zenoh is a communication-mode setting, not another package. |
| Custom interface source | `dev.unity2foxglove.foxrun.ros2.interfaces` | Native ROS2 for generated custom FoxRun DTOs. This is a locked source and schema package, not a runtime. |
| Custom typesupport | The matching `dev.unity2foxglove.foxrun.ros2.interfaces.typesupport.<distro>.win64` | Only with the custom-interface source package and its same-distro runtime. Select exactly one add-on. |
| Rerun (separate product) | `dev.unity2foxglove.rerun` | Rerun Viewer streaming and `.rrd` recording without Foxglove. It does not use the core SDK and cannot be installed with it: compilation stops when a project contains both. |

Choose one active set rather than accumulating packages:

| Goal | Packages the Unity project must resolve | Do not add for this goal |
| --- | --- | --- |
| Normal Unity-to-Foxglove, FoxRun/WebSocket input, MCAP, or Replay | `dev.unity2foxglove.sdk` | Bridge and native ROS2 packages. |
| Loopback ROS2 sidecar publish and subscribe | Core + `dev.unity2foxglove.ros2bridge` | R2FU facade, runtime, static interface, and typesupport packages. |
| Windows x64 remote gateway | Core + `dev.unity2foxglove.remotegateway.win64` | ROS2 packages unless the project also has a separate native ROS2 need. |
| Direct native ROS2 using packaged standard messages | Core + `dev.unity2foxglove.ros2forunity` + exactly one matching runtime | Custom interface and custom typesupport packages. |
| Direct native ROS2 using generated custom FoxRun DTOs | Core + facade + exactly one runtime + `dev.unity2foxglove.foxrun.ros2.interfaces` + the exact matching typesupport add-on | Every other runtime and every other typesupport add-on. |
| Existing external ROS2 For Unity import | Core + facade + the external ROS2 For Unity runtime | All packaged `dev.unity2foxglove.ros2forunity.runtime.*` packages. |
| Rerun Viewer or `.rrd` recordings | `dev.unity2foxglove.rerun` | Core and every package above. |

From a repository checkout, compose the selected row before opening Unity. The
command writes the required `file:` references into the target project's
`Packages/manifest.json` in one step:

```powershell
python -m Scripts.package.compose_unity_manifest --project <unity-project-dir> --profile <core|bridge|gateway|native|native-custom> [--distro <humble|jazzy|lyrical>]
```

Use `--dry-run` to inspect the result without writing. The [`Unity2Foxglove/Packages/manifest.json`](Unity2Foxglove/Packages/manifest.json)
file is a working combined-project example, not a list to copy wholesale. As
a fallback, use Unity Package Manager's **Add package from disk...** command
for each `Packages/<package-id>/package.json` in the selected row. The Rerun row has
no profile, so always add that package with Package Manager. See the
[Rerun package guide](Packages/dev.unity2foxglove.rerun/README.md).
For Lyrical, choose `Zenoh (rmw_zenoh_cpp)` in the FoxgloveManager Inspector at
**Data Transport > ROS 2 Native Runtime (R2FU) — Shared** before entering Play
Mode. The [ROS2 For Unity package guide](Packages/dev.unity2foxglove.ros2forunity/README.md)
has the native-runtime prerequisites and switching details.

Never resolve two packaged ROS2 runtimes, two custom typesupport add-ons, or a
packaged runtime together with the legacy `Assets/Ros2ForUnity` runtime. Those
sets can load conflicting managed and native ROS2 libraries. For a custom DTO,
the source interface and matching add-on must both be present; the add-on does
not replace the source package. Select or switch the runtime before entering
Play Mode; after native ROS2 DLLs have loaded, restart the Unity Editor before
changing distro.

The `Unity2Foxglove` directory is the combined demo and manual-acceptance
project, not a package that application projects need to install.

### ROS2 Evidence Boundary

The Windows-local Unity Editor matrix has passed Humble/Fast DDS, Jazzy/Fast DDS, Lyrical/Fast DDS, and Lyrical/Zenoh. This is not Windows Player, Linux, macOS, cross-machine, or production redistribution certification.

Windows Firewall can block Fast DDS discovery traffic. Configure an inbound allow rule for the Unity process or use a Fast DDS Discovery Server where appropriate. WSL2 is usable only when the selected network/firewall topology is configured correctly.

### ROS2 Path Capability Matrix

The matrix below describes the maintained package paths. Each supported cell points to the implementation or behavior validation that owns the claim; `not supported` means there is no product path, and `unverified` means the repository does not claim an end-to-end result.

| Path | Standard messages out / in | FoxRun generated DTOs out / in | FoxRun custom interfaces | High-bandwidth outbound | Phase200 inbound | QoS control | RMW choice | Lifecycle and recovery |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Native R2FU (Windows x64) | Out: `sensor_msgs/msg/Image`, `CompressedImage`, `CameraInfo`, `PointCloud2`, and IMU/transform builders in `Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/`. In: `PointCloud2`, `CompressedImage`, and `Imu` bridges in the same directory; raw `Image` and generic standard-message inbound are not supported. | Supported in both directions by `Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun/Ros2ForUnityFoxRunPublisherBackend.cs`, `Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun/Ros2ForUnityFoxRunInboundBackend.cs`, and the native FoxRun lifecycle tests. | Supported only with the facade, one matching runtime, source package, and same-distro typesupport add-on; the readiness and catalog contracts are covered by `Packages/dev.unity2foxglove.sdk/Tests/Unit/Architecture/FoxRunRos2NativeBoundaryTests.cs` and `Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxRunCustomRos2InterfaceValidation.cs`. | IMU, camera, point cloud, and transform outbound paths are implemented by `Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityImuNativeBridge.cs`, the camera bindings, `Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityPackedPointCloudBridge.cs`, and `Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityTransformNativeBridge.cs`. | `PointCloud2` and `CompressedImage` use bounded latest-wins handoff; `Imu` uses a bounded FIFO handoff with a per-frame dispatch cap in `Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityPointCloud2InboundBridge.cs`, `Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityCompressedImageInboundBridge.cs`, and `Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityImuInboundBridge.cs`. At low Unity frame rates with sustained high-rate IMU input, the dispatch cap can let the FIFO grow and eventually drop oldest frames; drops are reported in bridge statistics. Transform inbound is not supported. | `Packages/dev.unity2foxglove.ros2forunity/Runtime/FoxRunRos2Qos.cs` and `Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun/Ros2ForUnityNativeQosMapper.cs` expose default, sensor-data, and resolved QoS fields; bridge behavior tests cover resolution and mapping. | Fast DDS and Zenoh are selectable through the chosen R2FU runtime and the FoxgloveManager ROS2 Native Runtime setting; see the runtime package guide. Other RMW combinations are unverified. | `Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityNativeBridgeLifecycleGate.cs`, `Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityNativeBridgeRecovery.cs`, and each native bridge's cleanup path cover enable/disable, runtime loss, and teardown. |
| `ros2bridge` loopback sidecar | Out: bundled CDR mappings for `sensor_msgs/msg/CompressedImage`, `CameraInfo`, and `PointCloud2` in `Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Decomposed/Ros2BridgeTransportProvider/Mapping.cs` and the sensor CDR builders. In: no generic public standard-message subscriber; inbound is available through emitted FoxRun CDR bindings only, so arbitrary standard-message inbound is not supported. | Supported in both directions for DTO shapes accepted by the bridge analyzer and CDR emitter; `Ros2BridgeSampleDuplex.cs`, `BridgePackageBoundaryTests.cs`, and `FoxRunRos2CustomCdrBehaviorTests` exercise the generated publish/subscribe contract. | Not supported: the sidecar path does not load the R2FU typesupport add-on. The bridge boundary test explicitly keeps the bridge analyzer independent from `dev.unity2foxglove.ros2forunity`. | Camera and point cloud neutral DTOs map to CDR; Foxglove transform schemas use the generated CDR registries. A dedicated IMU mapping is not supported. | Dedicated Phase200 high-bandwidth inbound is not supported on the sidecar path; use the native R2FU bridges or a future sidecar inbound extension. | Generated FoxRun contracts carry resolved QoS through `Ros2BridgeV2SessionCodec`; preparation and reconnect behavior are covered by `Ros2BridgePublisherPreparationTests`. | The Unity package does not select the sidecar process's RMW implementation; configure that process separately. Cross-RMW behavior is unverified here. | `Ros2BridgeRuntime`, `Ros2BridgeSessionState`, and generated-source registration provide reconnect, session retirement, and main-thread inbound pumping; live ROS2 sidecar acceptance remains unverified in hosted CI. |

## Documentation

| Goal | Document |
| --- | --- |
| Install and use the reusable package | [Package documentation](Packages/dev.unity2foxglove.sdk/Documentation~/README.md) |
| Run the full Unity demo | [Demo project guide](Unity2Foxglove/README.md) |
| Import the minimal sample | [Basic Visualization](Packages/dev.unity2foxglove.sdk/Samples~/BasicVisualization/README.md) |
| Import the full sample | [Full Demo Visualization](Packages/dev.unity2foxglove.sdk/Samples~/FullDemoVisualization/README.md) |
| Understand subsystem boundaries | [Architecture patterns](docs/architecture-patterns.md) |
| See completed and remaining work | [Roadmap](ROADMAP.md) |

Release and compliance: [v1.9.8 release notes](docs/releases/RELEASE_NOTES_v1.9.8.md) · [Changelog](CHANGELOG.md) · [Third-party notices](THIRD_PARTY_NOTICES.md)

## Support Boundaries

- Core WebSocket/MCAP: Windows is verified for v1.9.8; macOS and Linux are intended targets but are not yet certified for this release.
- WebGL is unsupported because the in-process server requires socket APIs unavailable on WebGL.
- Replay reproduces recorded scene state; it does not rewind physics, random state, external services, or arbitrary user scripts.
- The local token gate and development certificates are not a production identity/authorization system.
- ROS2 Bridge remains a manually operated localhost sidecar, not a remote deployment product.
- ROS2 For Unity runtimes are optional preview packages. A local Editor PASS does not imply every Player or network topology.

## Security Defaults

- Bind address defaults to `127.0.0.1:8765`.
- Browser WebSocket origins are rejected unless allowed; Foxglove Desktop's local-file origin is supported.
- WSS can load a project-supplied PFX. Verify generated CA fingerprints before trusting them.
- The shared query token is suitable only as a lightweight trusted-local/LAN gate.
- Do not expose parameter, service, client-publish, or replay-control surfaces to an untrusted network without an external production security boundary.
- Native ROS2 For Unity inbound bridges trust every participant that can publish their topics. The RMW allocates incoming messages before SDK size checks run, so use publisher authorization such as SROS2 and a verified RMW size limit when publishers are not trusted. See the [ROS2 For Unity IMU inbound security boundary](Packages/dev.unity2foxglove.ros2forunity/README.md#imu-inbound-security-boundary).

## Contributor Verification

Run the repository validation suite before changing protocol, generator, MCAP, package, or release behavior:

```bash
python Scripts/release/run_ci.py
```

All generated build, restore, test, Unity, CMake, and colcon output belongs below the repository `build/` root; it is not source-package content.

## Citation and License

For research use, cite [CITATION.cff](CITATION.cff) or the Zenodo Concept DOI [`10.5281/zenodo.20112833`](https://doi.org/10.5281/zenodo.20112833). Use the version-specific DOI from the relevant archived release when exact artifact reproduction matters. Research positioning and evidence boundaries are summarized in [PAPER.md](PAPER.md).

Unity2Foxglove is licensed under the [Apache License 2.0](LICENSE). It is an independent project that grew from experiments at [Construction Future Lab](https://cflab.de).
