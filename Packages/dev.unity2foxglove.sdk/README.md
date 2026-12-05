# Unity2Foxglove SDK

Stream Unity real-time data (Transforms, scene entities, camera frames, custom fields) to the [Foxglove](https://foxglove.dev) visualization platform via WebSocket.

## Version requirements

- Unity 6000.0 LTSC or later (developed on 6000.3.14f1 LTSC; compatible with 6000.0.74f1 LTSC)
- Editor + Standalone Player. Windows is verified for v1.9.7; macOS/Linux are intended targets but not yet verified.
- The [package manifest](package.json) declares four direct UPM dependencies: `com.unity.nuget.newtonsoft-json` 3.2.1, `com.unity.burst` 1.8.18, `com.unity.collections` 2.5.5 and `com.unity.mathematics` 1.3.2. Package Manager resolves these when you install the SDK.

## Quick install

In Unity Package Manager, choose **Install package from disk** (also called **Add package from disk**) and select `Packages/dev.unity2foxglove.sdk/package.json` in the repository checkout.

The repository's `Unity2Foxglove/` demo already has the following entry in its project manifest. If you manage another project's manifest by hand, merge the entry into its existing `dependencies` and adjust the `file:` path relative to that project's `Packages/` directory.

```json
{
  "dependencies": {
    "dev.unity2foxglove.sdk": "file:../../Packages/dev.unity2foxglove.sdk"
  }
}
```

## Package choices

**For most Unity projects, install only this SDK package.** It covers Foxglove
WebSocket streaming, FoxRun over WebSocket, MCAP recording/replay, sensors,
and services. ROS2 transports are opt-in companion packages, not prerequisites
for those workflows.

| If you need | Add alongside this SDK |
| --- | --- |
| Windows x64 Foxglove Cloud remote access | `dev.unity2foxglove.remotegateway.win64`. [Gateway setup](../dev.unity2foxglove.remotegateway.win64/README.md) |
| ROS2 through the localhost sidecar bridge | `dev.unity2foxglove.ros2bridge`. [Bridge sample and sidecar setup](../dev.unity2foxglove.ros2bridge/Samples~/Ros2BridgeSample/README.md) |
| Direct native ROS2 using packaged standard messages | `dev.unity2foxglove.ros2forunity` and exactly one `dev.unity2foxglove.ros2forunity.runtime.<distro>.win64` package. [Runtime selection](../dev.unity2foxglove.ros2forunity/README.md#runtime-selection) |
| Direct native ROS2 using generated custom FoxRun DTOs | The adapter, one runtime, and interface source and typesupport generated for your DTOs and distro. The included `dev.unity2foxglove.foxrun.ros2.interfaces` and `dev.unity2foxglove.foxrun.ros2.interfaces.typesupport.<distro>.win64` packages cover the [custom interface sample](../dev.unity2foxglove.ros2forunity/Samples~/FoxRun%20Custom%20ROS2%20Interface/README.md). |

Do not install multiple packaged ROS2 runtimes or multiple custom typesupport
add-ons in one Unity project. The full selection matrix, including the
external ROS2 For Unity alternative, is in the
[repository package-combination guide](../../README.md#package-combinations).

## Minimal usage

1. Add **FoxgloveManager** to an empty GameObject and **FoxgloveTransformPublisher** to the object you want to track.
2. Enter Play Mode and connect Foxglove Desktop to `ws://127.0.0.1:8765`. Select `/tf` in Raw Messages, then move or rotate the object and observe the transform update.
3. For a ready-made 3D and camera example, import **Basic Visualization** from the SDK's **Samples** tab in Package Manager and open `Scenes/BasicVisualization.unity` from the imported sample. [Sample guide](Samples~/BasicVisualization/README.md)

To publish a custom topic, save the following as `MyLogger.cs`, attach it to the object and select `/debug/position` in Raw Messages during Play Mode.

```csharp
using UnityEngine;
using Unity.FoxgloveSDK.Components;

public partial class MyLogger : MonoBehaviour
{
    [FoxRun("/debug/position")]
    private Vector3 _pos;

    private void Update()
    {
        _pos = transform.position;
    }
}
```

## Features

- Structured data publishing (FrameTransform, SceneUpdate, CompressedImage)
- Typed sensor publishers for PointCloud, LaserScan, and CameraCalibration
- `[FoxRun]` attribute for generated fixed-rate, change-driven, interval, and explicit trigger publishing
- FoxRun `Publish`, `Subscribe`, and `PublishAndSubscribe` over Foxglove WebSocket with JSON, Protobuf, or typed schemaless MessagePack; typed MessagePack authoring uses the maintained FoxRun Publish extension
- MCAP recording and replay (LZ4/Zstd compression)
- Paused replay scrubbing with Unity scene snapshot updates and bounded panel-history rebuilds
- Managed WebSocket backpressure for slow clients
- Optional Unity-native WSS/TLS mode and lightweight shared query-token gate
- Parameters remote read/write
- Service remote invocation
- IL2CPP standalone build support
- Coordinate system conversion (LeftHand/RightHand)

## Security note

Inspector-entered local gate secrets such as WSS certificate passwords, shared
WebSocket tokens, replay cursor bearer tokens, and Remote MCAP bearer tokens
are serialized into Unity scenes or prefabs. Use them for local development and
manual acceptance only, and avoid committing real production secrets.

For these manager secrets, non-empty environment variables take priority over
Inspector fallback values:

| Secret | Environment variable | Inspector fallback |
|---|---|---|
| Shared WebSocket token | `FOXGLOVE_SHARED_TOKEN` | `Shared Token` |
| WSS certificate password | `FOXGLOVE_CERTIFICATE_PASSWORD` | `Certificate Password` |
| Replay cursor bearer token | `FOXGLOVE_REPLAY_CURSOR_TOKEN` | `Replay Cursor Bridge Token` |
| Remote MCAP bearer token | `FOXGLOVE_REMOTE_MCAP_TOKEN` | `Remote MCAP Bearer Token` |

## Full documentation

See [Documentation~/README.md](Documentation~/README.md).

## Component MessagePack acceptance

The [Component MessagePack scene](../../Unity2Foxglove/Assets/Scenes/ManualAcceptance/Phase189ComponentMessagePackAcceptance.unity) exercises scalar, nested, JPEG, and point-cloud publishers. Restart the Manager after changing a topic or encoding. Custom clients and extensions receive schemaless MessagePack bytes. `ProtobufPublisher` uses Protobuf, and provider-only modes are outside this check. Run the [manual acceptance helper](../../Scripts/smoke/websocket/phase189_component_messagepack_manual.py) for the scene and its [WebSocket probe](../../Scripts/smoke/websocket/phase189_component_messagepack_probe.py).
