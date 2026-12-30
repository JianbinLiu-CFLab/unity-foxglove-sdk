# Unity2Foxglove ROS2 For Unity

This optional package connects Unity2Foxglove to ROS2 For Unity. It supplies the facade API, native transport bindings, Editor setup and Package Manager samples. ROS2 For Unity runtime binaries are not bundled in the adapter (`bundleStatus: not_bundled` in the [adoption manifest](Compliance/ros2-for-unity-adoption-manifest.json)). Each Windows distro package supplies its native runtime and generated standard-message assemblies.

Projects upgrading from the former SDK-owned ROS endpoint and QoS API should
follow the [breaking package-boundary upgrade guide](Documentation~/Breaking-Package-Boundary-Upgrade.md).

## Installation

1. In Unity Package Manager, install the [core SDK](../dev.unity2foxglove.sdk/README.md) from disk, then select `Packages/dev.unity2foxglove.ros2forunity/package.json` from the checkout. The SDK is the adapter's only direct UPM dependency.
2. For packaged native ROS2 on Windows x64, choose exactly one active runtime for Humble, Jazzy or Lyrical before entering Play Mode. The [demo manifest](../../Unity2Foxglove/Packages/manifest.json) already selects the Jazzy Win64 runtime and its matching custom typesupport. See [Runtime selection](#runtime-selection) for other projects or distros.
3. Standard-message samples use the message assemblies in the runtime. For native PointCloud2 input, import the [ROS2 PointCloud2 Inbound sample](Samples~/ROS2%20PointCloud2%20Inbound/README.md). For your own Terun DTOs, generate the interface source from your contracts and build the matching distro-specific typesupport. The checked-in interface and typesupport packages cover the [Terun Custom ROS2 Interface sample](Samples~/Terun%20Custom%20ROS2%20Interface/README.md).

The separate `dev.unity2foxglove.ros2bridge` package provides the loopback sidecar transport. Its [ROS2 Bridge Sample](../dev.unity2foxglove.ros2bridge/Samples~/Ros2BridgeSample/README.md) covers that installation and startup path.

## Runtime process contract

The standalone runtime configures the process-wide ROS environment. Start Unity
with `ROS_DISTRO` unset so the runtime can record the distro and its owner PID.
It adds its Windows native plugin directory to `PATH` and its share prefix to
`AMENT_PREFIX_PATH`. These settings can persist after the native context closes.

The Manager Inspector's explicit RMW selection applies when entering Play Mode.
If it differs from the inherited `RMW_IMPLEMENTATION`, the Editor logs the two
values and the selected middleware. Humble and Jazzy bundle Fast DDS. Lyrical
also bundles Zenoh.

Select the runtime and communication mode outside Play Mode. After native initialization, restart the Editor before using a different distro or RMW. A fresh Editor can make its first selection and enter Play Mode directly.

### Node-creation lifecycle boundary

In `ros2cs` v1.1.0, `Ros2cs.CreateNode` can return an `INode` that was already disposed before return by a concurrent `Shutdown` or a creation-time log callback (minimal upstream reproduction: `ShutdownFromCreationLogCallbackDisposesTheNewNode` in `ros2cs/ros2cs_tests/src/CreateNodeTest.cs`).

The Windows `v1.1.0` runtime packages include a reproducible, hash-verified managed-source backport of `JianbinLiu-CFLab/ros2-for-unity` PR #59 (merge commit `b3848c559b98e6630a72bb536d85a09e966f24b0`) on top of the unmodified `v1.1.0` ZIP artifacts:

- **Creation-time checks:** `ROS2Node` rejects a native node that is already disposed when `Ros2cs.CreateNode` returns, and `ROS2UnityCore.CreateNode` and `ROS2UnityComponent.CreateNode` recheck the native node under their registration lock as the last step before publishing it to the executor. When either check observes disposal, `CreateNode` throws `ObjectDisposedException`, releases the unshared facade, and keeps the node name available.
- **Shutdown after the final check / registration:** `ros2cs` offers no atomic way to hold a node alive across shutdown, so a concurrent `Ros2cs.Shutdown` after the final check or after registration can still dispose the native node. That case is handled as a normal context shutdown of a registered node rather than a creation failure: subsequent facade entity calls fail, and removing the node through its owner (`TryRemoveNode` / `RemoveNode`) releases the facade.
- **Provenance and retirement:** Original `v1.1.0` ZIP release metadata and native binaries remain unchanged; backport provenance is recorded under `sourceBackports` in each runtime package's `RuntimeSupport/runtime-manifest.json` and mirrored in `Compliance/ros2-for-unity-adoption-manifest.json`. See `Scripts/ros2forunity/upstream_backports/README.md` for retirement steps once a future official R2FU ZIP includes the backported PRs.

### Removing entities while a callback blocks the executor

Removing a publisher, subscription, service, or client from a `ROS2Node` waits up to 250 ms for the running executor spin to finish. If a callback blocks that spin for longer, the removal returns `false` and can be retried.

The same packages backport `Brotarbeiter/ros2-for-unity` PR #61 (merge commit `6b2ec5f8c7a857df34a4383050307996802da33a`) on top of PR #59. All removals during one blocked spin share that 250 ms wait, so a retry in every frame no longer stalls every frame.

## Publish result contract

`IUnity2FoxgloveRos2Publisher<T>.TryPublish` returns `true` when the configured
ROS middleware accepted the publish call. It does not report subscriber count,
delivery, or observation by a peer; a valid publisher with zero subscribers may
therefore still return `true`. A `false` result means the SDK could not accept
the call and provides the local failure through `error`.

Local ROS2 command-line probes should use the repository-local `ros2-windows/` entrypoint, for example `ros2-windows/ros2_humble`, `ros2-windows/ros2_jazzy`, or `ros2-windows/ros2_lyrical`. Local ROS2 For Unity runtime ZIP inputs should use `r2fu-runtime-artifacts/<distro>/...`. These entrypoint directories keep machine-local installs and downloaded artifacts out of the package source tree.

For Fast DDS peers, check Windows Firewall rules for UDP discovery and data traffic on the interface that carries ROS2 traffic. WSL2 NAT can hide DDS discovery, and a VPN can change which interface carries the traffic. Verify delivery on the topology you intend to use, such as a physical Linux peer on the LAN or a bridged Linux VM.

ROS2 For Unity graph snapshots can be intermittent in `ros2 topic list`; use actual publish/subscribe data flow as the current acceptance signal.

## Package Composition

| Install set | Expected behavior |
|---|---|
| `dev.unity2foxglove.sdk` | Fully usable by itself for normal Foxglove WebSocket, MCAP, Replay, and Terun workflows. |
| Adapter and SDK, with no runtime | The facade is an API boundary only. It compiles and reports a missing runtime. It is not end-user ready for ROS2 publishing until a runtime supplies the backing implementation. |
| Distro runtime alone | Supplies ROS2 For Unity files and standard-message assemblies for Windows x64. It has no UPM dependency on the adapter or SDK. |
| Adapter + one matching Win64 runtime | Adds native ROS2 publish and subscribe to the SDK project. |
| Adapter + runtime + custom interface source and matching typesupport | Enables native Terun DTO contracts that match the interface lock. |

Each distro package includes a runtime manifest, a file inventory and third-party notices.

## Local Entrypoints

The repository intentionally keeps local ROS2 and ROS2 For Unity artifact inputs behind lightweight entry directories:

```text
ros2-windows/
  README.md
  ros2_humble
  ros2_jazzy
  ros2_lyrical

r2fu-runtime-artifacts/
  README.md
  humble/
  jazzy/
  lyrical/
```

Only the README files belong in git. The distro entries are local junctions,
symlinks, or restored artifact caches. Scripts should default to these
repo-local paths and allow explicit overrides when a developer or CI machine
uses a different cache location.

## Terun Native ROS2 Subscribe

The `Terun ROS2 Native Subscribe` Package Manager sample is the direct
Linux/ROS2-to-Unity input route for existing compiled ROS2 message types. It
does not use Foxglove Desktop, Foxglove WebSocket, or Terun Publish Data. The
sample exposes four explicit native `Subscribe` contracts. Its serialized
topic fields retain source-defined defaults and remain visible in the Inspector:

| Type | Inspector topic field | QoS |
| --- | --- | --- |
| `std_msgs/msg/String` | String Topic | Reliable |
| `geometry_msgs/msg/Twist` | Twist Topic | Reliable |
| `sensor_msgs/msg/Joy` | Joy Topic | SensorData / BestEffort |
| `sensor_msgs/msg/Imu` | Imu Topic | SensorData / BestEffort |

Resolve exactly one runtime package before entering Play Mode. After a runtime
or communication-mode change that follows native initialization, restart the
Editor; a loaded Windows native ROS2 runtime cannot safely be exchanged in the
same process. The supported Player target is WindowsStandalone64.

Unity and its Linux peer must use the same ROS distro, RMW implementation, ROS
domain, discovery topology, and compatible QoS. FastDDS (`rmw_fastrtps_cpp`)
and Zenoh (`rmw_zenoh_cpp`, Lyrical only) are separate modes, not fallback or
bridge paths. A Player has no Inspector-time runtime switch: choose the runtime
before building. Start the standalone Player with `ROS_DISTRO` unset. Set
`ROS_DOMAIN_ID`, discovery settings and any Zenoh configuration before its first
ROS2 initialization. Set `RMW_IMPLEMENTATION` to select a bundled middleware,
or leave it unset for Fast DDS.

The generated binding deep-copies each borrowed callback message before its
main-thread apply. Sample Inspector fields show bounded copied scalars, strings
and Joy arrays; do not retain callback message references.
`TerunRos2NativeCopyBudgetBytes` defaults to 4 MiB and is normalized to the
portable 1 KiB–256 MiB range. The native-copy budget is latest-wins and
intended for the small standard messages above, not for arbitrary large payload
benchmarks. A copied graph that exceeds it is not applied and is reported as a
bounded `CopyFailed` diagnostic; no WebSocket or alternate-transport fallback
is created.

The Linux acceptance helper treats a ROS2 CLI publication as peer-side
evidence only. With `--unity-log`, it accepts an applied marker only when it was
appended after that specific publication; String runs before Twist so the latter
can reuse the current correlation token. A full expected-negative verdict also
requires `--unity-ready-token` to identify Unity's current READY runtime/RMW
marker and a current positive contract baseline. Graph absence, a no-apply
window, or a matching `ROS_DOMAIN_ID` alone are never interoperability proof.

Custom asmdefs need references to `Unity.FoxgloveSDK`,
`Unity2Foxglove.Ros2ForUnity`, `Unity2Foxglove.Ros2ForUnity.Native`, and the selected runtime/message
assemblies. `FOXR2F007` means `R2FU generation requires the optional Native
assembly reference`; add the Native reference and let Unity recompile instead
of changing the contract to a WebSocket encoding.

ROS domain IDs are discovery isolation, not authentication. Configure network
controls and ROS2 security separately. This packaged-message sample supports
existing compiled `.msg` types and native `Subscribe`; generated custom
Terun DTO interfaces use the separate workflow below.

### IMU inbound security boundary

The native IMU inbound bridge rejects oversized `frame_id` values before the
generated managed message copy and bounds the queued frame-ID bytes. The
selected RMW/DDS implementation still allocates the native message during
`rcl_take` before this managed boundary runs. Treat participants that can
publish the configured IMU topic as trusted, or configure publisher
authorization such as SROS2 together with a verified serialized-size limit for
the selected RMW. Untrusted publishers are outside the SDK-only protection
boundary; this package does not claim an unverified Fast DDS or Zenoh parameter
as a native allocation limit.

For an opt-in DDS publisher authorization deployment, follow the [SROS2 inbound publisher trust guide](Documentation~/SROS2-Inbound-Publisher-Trust.md). The guide covers the advertised Fast DDS path, a clearly marked manual Cyclone DDS path when independently verified, process-wide Cyclone sample-size configuration, and the Zenoh security boundary.

## Terun Custom ROS2 Interfaces

The `Terun Custom ROS2 Interface` sample supports a locked, generated custom
ROS2 interface for native `Publish`, `Subscribe`, and
`PublishAndSubscribe` contracts. It is an optional R2FU path: the core SDK
remains ROS-free and no custom typesupport is inferred or downloaded at
runtime.

In the Manager's **Data Transport** section, select **ROS 2 Native (R2FU)** as a Publish destination or Subscribe source. Its provider panel exposes **Custom Terun ROS 2 Interface** for source generation and preflight. Resolve one runtime and the matching distro-specific typesupport add-on before entering Play Mode. A custom endpoint requires the interface source digest to match the selected add-on.

For a Windows-local Editor bring-up row, run the distro- and RMW-specific custom
ROS2 interface acceptance helper listed under
[Custom Terun ROS2 Interface Acceptance](../../Scripts/README.md#custom-terun-ros2-interface-acceptance)
in the repository `Scripts/README.md`. It
waits for a correlated custom String subscription before probing nested DTO,
sequence, and null/empty values. Its result is not Linux or Player
certification. Matching Linux and Player rows must be executed with the exact
locked source/digest and the same ROS distro, RMW, domain, discovery
configuration, and (for Lyrical Zenoh) explicit topology.

Custom P&S is deliberately echo-on-apply: same-origin native envelopes drop;
different or empty remote origins apply and may re-publish through the member's
normal policy with a new Unity origin. `FixedRate` feedback topologies are an
operator choice, not a hidden loop-prevention guarantee. Native custom inbound
receipts are not individually recorded to MCAP; they appear in MCAP only when
the normal publish policy later emits the external-facing output representation.
During MCAP replay, the replay-output suppression boundary stops both the live
WebSocket route and custom native ROS2 bus route, so replay does not emit a
second real-time ROS2 stream.

## Runtime selection

The ROS2 For Unity Runtime selector is in the `FoxgloveManager` Inspector under **Data Transport**. It discovers candidate runtime packages in the `Packages/` directory next to the Unity project folder. Use this sibling layout for your own project too. A runtime resolved from another location still needs a matching candidate in that directory for the selector to recognize it.

Outside Play Mode, use the active runtime dropdown labeled **Active Runtime** to select [Humble](../dev.unity2foxglove.ros2forunity.runtime.humble.win64/README.md), [Jazzy](../dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/README.md) or [Lyrical](../dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/README.md). The selector updates the current project's `Packages/manifest.json` and requests a package reimport. It checks both the manifest and `Packages/packages-lock.json` for runtime packages, including a runtime brought in by a typesupport dependency.

When the active runtime is Lyrical and the package contains the Zenoh payload, the Inspector also exposes a `Communication Mode` dropdown. `FastDDS (default)` sets `RMW_IMPLEMENTATION=rmw_fastrtps_cpp`; `Zenoh (rmw_zenoh_cpp)` sets `RMW_IMPLEMENTATION=rmw_zenoh_cpp` before ROS2 For Unity initializes. Zenoh mode is Lyrical-only and should be selected before entering Play Mode in a fresh Editor session.

FastDDS and Zenoh are separate ROS2 communication modes. They do not discover or exchange topics with each other. Keep Unity, ROS2 CLI probes, RViz2, and any external ROS2 nodes on the same RMW implementation, ROS domain, and discovery topology. For Zenoh validation, run Lyrical peers with `RMW_IMPLEMENTATION=rmw_zenoh_cpp`; FastDDS peers should keep `RMW_IMPLEMENTATION=rmw_fastrtps_cpp`.

Zenoh deployments also need a working Zenoh discovery path before Play Mode. For the local router topology used by the repository smoke tests, start the Lyrical router from the local ROS2 entrypoint, for example `ros2-windows/ros2_lyrical/Lib/rmw_zenoh_cpp/rmw_zenohd.exe`, or configure an equivalent peer/multicast topology for all participants. Selecting `Zenoh (rmw_zenoh_cpp)` in the Inspector only chooses Unity's RMW implementation. It does not start a router and does not bridge FastDDS traffic.

If the current Editor session has not entered Play Mode yet, you can switch runtime packages and enter Play Mode without restarting. After an Editor session has loaded one ROS2 runtime in Play Mode, switching to a different runtime requires a Unity restart before Play Mode. Windows native ROS2 plugins stay loaded until the Editor process exits, so the Inspector blocks unsafe Play Mode entry and offers a restart action instead of letting Humble, Jazzy, and Lyrical DLLs mix in one process.

The adapter package manages only the base Standalone build-target symbol:

```text
UNITY2FOXGLOVE_ROS2_FOR_UNITY
```

The native bridge asmdef includes both `Editor` and `WindowsStandalone64` because Editor Play Mode compiles against the active Standalone build target symbols in this workflow. The base symbol gates the native ROS2 bridge source in Editor Play Mode and Windows Standalone builds; it is not a per-distro runtime selector.

For custom DTOs, check the selected typesupport after switching distros. The source lock, runtime and typesupport must match before the native custom endpoint can start.

The adapter runtime and editor asmdefs remain `autoReferenced=true` on purpose. Imported Package Manager samples land in predefined project assemblies, so this convenience keeps the facade interfaces visible without requiring users to add sample asmdefs. The core SDK still has no reference to this optional package.

## External Adapter Sample

The external source-only adapter samples may use `UNITY2FOXGLOVE_ROS2_FOR_UNITY` with an external ROS2 For Unity import. Per-distro runtime symbols are not compile gates. For the external asset-folder route, supply the Standalone symbol as described in the [sample setup](Samples~/ROS2%20For%20Unity%20External%20Adapter/README.md) and use that runtime on its own.

Import **ROS2 For Unity External Adapter** from the adapter's **Samples** tab. On a GameObject, choose **Add Component > Foxglove > ROS2 For Unity > String Smoke**. In Play Mode the sample exchanges `std_msgs/msg/String` on these topics.

```text
/unity2foxglove/ros2forunity/string/out
/unity2foxglove/ros2forunity/string/in
```

For standard ROS2 visualization, import one of the RViz2 samples below.

## RViz2 Standard Visualization Acceptance

The `RViz2 Standard Visualization Acceptance` sample is the first narrow standard-message acceptance kit for the ROS2 For Unity path. It publishes:

```text
/tf
/scan
```

The frame tree is:

```text
map -> base_link -> laser
```

This sample is intentionally limited to `tf2_msgs/msg/TFMessage` and `sensor_msgs/msg/LaserScan`. It does not add PointCloud2, MarkerArray, Camera/Image, MCAP replay fanout, rosbag2, or any core SDK ROS2 dependency. Import it from Package Manager only when the project has a ROS2 For Unity runtime package or an external ROS2 For Unity import and the `UNITY2FOXGLOVE_ROS2_FOR_UNITY` symbol is active.

## RViz2 PointCloud2 Acceptance

The `RViz2 PointCloud2 Acceptance` sample extends the narrow standard-message acceptance route with generic unorganized point clouds. It publishes:

```text
/tf
/points
```

The `/points` topic uses:

```text
sensor_msgs/msg/PointCloud2
```

The frame tree is:

```text
map -> base_link -> point_cloud_sensor
```

This sample uses Unity2Foxglove's existing packed point-cloud layout through `PointCloudFrame` and `PointCloudPackedDataBuilder`, then maps that packed layout to `sensor_msgs/msg/PointCloud2` for RViz2. It is generic and not vendor-specific. It does not claim organized clouds, PointCloud2 subscription, LiDAR vendor presets, MarkerArray, Camera/Image, MCAP replay fanout, rosbag2, or any core SDK ROS2 dependency.

## RViz2 MarkerArray Acceptance

The `RViz2 MarkerArray Acceptance` sample adds a narrow scene-marker route for RViz2. It publishes:

```text
/markers
```

The `/markers` topic uses:

```text
visualization_msgs/msg/MarkerArray
```

The v1 payload is one animated cube marker in the `map` frame with deterministic positive 31-bit marker IDs, zero marker lifetime, and periodic `DELETE`/`DELETEALL` cleanup messages. It does not claim arbitrary marker types, mesh resources, text markers, interactive markers, PointCloud2 subscription, Camera/Image, MCAP replay fanout, rosbag2, or any core SDK ROS2 dependency.

## RViz2 Standard Visualization v1

The `RViz2 Standard Visualization v1` sample is a docs/config/evidence kit that consolidates the RViz2 workflow from the TF/LaserScan, PointCloud2, and MarkerArray samples. It does not contain publishers by itself. Import the three publisher samples first, then import the v1 kit for the combined RViz2 config and checklist.

The v1 topic matrix is:

```text
/tf      -> tf2_msgs/msg/TFMessage
/scan    -> sensor_msgs/msg/LaserScan
/points  -> sensor_msgs/msg/PointCloud2
/markers -> visualization_msgs/msg/MarkerArray
```

The combined scene must avoid conflicting TF ownership. Let one component own each transform edge, especially `map -> base_link`. The core SDK remains ROS-free; this v1 workflow remains optional and ROS2 For Unity driven.

## ROS2 Standard Message Expansion

The `ROS2 Standard Message Expansion` sample adds CLI-validated source components for:

```text
/camera/camera_info -> sensor_msgs/msg/CameraInfo
/camera/image_raw   -> sensor_msgs/msg/Image
/imu/data           -> sensor_msgs/msg/Imu
/odom               -> nav_msgs/msg/Odometry
/pose               -> geometry_msgs/msg/PoseStamped
/fix                -> sensor_msgs/msg/NavSatFix
```

This sample is not a new RViz2 productization gate. It uses explicit source components for camera, IMU, odometry, pose, and synthetic NavSatFix data, and the primary check is the sample README's Python acceptance helper. It does not publish `/tf`, does not claim ROS2 `sensor_data` QoS parity, and does not add image rectification, calibration services, state estimation, Nav2, `/clock`, MCAP fanout, rosbag2, or any core SDK ROS2 dependency.

The default topics are conventional ROS2 names and can collide with real drivers or Nav2 stacks. Production projects should namespace them, for example `/unity/odom` or `/unity/camera/image_raw`.

## PointCloud2 Native DDS Output

The native adapter sends packed point clouds to ROS2 as `sensor_msgs/msg/PointCloud2`. With the adapter and one Win64 runtime installed, configure the scene before entering Play Mode.

1. On `FoxgloveManager`, open **Data Transport > Publish Data > Publish Destinations** and select **ROS 2 Native (R2FU)**. This adds the native provider to the Manager's GameObject.
2. On `FoxglovePointCloudPublisher`, select **Packed Provider Frame** under **Point Cloud Output**. Set **Topic** and **Frame Id**, for example `/points` and `os_lidar`.
3. Under **Optional TF Anchor**, leave **Publish PackedPointCloud TF Anchor** off when another source owns the transform. Earlier instructions called this option `Publish PointCloud2 TF Anchor`. Enable it only as an RViz fallback when the cloud frame needs a connection to the fixed frame. Configure the parent and child frames, for example `map` and `os_lidar`.

On the example topic, the adapter publishes `sensor_msgs/msg/PointCloud2` to `/points`. Enabling the optional anchor also publishes `tf2_msgs/msg/TFMessage` to `/tf`.

No extra smoke component is required for the product path. The core SDK prepares
the compacted full-stride payload before the R2FU bridge receives it, so the
bridge does not rebuild the point cloud from `VirtualLidar.LastFrame.Points`. If
ROS2 For Unity requires main-thread publishing, the main-thread work remains the
final generated-message publish call.

Validate from an external ROS2 shell while Unity is in Play mode:

```bash
ros2 topic info /points
ros2 topic hz /points
ros2 topic bw /points
ros2 topic echo /points --once
```

If you enabled the TF anchor, check its output separately.

```bash
ros2 topic info /tf
ros2 topic echo /tf --once
```

The `Virtual LiDAR PointCloud2 Digital Twin` sample remains available as an
optional diagnostic harness, but it is not required for product acceptance. This
path does not replace the Draco Foxglove visualization path and does not add a
ROS2 dependency to the core SDK.

## Simulation Time on `/clock`

The **Clock Publisher** component publishes Unity game time on `/clock` as `rosgraph_msgs/msg/Clock`. ROS 2 nodes that set `use_sim_time` then use the same time as the Unity sensors, also when Unity pauses, runs in slow motion, or drops frames. Use it when Unity is the simulator for SLAM, Nav2, `tf2`, or `robot_localization`.

`/clock` changes the time of every `use_sim_time` node in the ROS domain, so Unity never starts it by itself. Configure the scene before entering Play Mode.

1. On `FoxgloveManager`, set **Time Source** to `Simulation`. See the [Time Source reference](../dev.unity2foxglove.sdk/Documentation~/en/12_Inspector_Reference.md#311-time-source).
2. In **Data Transport > Publish Data > Publish Destinations**, select **ROS 2 Native (R2FU)**.
3. On a GameObject, choose **Add Component > Foxglove > ROS2 For Unity > Clock Publisher**.
4. Start the ROS 2 nodes with `use_sim_time`.

```bash
ros2 topic echo /clock
ros2 run tf2_ros tf2_echo unity_world base_link --ros-args -p use_sim_time:=true
rviz2 --ros-args -p use_sim_time:=true
```

The component publishes after every physics step and every frame in which game time advances. While `Time.timeScale` is `0`, it repeats the last time once per second, so nodes that start later still get a valid time.

- Use only one `/clock` publisher in a ROS domain. Do not use this component together with `ros2 bag play --clock`. If a Unity process has several Clock Publishers, also one of the ROS2 Bridge, only one publishes. The others log a warning and wait.
- With `System` time, MCAP replay, or **Enable Playback Control**, the component publishes nothing and logs a warning.
- If several `FoxgloveManager` components use ROS 2 Native (R2FU), assign the one to follow to **Manager** on the Clock Publisher. Without it, the component publishes nothing and logs a warning.
- While the Unity Editor is paused, Unity runs no component code and `/clock` sends nothing. A `use_sim_time` node that you start during that pause waits until you continue.
- For SROS2, allow the Unity enclave to publish `/clock`. See the [trust guide](Documentation~/SROS2-Inbound-Publisher-Trust.md#2-create-a-self-contained-policy).

## Attribution Boundary

RobotecAI ROS2 For Unity is an upstream Apache-2.0 project:

```text
https://github.com/RobotecAI/ros2-for-unity
```

Unity2Foxglove does not claim authorship of RobotecAI ROS2 For Unity, ros2cs, generated ROS2 message assemblies, native ROS2 runtime libraries, Fast DDS/RMW components, or future extracted runtime files.

The copied upstream license is stored at:

```text
Upstream/LICENSE.AL2
```

See `THIRD_PARTY_NOTICES.md` and `Compliance/ros2-for-unity-adoption-manifest.json` before adding any runtime artifacts.

## Future Work

Future work may add:

- per-platform runtime validation;
- explicit DDS network-profile troubleshooting;
- real LAN or bridged Linux acceptance evidence.

Any future runtime package or binary refresh must update the adoption manifest and include a complete transitive inventory, third-party notices, license inventory, checksums, and fresh Unity project acceptance before distribution.
