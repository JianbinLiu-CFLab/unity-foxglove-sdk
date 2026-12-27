# Unity2Foxglove v1.9.8 Release Notes

Release date: 2026-12-27

## Install

Install this release in Unity Package Manager via Git URL:

```text
https://github.com/JianbinLiu-CFLab/unity-foxglove-sdk.git?path=/Packages/dev.unity2foxglove.sdk#v1.9.8
```

## Upgrade Notes

- **Pin your Git URL to `#v1.9.8`**: If you previously installed the SDK from the unpinned `main` Git URL, switch to `...dev.unity2foxglove.sdk#v1.9.8` now. `v1.9.8` is the final release before the upcoming `FoxRun` → `Terun` rename in `v1.9.9`.
- **Qualify `Event`**: Scripts that import both `Foxglove` and `UnityEngine` must qualify `Event` explicitly (`UnityEngine.Event` or `Foxglove.Event`) because the bundled Foxglove schemas now include `Event`.
- **Rebuild native sidecar binaries**: Rebuild the optional Remote Gateway `foxglove.dll` (updated native options layout) and the ROS2 Bridge sidecar (64 MiB frame limit, single-decode latency and memory improvements, and WSL stall fix).

## Changes

### Added

- The bundled Foxglove schemas now include `CompressedAudio` and `Event` for
  Protobuf and ROS 2 `.msg`/CDR, and `PackedElementField` includes `FLOAT16`.
  Unity does not add an audio publisher or publish `FLOAT16` point fields.
  Scripts that import both `Foxglove` and `UnityEngine` must now qualify `Event`.
  The ROS 2 Bridge Health Check reports a missing interface until the installed
  `foxglove_msgs` package provides `CompressedAudio` and `Event`.
- The WebSocket server supports `foxglove.sdk.v1.1`, which sends each schema once
  per connection instead of once per channel. Clients that offer it, such as
  Foxglove 3.7.0, use it automatically. Other clients are unchanged.
- `FoxgloveManager` has a **Time Source** option. `Simulation` makes all
  timestamps and publish rates follow Unity game time, so sensor data and other
  messages stay aligned when Unity pauses, changes `Time.timeScale`, or drops
  frames. MCAP replay and playback control have priority over it. The default
  `System` keeps the previous behavior and now logs one warning when sensor
  timestamps differ from system time by more than 0.5 s.
- The ROS 2 For Unity adapter and the ROS2 Bridge each have a **Clock Publisher**
  component that publishes Unity game time on `/clock` for ROS 2 nodes with
  `use_sim_time`. Add one of them to a scene by hand. It needs `Simulation` as
  the **Time Source**.
- `dev.unity2foxglove.rerun` is a complete Rerun SDK for Unity: it records `.rrd`
  files and streams to Rerun Viewer without Foxglove. It is a separate product
  with its own `RerunManager`, and it cannot be installed in the same project as
  `dev.unity2foxglove.sdk`. The earlier, never released adapter that sent FoxRun
  data to Rerun is gone.

### Changed

- The Foxglove schema snapshot now follows foxglove-sdk `ce6d8cd4` (2026-12-21).
- The optional Remote Gateway now uses the same foxglove-sdk commit. Rebuild
  `foxglove.dll` before use: the native options layout changed, so the gateway
  refuses to start with an older DLL and logs how to rebuild it. Foxglove Cloud now receives lossy Draco point
  clouds, and messages over 100 KiB are dropped unless they are images. The
  local WebSocket connection and MCAP recordings are unchanged.
- MCAP conformance checks now run against foxglove/mcap `d17c5956` (2026-12-21).
  The MCAP reader and writer are unchanged.
- The `/foxglove/topic-contracts` response schema now declares all claim fields
  and the `Live`/`Recording` scope enum, with all claim fields marked required.
- The ROS2 Bridge copies a message fewer times while publishing it, so large point
  clouds and images cost Unity less frame rate. `Publish` still copies data that
  comes from other code.
- The ROS2 Bridge sidecar decodes each published message once instead of three times
  and holds fewer copies of it. A message of several MiB passes a few milliseconds
  faster and needs less memory. Build the sidecar again to get the change.

### Fixed

- The ROS 2 For Unity adapter keeps its transform, camera, IMU and point cloud
  publishers for as long as they are in use. Since 1.9.7 it destroyed and
  recreated each ROS 2 node and publisher every 0.5 s, so subscribers had to
  discover them again and could miss messages.
- With motion compensation, the ROS 2 For Unity adapter no longer recreates its
  `PointCloud2` publishers with every frame. Since 1.9.7 the raw and the deskewed
  topic replaced each other's publisher, so subscribers had to discover them again
  each time.
- In the Unity Editor, a new or removed GameObject no longer makes the ROS 2 For
  Unity bridges drop their publishers and subscriptions.
- `FoxgloveManager` clears topic contracts and publishing channel caches when
  startup fails or the server stops while not running, so a restarted session
  does not inherit stale claims or channel IDs. Every server session now starts
  channel IDs from the first automatic ID.
- Service `advertiseServices` request and response schemas now include
  `schemaEncoding` (`jsonschema` for `json` payloads), matching the Foxglove
  WebSocket protocol `MessageSchema` fields.
- FoxRun, FoxService, and optional ROS2 Native hubs now find a new Manager or new
  sources while `Time.timeScale` is `0`.
- The ROS2 Bridge sidecar now accepts messages up to the protocol limit of 64 MiB.
  It rejected everything above about 3.9 MiB, for example point clouds of a
  128-line LiDAR with 2048 columns. Build the sidecar again to get the fix.
- With Unity on Windows and the ROS2 Bridge sidecar in WSL, a larger message, such as
  a point cloud, no longer waits up to about 40 ms at the sidecar. Other topics, such
  as `/clock`, waited behind it. Build the sidecar again to get the fix.
- The SDK now depends on `com.unity.collections` 2.5.7. It named 2.5.5, which
  Unity never published, so Package Manager could not find it unless the Editor
  supplied its own version of the package.

## Verification

```bash
dotnet run --no-restore --project Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj
python Scripts/package/validate_unity_package.py
python Scripts/package/validate_phase186_package_matrix.py
```
