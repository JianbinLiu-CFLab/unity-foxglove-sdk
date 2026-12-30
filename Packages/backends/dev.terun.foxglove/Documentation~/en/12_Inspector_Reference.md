## 1. Purpose

Use this page as the field reference for configuring Unity2Foxglove components in the Unity Inspector.

## 2. Workflow

You will learn what the main Inspector fields do, when to change them, and which mistakes commonly break Foxglove visualization.

## 3. FoxgloveManager

### 3.1 General

| Field | Default | What it does | When to change it | Common mistakes |
|---|---:|---|---|---|
| Server Name | `Unity Foxglove SDK` | Name shown to Foxglove in server info. | Change when multiple Unity apps are visible. | Expecting it to change the WebSocket URL. |
| Transport Mode | `WebSocket` | Chooses plain `ws://` or secure `wss://`. | Use `SecureWebSocket` when Unity should host TLS directly. | Expecting one manager to run both plain and secure listeners at once. |
| Host | `127.0.0.1` | Interface the server binds to. | Use `0.0.0.0` only when remote machines must connect. | Binding publicly without understanding network exposure. |
| Port | `8765` | WebSocket port. | Change if another process uses `8765`. | Connecting Foxglove to the old port after changing it. |
| Start On Enable | Enabled | Starts the server when the component is enabled. | Disable if another script controls lifecycle. | Disabling it and never calling `StartServer()`. |
| Run In Background | Enabled | Keeps Unity running when focus changes. | Usually keep enabled for Foxglove tests. | Disabling it and wondering why updates pause. |
| Time Source | `System` | Chooses the clock for message timestamps and publish rates. | Use `Simulation` when Unity is the simulator. See [Time Source](#311-time-source). | Using `Simulation` together with real sensors, whose timestamps follow system time. |

### 3.1.1 Time Source

| Use case | Time Source |
|---|---|
| Virtual sensors in Unity feed SLAM, Nav2, `tf2`, or `robot_localization` | `Simulation` |
| Slow motion, fast forward, or pausing to debug | `Simulation` |
| Offline MCAP recording with `Time.captureDeltaTime` | `Simulation` |
| Real sensors or devices are connected to Unity | `System` |
| You only watch live data in Foxglove | `System` |

With `System`, most messages use system time, but the virtual IMU, LiDAR, camera, and Transform
publishers follow Unity physics time. If Unity pauses, changes `Time.timeScale`, or has a very long
frame, these timestamps move apart and stay apart. The console shows one warning when the
difference is more than 0.5 seconds.

With `Simulation`, all timestamps follow Unity game time. They start at the system time of the
moment Play Mode starts, stop while the game is paused, and follow `Time.timeScale`. A server
restart or a scene load does not move them.

MCAP replay and **Enable Playback Control** have priority over Time Source, also when no MCAP file
is loaded. They set the timestamps, and publish rates follow real time as in `System` mode.

While `Time.timeScale` is `0` in `Simulation` mode:

- Publishers with a fixed rate stop. They continue without a burst when game time continues.
- Terun topics with the `Change` policy still publish when a value changes. The timestamp stays the same.
- Publishers with a rate of `0` or less still publish every frame with the same timestamp. ROS 2 `tf2`
  reports this as repeated data.

ROS 2 nodes can follow the same time through `/clock`. See the Clock Publisher of
[ROS 2 Native (R2FU)](../../../dev.unity2foxglove.ros2forunity/README.md#simulation-time-on-clock) or the
[ROS2 Bridge](../../../dev.unity2foxglove.ros2bridge/Documentation~/en/16_ROS2_Bridge_Sample.md#simulation-time-on-clock).

You can change Time Source only while Unity is not in Play Mode.

### 3.2 Coordinate System

| Field | Default | What it does | When to change it | Common mistakes |
|---|---:|---|---|---|
| Coordinate Mode | `LeftHand` | Publishes Unity-native coordinates or converts to right-handed coordinates. | Use `RightHand` when integrating with ROS/Foxglove coordinate expectations. | Mixing modes between live publish, recording, and replay. |

### 3.3 Assets and Playback

| Field | Default | What it does | When to change it | Common mistakes |
|---|---:|---|---|---|
| Asset Roots | Empty | Maps asset URI prefixes to local folders. | Use when Foxglove needs to fetch file-backed assets. | Pointing to machine-specific absolute paths in shared samples. |
| Enable Playback Control | Disabled | Enables Foxglove playback commands. | Use for replay/time-control workflows. | Expecting it to move Unity objects without a replay source. |
| Playback Start Offset Seconds | `0` | Start time offset for playback control. | Tune when simulating a time range. | Using negative or confusing offsets without checking timeline. |
| Playback Duration Seconds | `60` | Playback control time window. | Increase for longer manual replay sessions. | Zero, negative, non-finite, or overflowing values disable playback control with a warning. |

### 3.3.1 Terun

| Field | Default | What it does | When to change it | Common mistakes |
|---|---:|---|---|---|
| Publish Profile > Foxglove Encoding | `Protobuf` | Resolves generated publish directions that leave `Encoding` omitted. Options are `Protobuf`, `JSON`, and `MessagePack`. | Select `MessagePack` for a generated schemaless custom-panel contract; select `JSON` for deliberate legacy-client compatibility. | Expecting the popup to override an explicit `[Terun(Encoding = ...)]` declaration. |
| Subscribe Profile > Foxglove Encoding | `Protobuf` | Resolves generated subscribe directions that leave `Encoding` omitted. Options are `Protobuf`, `JSON`, and `MessagePack`. | Select `MessagePack` only when the client uses the bounded generated contract and maintained Terun Publish extension. | Assuming Foxglove built-in panels author typed MessagePack. |
| Enable Terun Inbound | Disabled | Enables generated `Subscribe` and `PublishAndSubscribe` inputs. | Enable only for an intentional remote-control surface. | Enabling it on a non-loopback endpoint without the explicit shared-token policy. |
| Inbound Max Payload | `65536` | Maximum accepted client message size in bytes. | Lower it for small command messages. | Treating it as an outbound publish limit. |
| Inbound Max Rate | `60` | Per-topic cap on incoming client messages per second. | Lower it to bound external-control traffic. | Treating it as a Unity publish scheduler frequency. |

Terun policy is captured when the server starts. Changing either directional Foxglove encoding popup while Play Mode is running is visible in the Inspector but applies after server restart or re-enable. Explicit declarations still take precedence. The runtime topic summary distinguishes omitted/inherited values, explicit JSON/Protobuf/MessagePack declarations, and the active effective contract. MessagePack rows are schemaless on the wire and require the maintained custom Terun Publish extension for typed editing. Optional transport Providers expose their own settings and diagnostics.

### 3.4 MCAP Recording

| Field | Default | What it does | When to change it | Common mistakes |
|---|---:|---|---|---|
| Enable Recording | Disabled | Writes live data to MCAP while Play Mode runs. | Enable before starting a recording session. | Enabling it after expecting earlier messages to be captured. |
| Recording Prefix | `foxglove` | Prefix for generated `.mcap` file names. | Change per scenario or test case. | Using characters that are awkward in file names. |
| Recording Directory | Empty | Empty means `Recordings/` next to the Unity project. | Set a predictable folder for demos or CI. | Committing personal absolute paths in sample scenes. |
| Recording Chunk Size KB | `1024` | MCAP chunk size target. | Increase for large continuous recordings. | Very small chunks can make files inefficient. |
| Recording Compression | `None` | Compression mode: `None`, `Lz4`, or `Zstd`. | Use `Lz4` or `Zstd` for larger recordings. | Forgetting compression DLLs when packaging. |

### 3.5 MCAP Replay

| Field | Default | What it does | When to change it | Common mistakes |
|---|---:|---|---|---|
| Enable Replay | Disabled | Loads and replays an MCAP file. | Enable for Unity-side replay tests. | Enabling recording and replay at the same time. |
| Replay File Path | Empty | Path to the `.mcap` file. | Set before Play Mode for replay. | Leaving a personal absolute path in shared scenes. |
| Replay Auto Play | Disabled | Starts replay automatically. | Enable for quick acceptance tests. | Expecting replay to advance while paused. |
| Disable Live Publishers | Disabled | Disables live publishers during replay. | Enable when you need clean replay-only verification. | Expecting live publishers to stay active while this is enabled. |
| Foxglove as Replay Timeline | Disabled | Serves the replay MCAP through a local Remote Data Loader URL so Foxglove owns replay time. | Use when Foxglove should drive timeline seek/play/pause and Unity should follow. | Enabling it without a replay file or leaving the bearer token empty on an untrusted machine. |
| Remote MCAP Bearer Token | Empty | Optional bearer token required by the local Remote MCAP HTTP endpoint. | Set for manual Remote File workflows where a browser origin can reach the loopback endpoint. | Treating the serialized token as a production secret store. |

The **Replay Preflight** tools help prepare this path before Play Mode. **Use Latest Recording** selects the newest `.mcap` from the recording directory and writes the project-relative path into **Replay File Path**. **Compare With Current** reads the recording sidecar, compares the recorded Terun hash with the current generated Terun hash, and reports `Match`, `Mismatch`, or `Missing Evidence`. **Open Recording Evidence** reveals the paired `.schema` folder, and **Copy Identity Summary** copies the comparison for review notes.

Remote MCAP bearer tokens, replay cursor bearer tokens, WSS certificate
passwords, and shared WebSocket tokens are Inspector fields serialized with the
scene or prefab. Keep them local-development only and do not commit real
production credentials.

Non-empty environment variables take priority over Inspector fallback values
for manager secrets:

| Secret | Environment variable | Inspector fallback |
|---|---|---|
| Shared WebSocket token | `FOXGLOVE_SHARED_TOKEN` | `Shared Token` |
| WSS certificate password | `FOXGLOVE_CERTIFICATE_PASSWORD` | `Certificate Password` |
| Replay cursor bearer token | `FOXGLOVE_REPLAY_CURSOR_TOKEN` | `Replay Cursor Bridge Token` |
| Remote MCAP bearer token | `FOXGLOVE_REMOTE_MCAP_TOKEN` | `Remote MCAP Bearer Token` |

### 3.6 Security / WSS

| Field | Default | What it does | When to change it | Common mistakes |
|---|---:|---|---|---|
| Allow Hosted Foxglove Web | Enabled | Adds `https://app.foxglove.dev` to the browser Origin allowlist at runtime. Layout, project, user, and query-string changes do not affect this origin. | Leave enabled for hosted Foxglove Web. | Disabling it while expecting the hosted web app to connect. |
| Allowed Browser Origins | `https://app.foxglove.dev` | Additional browser Origin allowlist entries for CSWSH protection. Full page URLs are accepted and normalized to `scheme://host[:port]`. | Add a custom/private web app origin once. | Adding `*`; wildcard origins are not supported. |
| Certificate Pfx Path | Empty | PFX certificate and private key for WSS. | Required for `SecureWebSocket`. | Pointing to a `.crt` without a private key. |
| Certificate Password | Empty | Password for the PFX file. | Set when the PFX is password protected. | Logging or sharing real passwords. |
| Shared Token | Empty | Optional query-token gate. | Use with WSS for simple local/LAN gating. | Treating it as strong authentication or using it over plain `ws://`. |
| Certificate Generator | `Built-in` | Selects the local development certificate backend. | Keep `Built-in` for the normal Unity/Mono no-OpenSSL path. Choose `OpenSSL` only when you need the fallback path. | Expecting the SDK to install OpenSSL automatically. |
| Generate Local Dev Certificate | Button | Creates an ignored local self-signed certificate and fills the WSS fields. | Use for local Editor or demo WSS setup. | Treating the generated PFX as production trust material. |
| Root CA Distributor Enabled | Disabled | Starts a small HTTP server for downloading the root CA. | Enable for first-time local trust setup. | Trusting the HTTP download without checking the SHA-256 fingerprint. |
| Root CA Distributor Host | `127.0.0.1` | Bind address for the CA HTTP server. | Keep loopback for local setup; use LAN addresses only intentionally. | Binding `0.0.0.0` on untrusted networks. |
| Root CA Distributor Port | `8766` | HTTP port for the CA distributor. | Change if another process uses it. | Confusing it with the WebSocket port. |
| Root CA File Path | Empty | Root CA file served by the distributor. | Set when the distributor is enabled. | Serving the wrong certificate file. |

When another person or device imports the CA, require a manual verification step: compare the `Root CA SHA-256` value shown in Unity with the fingerprint shown on the distributor root page before trusting the certificate. Keep the shared token out of approval records and deliver it through a separate trusted channel. The local generator fills project fields only; it does not import the CA into any OS trust store. The default built-in generator uses Unity's bundled Mono certificate APIs; OpenSSL is optional and used only when the OpenSSL generator is selected.

### 3.7 TerunServices

The **TerunServices** section is available on the Manager Inspector. In Edit Mode it explains that service registration is runtime-only. In Play Mode it shows the generated and registered service names, schema names, service IDs, and source component/type. **Copy Service List** copies a compact text summary for acceptance notes or bug reports.

## 4. FoxglovePublisherBase Fields

These fields appear on publisher components derived from `FoxglovePublisherBase`.

| Field | Default | What it does | When to change it | Common mistakes |
|---|---:|---|---|---|
| Manager | None | Explicit `FoxgloveManager` reference. | Set when multiple managers exist or auto lookup is unreliable. | Leaving it empty in a scene with multiple managers. |
| Topic | Component-specific | Topic name sent to Foxglove. | Change to match your topic naming convention. | Forgetting the leading `/` or duplicating topics accidentally. |
| Publish Rate Hz | `10` | Maximum publish frequency. | Lower for heavy data; raise for smoother plots. | Setting very high rates for camera/image topics. |
| Publish On Enable | Enabled | Starts publishing when the component is enabled. | Disable when another script controls publishing. | Disabling it and expecting automatic output. |
| Warn If Manager Missing | Enabled | Logs a warning if no manager is found. | Disable only for intentionally inactive prefabs. | Hiding useful setup warnings. |

## 5. FoxgloveTransformPublisher

| Field | Default | What it does | When to change it | Common mistakes |
|---|---:|---|---|---|
| Parent Frame Id | `unity_world` | Parent coordinate frame. | Change when you have a different world/root frame. | Using inconsistent parent frames across objects. |
| Child Frame Id | Empty | Child frame; empty uses the GameObject name. | Set explicitly for stable frame names. | Renaming GameObjects and breaking layouts or plots. |
| Topic | `/tf` | Transform topic. | Rarely change unless separating transform streams. | Using a non-`/tf` topic and forgetting to update Foxglove panels. |
| Publish Rate Hz | `10` | Transform publish rate. | Increase for smoother motion; lower to reduce traffic. | Too high rates for many objects. |

## 6. FoxgloveSceneCubePublisher

| Field | Default | What it does | When to change it | Common mistakes |
|---|---:|---|---|---|
| Entity Id | Empty | Stable scene entity ID; empty uses a generated/default identity. | Set when multiple scene objects need stable IDs. | Reusing the same ID for different objects. |
| Frame Id | Empty | Frame used for the cube primitive. | Set to match a Transform publisher frame. | Frame mismatch makes the cube appear offset. |
| Size | `(1, 1, 1)` | Cube dimensions. | Change to match the Unity object's visual size. | Expecting it to read Unity mesh bounds automatically. |
| Color | Green | Cube RGBA color. | Change for visual grouping. | Forgetting alpha if the color appears invisible. |
| Topic | `/scene` | Scene update topic. | Change only when separating scene streams. | Changing topic without updating Foxglove 3D settings. |

## 7. FoxgloveCameraPublisher

| Field | Default | What it does | When to change it | Common mistakes |
|---|---:|---|---|---|
| Camera Output Mode | `JPEG` | Selects dependency-free JPEG images or optional H.264/H.265 video. | Use `H.264 (FFmpeg)`/`H.265 / HEVC (FFmpeg)` when you manage FFmpeg yourself, `H.264 (OpenH264)` when you prefer Cisco OpenH264 plus the local helper executable, or `H.264 (Windows Native, Experimental)` for a Windows-only Media Foundation path with no external binary. | Choosing an optional video mode without checking its platform and encoder requirements. |
| Frame Id | `unity_camera` | Frame ID associated with the image. | Set when coordinating camera pose with `/tf`. | Using a frame ID that is never published. |
| Width | `640` | Captured image width. | Increase for sharper images. | Too high a value can hurt performance. |
| Height | `480` | Captured image height. | Increase for sharper images. | Mismatched aspect ratio can stretch output. |
| JPEG Quality | `70` | Compression quality. | Raise for clearer images; lower for bandwidth. | Setting `100` without checking bandwidth. |
| FFmpeg Path | Empty | Executable used for H.264/H.265 modes. Empty means resolve `ffmpeg` from process, user, or machine `PATH`; the `...` button fills an explicit executable path. A folder that directly contains `ffmpeg.exe` is also accepted. | Browse to a full path such as a local FFmpeg executable if Unity cannot find `ffmpeg` on `PATH`. After `Check FFmpeg` succeeds, `Reveal Folder` opens the resolved executable folder. Use `FFmpeg Help...` for manual setup and license guidance. | Expecting the SDK to scan common folders, fill machine-specific paths, modify `PATH`, or download FFmpeg automatically. |
| OpenH264 Helper | Empty | Helper executable used by `H.264 (OpenH264)` to bridge Unity I420 frames to Cisco OpenH264. | Use `...` to choose the helper executable you built or obtained for your platform. | Expecting the SDK package to include this executable. |
| OpenH264 DLL | Empty | Cisco OpenH264 dynamic library used by the helper. | Use `...` to choose an existing DLL, or `Install OpenH264 Runtime...` to download the pinned Cisco binary, build the helper executable, and fill both OpenH264 fields. | Expecting install to change `PATH`, write project files, or bundle binaries into the SDK package. |
| Video Bitrate Kbps | `4000` | Target bitrate for H.264/H.265 modes. | Lower it for bandwidth-sensitive streams; raise it for visual clarity. | Raising bitrate without checking WebSocket and Foxglove load. |
| Keyframe Interval | `30` | H.264/H.265 GOP/keyframe interval passed to the selected encoder. | Tune only when startup/scrubbing latency matters. | Very long intervals can make video harder to recover after dropped frames. |
| Max Pending Readbacks | `1` | Limits outstanding GPU readbacks. | Increase only if frames are skipped and GPU can handle it. | Too high can increase latency and memory use. |
| Max Output Queue | `4` | Bounds encoded video access units waiting to be published. | Increase only if short bursts are dropped and latency is acceptable. | Large queues hide backpressure by adding delay. |
| Topic | `/unity/camera` | Image topic. | Change when publishing multiple cameras. | Two cameras publishing to the same topic unintentionally. |
| Publish Rate Hz | `10` | Image publish rate. | Lower for slow networks; raise carefully. | High rate plus high resolution can overload the Player. |

JPEG mode publishes `foxglove.CompressedImage` on `/unity/camera` and requires no external dependency. H.264 and H.265 modes publish `foxglove.CompressedVideo` and use the same default `/unity/camera` topic; Protobuf remains the panel-compatible default, while MessagePack uses generated direct byte-array views for custom clients. The channel schema changes with the selected mode. H.264 uses `format = h264`; H.265/HEVC uses `format = h265` and depends on platform decoder support in Foxglove/browser playback. Missing or invalid video encoder configuration is reported explicitly and does not fall back to JPEG.

For FFmpeg modes, leave `FFmpeg Path` empty to resolve `ffmpeg` from process, user, or machine `PATH`, use the `...` button to set a full executable path, or enter a folder that directly contains `ffmpeg.exe`.

`FFmpeg Help...` is always visible for H.264/H.265 modes. It explains the manual setup path and links to the FFmpeg download and legal pages. For Asset Store and commercial distribution safety, the SDK does not bundle, download, install, or modify `PATH` for FFmpeg. Many FFmpeg builds that support H.264/H.265 use GPL components such as `libx264`/`libx265`; users should choose and install an FFmpeg build only after confirming its license is appropriate for their project.

For OpenH264 mode, configure both `OpenH264 Helper` and `OpenH264 DLL`, then click `Check OpenH264`. `Install OpenH264 Runtime...` downloads the pinned Cisco OpenH264 DLL, builds the local helper executable from SDK-shipped source/header files, stores both in a per-user cache, and updates the selected camera component after validation; it does not modify `PATH`, write into the Unity project, or bundle OpenH264 binaries into the SDK package.

For Windows Native mode, no path fields are shown. The backend uses Windows Media Foundation directly, does not use FFmpeg or OpenH264, and is intentionally labeled experimental because hardware/driver encoder behavior can vary. If native H.264 is unavailable or unstable on a machine, use `H.264 (OpenH264)` for the more predictable local helper path or `JPEG` for dependency-free output.

## 8. FoxglovePointCloudPublisher

| Field | Default | What it does | When to change it | Common mistakes |
|---|---:|---|---|---|
| Point Cloud Output Mode | `Raw` | Selects dependency-free `foxglove.PointCloud`, Draco-compressed `foxglove.CompressedPointCloud`, or a packed Provider handoff frame. | Use `Draco` on Windows after `Check Draco` passes; use Packed Provider Frame only with a matching optional Provider. | Expecting JSON output from compressed mode or WebSocket output from Provider-only mode. |
| Frame Id | `unity_world` | Frame ID associated with generated transform points and fallback frames. | Set to match your `/tf` tree or sensor frame. | Using a frame ID that is never published. |
| Max Points | `4096` | Caps the number of points that enter raw packing or Draco compression. | Lower it for bandwidth or CPU limits. | Raising it without checking publish/update cost. |
| Max Packed Bytes | `0` | Raw `PointCloud.data` byte budget; `0` disables the byte budget. | Use for high-rate raw point clouds. | Assuming it is a post-compression byte limit. |
| Sampling Mode | `UniformStride` after reset | Chooses which points survive QoS: first points, uniform stride, or voxel grid. | Use `VoxelGrid` to preserve spatial coverage. | Treating sampling as a coordinate transform. |

Raw mode publishes `foxglove.PointCloud` on `/unity/point_cloud` and supports JSON or Protobuf. Draco mode publishes `foxglove.CompressedPointCloud` on `/unity/point_cloud_draco` in Protobuf mode with format = `draco`. Packed Provider Frame mode emits `unity2foxglove.PackedPointCloud` on `/unity/point_cloud_packed` only to an installed Provider. The Inspector changes the topic only while it is still the old default; custom topics are preserved.

Draco mode is optional and uses the bundled Windows native plugin `Unity2FoxgloveDracoNative.dll`. Missing or incompatible plugin binaries log a warning and publish nothing; the publisher does not silently fall back to raw mode. Switch back to raw mode for dependency-free or unsupported-platform point clouds.

Draco native encode runs on a worker thread. Large frames can still spend main-thread time in sampling preparation, frame cloning, and result draining, so validate with `Check Draco`, keep point budgets realistic, and enable performance diagnostics for full-fidelity stress runs.

## 9. FoxgloveReplayObjectAdapter

| Field | Default | What it does | When to change it | Common mistakes |
|---|---:|---|---|---|
| Manager | None | Manager used for replay messages and coordinate conversion. | Set explicitly in complex scenes. | Leaving it empty when auto lookup finds the wrong manager. |
| Auto Lookup | Enabled | Automatically finds replay targets. | Disable for explicit mappings. | Expecting auto lookup to handle renamed frames/entities. |
| Frame Overrides | Empty | Maps recorded frame IDs to scene objects. | Use when replay file frame names differ from scene names. | Forgetting overrides after renaming objects. |
| Entity Overrides | Empty | Maps recorded entity IDs to scene objects. | Use for scene primitive replay. | Reusing one target for multiple recorded entities. |
| Drive TF | Enabled | Applies replayed `/tf` transforms. | Disable if another system drives transforms. | Live scripts fighting replay updates. |
| Drive Scene | Enabled | Applies replayed scene primitives. | Disable for TF-only replay. | Expecting scene primitives to move when disabled. |

## 10. Demo-Only Scripts

`FoxgloveDemoSetup` and `MouseDragCube` are demo/sample scripts. They are documented in the Full Demo sample and `Unity2Foxglove` demo documentation rather than treated as SDK core API.

Use them as examples, not as required components for your own project.


## Component MessagePack contract identity

The Inspector exposes the active Component publisher generation, effective encoding, logical schema, and shape identity. The active snapshot does not change when a pending descriptor is edited; restart the Manager to apply JSON/topic changes, then restart again to restore MessagePack. The strict runtime MCAP inspector accepts only the exact final run, HEAD, generation, `messageEncoding=msgpack`, `SchemaId=0`, and no MessagePack schema record.
