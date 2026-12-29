# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/).

---

## Unreleased

### Changed

- **Breaking:** FoxRun is now called **Terun** (Telemetry Runtime for Unity
  Robotics). `[FoxRun]` is `[Terun]`, `[FoxService]` is `[TerunService]`, and the
  types that you use in your own code are in the namespace `Terun`. There are no
  aliases for the old names. Close Unity and run the migration tool on your
  project before you open it with this version. The tool and its guide are on the
  release page. It shows the changes before it writes them, and it also renames the
  Manager settings in scenes and prefabs.
- **Breaking:** The types `FoxTopicBus`, `FoxTopicContract` and the others that
  start with `FoxTopic` are now called `TerunTopic...`.
- **Breaking:** Recordings of earlier versions can no longer be compared with your
  declarations, because contract hashes and automatic Protobuf field numbers now
  use the new names. The schema identity modes `Strict` and `Compatible` block
  them, and `Warn` reports them. Replay them with the version that recorded them, or
  record the data again.
- **Breaking:** The generated ROS 2 interfaces have new names too:
  `terun_interfaces_v1` instead of `unity2foxglove_foxrun_interfaces_v1`, in the
  Unity packages `dev.terun.ros2.interfaces*`. Old and new nodes do not see each
  other's messages. Build your other ROS 2 nodes with the new interfaces at the
  same time as you upgrade Unity.
- **Breaking:** The sample **Terun Custom ROS2 Interface** has new names. Its types
  are `SampleCustomState`, `SampleNestedState` and `SampleStateKind` in the
  namespace `Terun.Samples`, its component is `TerunCustomRos2InterfaceSample`, and
  its topics start with `/terun/custom/`. If you have imported the sample, delete
  your copy and import it again.
- The Foxglove extension `foxrun-publish-panel` is now `terun-publish-panel`. Install
  the new one, remove the old one, and pass your layout to the migration tool.
- The Clock Publisher of the ROS2 Bridge sends `/clock` on a connection of its own, so
  large point clouds and images no longer hold it up. Build the sidecar again to get
  the change. With an older sidecar, or while the separate connection cannot be
  established, `/clock` uses the shared one and Unity logs one warning.
- The ROS2 Bridge uses the memory for outgoing point clouds and compressed images
  again instead of allocating it for every message, so clouds of several MiB no
  longer stop Unity for hundreds of milliseconds. It keeps up to about 256 MiB of
  this memory until its session ends.

### Fixed

- The ROS 2 For Unity samples now dispose each ROS 2 message after publishing
  (including the Virtual LiDAR `PointCloud2`, RViz2 `PointCloud2`, `MarkerArray`,
  `LaserScan`, `TFMessage`, standard messages, and string smoke samples), fixing
  native memory leaks in the sample scenes.
- The ROS 2 For Unity adapter now disposes each ROS 2 message after publishing
  point clouds, camera images, `CameraInfo`, camera TF anchors, and IMU frames,
  fixing a native memory leak during sustained publishing.
- The Humble, Jazzy, and Lyrical runtime packages no longer stall every frame while a
  ROS 2 callback blocks the executor and a publisher, such as `/clock`, is removed. The
  removal is retried every frame, and each retry waited up to 250 ms. All retries during
  one blocked executor spin now share that wait.
- Recording to an `.rrd` file with the Rerun package no longer keeps about 3 KB in memory
  for every chunk that it writes. Long recordings used more and more memory, and stopping
  them could take longer than the limit of 3 seconds. The files stay the same.
- Stopping a long `.rrd` recording needs less than half of the extra memory that it needed
  before. The index at the end of the file is now written without several copies in memory.
- `[Terun]` and `[TerunService]` now work in your own asmdefs, in the Editor and in
  Player builds. The asmdef only needs a reference to `Unity.FoxgloveSDK`, and to
  `Unity2Foxglove.Ros2Bridge` or `Unity2Foxglove.Ros2ForUnity` if you use them.
  Before, such classes got no generated code and no error. Classes that were ignored
  because of a mistake, for example a missing `partial`, now cause a compile error.
- Player builds no longer write `*_Terun.g.cs` and `*_TerunService.g.cs` files to
  `Assets/Scripts/Generated/`. The next Player build removes the old ones.
- The MessagePack codecs that the SDK generates for its own message types are now
  registered, and several nested message types in one assembly compile.
- The ROS 2 For Unity `/clock` publisher now retries with bounded suffixed node
  names when re-enabled while the previous node is still waiting on a busy
  ROS 2 executor, preventing `already exists` node creation failures.
- The ROS2 Bridge no longer reports a lost connection as connected while it
  connects again.
- The generated ROS 2 interface package now declares its build type. Without it,
  `colcon` did not add the package to the ROS search path, so `ros2 interface show`
  and the ROS2 Bridge sidecar did not find the custom messages.

## 1.9.8 - 2026-12-27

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

## 1.9.7 - 2026-11-02

### Added

- FoxRun source generation now supports publish, subscribe, and full-duplex
  bindings for typed JSON and Protobuf data. Inbound values use bounded staging,
  main-thread application, session-frozen policy, and loop suppression.
- Optional ROS2 Native subscriptions can consume packaged ROS2 messages through
  the R2FU facade. Custom FoxRun DTOs can also generate a static ROS2 interface
  package and matching distro/RMW typesupport add-ons without adding ROS2
  dependencies to the core SDK.
- The Manager Inspector now groups publish and subscribe settings under one
  `Data Transport` workflow, with independently selected output destinations,
  input providers, coordinate conversion, and a conditional shared R2FU
  runtime section.
- `Unity Replay Sync` lets Foxglove own the replay clock. Timeline and Plot
  seeks drive Unity through bounded latest-at snapshots or short forward-range
  updates while preserving deterministic pose ownership.

### Changed

- FoxRun declarations use the concise `Mode = Publish`, `Mode = Subscribe`, or
  `Mode = PublishAndSubscribe` model. Publish with `FixedRate` at 10 Hz remains
  the implicit default; `Policy` and `RateHz` apply symmetrically to the active
  direction or both halves of a full-duplex binding.
- A FoxRun subscription has one selected input source, while publishing may
  fan out to multiple enabled destinations. Full duplex remains available for
  diagnostics but is discouraged when ownership would be ambiguous.
- Replay no longer republishes replay-applied values to live Foxglove or native
  ROS2 outputs. Competing pose channels are resolved by explicit ownership and
  batch-boundary rules instead of arrival order.
- Temporarily disabled declarative FoxService components now re-register their
  services when re-enabled, without requiring the component to be removed and
  added again.
- The root README is shorter, keeps one current product image, and links only
  the release notes matching the package version. Historical notes remain in
  `docs/releases/` without being promoted in the primary navigation.

### Fixed

- Custom ROS2 typesupport selection, catalog identity, preflight diagnostics,
  generated descriptor chunking, and batch-acceptance progress reporting were
  hardened so failures identify build, discovery, type, QoS, or lifecycle
  evidence instead of appearing as a silent wait.
- Direct FoxRun connections now coalesce concurrent connection attempts, and
  inbound admission diagnostics distinguish unsupported or contradictory
  declarations without falling back to another provider or encoding.

### Verified

- Windows-local Unity Editor acceptance passed for Humble/FastDDS,
  Jazzy/FastDDS, Lyrical/FastDDS, and Lyrical/Zenoh. This evidence covers the
  local Editor custom-DTO apply/echo path only; Windows Player, Linux peer, and
  cross-machine certification remain separate matrix cells.
- Official MCAP differential checks, source-generator parity/freshness checks,
  package boundaries, and the FoxRun panel behavior suite remain release gates.

## 1.9.6 - 2026-07-06

### Added

- Declarative FoxService RPC, schema inspector polish, DTO validation
  convergence, DTO walker de-duplication, conditional FoxRun publish gates,
  SDK-style channel wrappers, protobuf channel session guards, aggregate FoxRun
  message generation, additive sink fanout, optional ROS2/R2FU sink boundaries,
  and guarded FoxRun subscribe/service surfaces.
- Per-sink channel filtering, lazy MCAP file-order iterators, MCAP metadata
  amendments, MCAP private-record support, and MsgPack encoding support.
- System-info publishing, profiler marker infrastructure, and Unity profiler
  acceptance probes.
- Repo-local ROS2 entrypoint hygiene, Humble R2FU Win64 runtime import, Jazzy
  Win64 runtime refresh, Lyrical runtime selection, and Lyrical Zenoh
  prerequisite documentation.
- Optional Remote Gateway package scaffolding mirrors existing Foxglove
  channels into the official Foxglove gateway C ABI path for outbound cloud
  visualization experiments. It is default-off, package-isolated, and does not
  bundle the native gateway DLL.
- Camera stall attribution diagnostics now report render, readback, encode,
  completed-queue, and video submit pressure in the runtime camera path.
- Third-party notices now record Ouster SDK as a design reference for the
  driver-style high-volume sensor pipeline architecture without claiming a
  bundled dependency.

### Changed

- Phase163 hardened major runtime surfaces including lifecycle, sessions,
  transports, registries, MCAP, replay cursor, DataLoader/R2FU, schema tooling,
  FoxRun, source generator behavior, ROS2 bridge paths, sample validation,
  package boundaries, and unit/runtime validation signals.
- Phase164 reduced allocations, copy churn, scanner cost, validation time, and
  release-check overhead across camera, video sidecar, point clouds, ROS2 CDR,
  WebSocket transport, MCAP reader/writer/replay, schema tooling, FoxRun
  generator paths, sample validation, release CI, and runtime validation naming
  guards.
- R2FU native bridge, backup-scene/domain-reload, standalone ROS environment,
  Zenoh router, and native PointCloud2 publish paths were hardened for Editor
  lifecycle stability.
- Native PointCloud2 and LiDAR paths now use more driver-style source-side
  admission, warm buffers, pooled deskew/packed buffers, bounded pipeline
  stages, and clearer pressure diagnostics.
- Foxglove Draco point-cloud visualization caps source-driven VirtualLidar
  native snapshots at 6 Hz by default to keep the live WebSocket view
  responsive; set `Native LiDAR Max Rate Hz` to `0` to publish every completed
  source scan.
- Camera publishing now defaults to the balanced health gate, which can reduce
  capture cadence under sustained readback, encode, render, or video-output
  pressure to preserve Editor responsiveness.
- H.264/video pressure is handled at capture-admission time so already encoded
  access units are not dropped out of order.
- Runtime manager, session/replay, MCAP reader, and FoxRun generator internals
  were decomposed into smaller state containers and pure helpers while keeping
  public APIs and serialized Inspector fields stable.
- Package metadata, README version references, changelog, and release notes are
  synchronized for v1.9.6.

### Verified

- Runtime validation gates, package validators, source-generator freshness
  checks, schema generated-output checks, repository-boundary checks, and GitHub
  Actions ran across the merged PRs in the v1.9.6 cycle.
- Phase172 camera health gate validation passed for camera unit tests,
  `--phase172`, `--phase138j`, `--phase138k`, and git whitespace checks before
  merge.
- Manual Unity/Foxglove A/B acceptance covered JPEG default cadence, JPEG
  pressure behavior, Off-mode comparison, and H.264 FFmpeg video publishing.
- Remote Gateway native cloud validation remains plan-gated by Foxglove account
  access; Inspector/default-off behavior and no-DLL fallback were validated.

## 1.9.5 - 2026-06-14

### Added

- Virtual sensor workflows now include the LiDAR maze demo path, multi-vendor LiDAR profiles, high-rate Virtual IMU, native DDS IMU/camera/TF/PointCloud2 outputs, LiDAR deskew output, and updated sample scene assets.
- Remote replay workflows now include Remote DataLoader HTTP support, remote MCAP file playback, Foxglove deep-link/file URL handling, and a Unity replay cursor endpoint.
- Unity Replay Sync now includes an optional Foxglove extension panel with cursor-rate control, ACK backpressure, timeout recovery, and experimental Unity-paced follow mode.
- Publish cadence, frame-stall, replay enable, OpenH264 install, and cursor ownership diagnostics help explain visualization jitter, timeline ownership, and encoder setup failures.
- The test migration added an xUnit unit-test track for pure behavior/source-shape checks while keeping integration and Unity/ROS2/Foxglove checks in the runtime and smoke runners.

### Changed

- Camera, video, point-cloud, IMU, WebSocket, MCAP, ROS2 bridge/CDR, schema, generator, release tooling, smoke script, and validation hot paths were optimized to reduce avoidable allocations and copy churn.
- The optional ROS2 For Unity Jazzy Windows runtime package, runtime inventory, validators, and synchronization tooling were refreshed.
- FoxgloveManager, VirtualImu, point-cloud publisher, sensor publisher helper, camera, lidar, and replay internals were split into smaller structure units without changing user-facing serialized Inspector behavior.
- Replay enable failures and remote cursor-follow behavior now surface clearer diagnostics and avoid silent multi-owner timeline fights.
- Package metadata, README version references, changelog, and release notes are synchronized for v1.9.5.

### Verified

- The release content was reviewed against git history since v1.9.4 before drafting release notes.
- `python Scripts/release/run_ci.py`, `python -m pytest Scripts/tests -p no:cacheprovider`, `python -m compileall -q Scripts`, Unity Replay Sync extension tests/build, and git whitespace checks were run before tagging this release.
- Manual Unity/Foxglove/RViz2 acceptance covered camera JPEG GC allocation, OpenH264 video, point-cloud hot paths, IMU covariance publishing, R2FU Jazzy runtime import, native DDS PointCloud2/TF visualization, and Unity Replay Sync follow behavior.

## 1.9.4 - 2026-05-27

### Added

- ROS2 For Unity sample and acceptance coverage now includes RViz2-ready standard visualization flows, standard message publishing, and synchronized imported Unity project samples.
- Repository validation now includes stronger public-boundary checks so release gates do not depend on private workspace notes, ignored outputs, or machine-local sibling repositories.
- Additional smoke and helper coverage was added for MCAP conformance, ROS2 bridge behavior, native encoder tooling, package validators, and performance regression checks.

### Changed

- FoxgloveManager-generated MCAP recording file names now use UTC timestamps with fractional ticks (`yyyyMMdd_HHmmss_fffffffZ`) instead of local-time second precision. External scripts that parse recording names should not assume the older `yyyyMMdd_HHmmss.mcap` suffix.
- Console logger warning and error output now includes severity labels such as `[Foxglove][Warning]` and `[Foxglove][Error]`.
- MCAP LZ4 writer defaults now favor real-time recording throughput; set `McapWriterOptions.Lz4CompressionLevel` explicitly when smallest-file compression is more important.
- Replay keeps the legacy behavior for CRC-mismatched chunks by default (`UseWithWarning`), with `Skip` and `Throw` available for strict tools.
- `McapReplayEngine.MaxMessagesPerTick = 0` remains the unlimited-per-tick replay mode; negative values clamp to `1`.
- JSON timestamp DTOs normalize inbound `nsec >= 1_000_000_000` into whole seconds while continuing to emit normalized values.
- ROS2 bridge runtime state, adapter package detection, demo cleanup, OpenH264 diagnostics, and release package validation were hardened for clearer failure modes and better repeatability.
- Package metadata, README version references, changelog, and release notes are synchronized for v1.9.4.

### Verified

- GitHub Actions passed for runtime tests, analyzer freshness, package structure checks, and docs checks.
- Runtime validation suite passed locally.
- Extended runtime, local evidence, MCAP conformance, ROS2 visualization, and standard message validation gates passed locally.
- Release package, ROS2 For Unity runtime package, and ROS2 For Unity adapter package validators passed locally.
- Public docs link/path/encoding checks, repository private-boundary checks, Python compile checks, quick performance baseline, and git whitespace checks passed locally.

## 1.9.3 - 2026-05-24

### Added

- Real-project ROS2 For Unity integration validation for the rebuilt Jazzy Windows x64 runtime package.
- Manual Unity interaction acceptance for ROS2 string publish/subscribe through both the facade component path and direct runtime path.
- Python-based external ROS2 smoke helper for Windows Jazzy graph checks without interactive PowerShell command composition.
- Architecture coupling and repository-boundary evidence for keeping planned refactors organized by high cohesion and low coupling.

### Changed

- The optional ROS2 For Unity runtime package was refreshed from newly rebuilt `ros2-for-unity` and `ros2cs` artifacts.
- Runtime integration docs now distinguish package runtime loading from direct `Assets/Ros2ForUnity` imports, with package-mode evidence kept explicit.
- Package metadata, README version references, changelog, and release notes are synchronized for v1.9.3.

### Verified

- Runtime validation suite passed.
- Release package validation passed.
- Version synchronization dry-run reported all 1.9.3 references aligned.
- Rebuilt ROS2 For Unity artifact hash was checked before integration: `22baf2b624b0fb171efc94b403876491a66e57b39b6f747a3c2e30644ce32188`.
- Automated and manual Unity acceptance confirmed external ROS2 graph topic discovery, Unity-to-ROS2 echo, and ROS2-to-Unity inbound string delivery.

## 1.9.2 - 2026-05-24

### Added

- Official MCAP conformance runner integration using the project-owned Python wrapper.
- MCAP writer option parity controls for chunking, compression, CRC, summary, and direct-message profiles.
- Streaming MCAP reader/query parity coverage for indexed and sequential fallback paths.
- Decoded MCAP DataLoader view for JSON, Protobuf, and unsupported/malformed payload classification.
- ROS2 CDR typed decode v1 for supported generated deserializers.
- Repository boundary CI that blocks tracked `Plan/` and `Developer/` private workspace files.

### Changed

- MCAP conformance outputs are kept under repo-level `build/` paths instead of Unity package directories.
- Phase16 validation now fails when `Plan/` or `Developer/` files are tracked by git.
- Package metadata, README version references, changelog, and release notes are synchronized for v1.9.2.

### Verified

- Runtime validation suite passed.
- Release package validation passed.
- Version synchronization dry-run reported all 1.9.2 references aligned.
- Repository boundary check passed for private `Plan/` and `Developer/` folders.

## 1.9.1 - 2026-05-23

### Added

- Local MCAP DataLoader facade for initialization, channel/schema inventory, message iteration, and latest-at backfill.
- Summary-less and direct-message MCAP fallback support, including zero-chunk/no-summary compatibility fixtures.
- Remote MCAP data-source boundary prototype with local manifest/data DTOs, authorization denial behavior, and exact-byte local reader round trips.
- Official compatibility gate fixtures covering Unity-authored indexed MCAP, Unity-authored direct MCAP, official Python chunked Zstd MCAP, and official Python unchunked/no-summary MCAP.
- Manual acceptance evidence for Unity recording, replay preflight, Unity replay, Foxglove Desktop local-file open, compatibility fixtures, and remote-boundary non-overclaim.

### Changed

- MCAP backfill now uses latest-at reader support instead of materializing unbounded `0..T` query windows.
- No-index sequential fallback now has bounded message and payload limits and reports explicit DataLoader warnings.
- Indexed and sequential chunk CRC mismatch behavior is aligned as a hard failure.
- Remote prototype data reads now expose an explicit stream response for larger files and a disposable ownership contract.
- Schema/channel decoding avoids record-sized temporary allocations and validates bounded buffer segments.
- Package metadata, README version references, changelog, and release notes are synchronized for v1.9.1.

### Verified

- Runtime validation suite passed with `All checks passed`.
- Targeted MCAP indexed reader regression passed with 44 checks.
- Targeted MCAP DataLoader hardening validation passed with 37 checks.
- Analyzer DLL freshness build passed with 0 warnings and 0 errors.
- GitHub Actions for the release PR passed: docs check, package check, runtime tests, and analyzer freshness.
- Manual Unity/Foxglove acceptance confirmed Zstd and uncompressed recordings, replay preflight hash match, local replay, Unity-authored compatibility fixtures, Foxglove Desktop local-file open, and remote-boundary non-overclaim.

## 1.9.0 - 2026-05-22

### Added

- Optional ROS2 For Unity package line with a lightweight adapter package and a separate Jazzy Windows x64 runtime package.
- Runtime package metadata for the Jazzy Windows x64 path, including manifest, file inventory, checksum, third-party notices, and package-path loading patch.
- FoxRun canonical manifest, runtime schema info, MCAP schema metadata, schema evidence sidecar, and replay schema identity guard coverage.
- Replay pose ownership arbitration and replay batch-boundary hardening so same-`LogTime` message groups are not split by tick caps.
- FoxRun analyzer and generation-model hardening, including unsupported-type diagnostics and IL2CPP-oriented generated-source equivalence checks.

### Changed

- Root README support boundaries now describe the 1.9 ROS2 For Unity adapter/runtime split instead of treating runtime packaging as only future work.
- The `Not Supported` list now distinguishes unsupported general ROS2 For Unity platform/distro coverage from the supported Jazzy Windows x64 preview runtime path.
- Package metadata, README version references, changelog, and release notes are synchronized for v1.9.0.

### Verified

- Version synchronization dry-run reported all 1.9.0 references already aligned.
- Runtime validation suite passed.
- Release package validation passed with 31 checks.
- Manual acceptance should cover Unity Play Mode, Foxglove, IL2CPP, MCAP replay, and the optional R2FU Jazzy Windows x64 adapter/runtime smoke path before publishing.

## 1.8.0 - 2026-05-17

### Added

- Optional ROS2 bridge output path that mirrors selected Unity publisher CDR payloads to a localhost ROS2 sidecar.
- ROS2 message schema catalog, minimal CDR writers, and publisher integration for transform, scene cube, camera, camera calibration, laser scan, raw point cloud, and Draco point cloud payloads.
- ROS2 bridge topic namespace controls, per-publisher bridge topic overrides, simple QoS presets, queue/drop/failure counters, and Inspector health diagnostics.
- ROS2 bridge sample scene, Foxglove layout, launch file, WSL-friendly run scripts, and package documentation for manual validation.
- Release evidence checks covering package docs, bridge sample assets, sidecar launch behavior, layout topic wiring, and ROS2 bridge acceptance artifacts.

### Changed

- ROS2 bridge health checks now keep Windows-local `ros2` CLI setup separate from a valid WSL sidecar workflow.
- The ROS2 bridge sample layout uses direct Foxglove WebSocket topics, while ROS2 sidecar topics keep their `/unity2foxglove` namespace.
- Scene cube frame ids are sanitized consistently so transform and scene entity frames align in Foxglove 3D.
- Package metadata, README version references, changelog, and release notes are synchronized for v1.8.0.

### Verified

- Runtime validation suite passed.
- Targeted ROS2 bridge validation passed.
- Release package validation passed.
- Manual validation covered Unity Play Mode, Foxglove WebSocket panels, WSL Ubuntu 24.04, ROS2 Jazzy, sidecar launch, ROS2 topic list/info/echo, topic rate checks, QoS inspection, camera, laser scan, point cloud, scene cube, and Foxglove 3D rendering.

## 1.7.0 - 2026-05-17

### Added

- Optional Draco output mode for `FoxglovePointCloudPublisher`, publishing `foxglove.CompressedPointCloud` protobuf payloads on `/unity/point_cloud_draco`.
- Bundled Windows native Draco plugin `Unity2FoxgloveDracoNative.dll` for in-process XYZ point-cloud compression.
- Runtime P/Invoke wrapper and Inspector `Check Draco` validation for the bundled native plugin.
- Compressed point-cloud smoke probes, MCAP inspection tooling, and Phase 87-89 validation coverage.

### Changed

- Raw `foxglove.PointCloud` remains the default path, while Draco is available as an opt-in point-cloud output mode.
- The hidden Phase 87 compressed point-cloud spike publisher now uses the bundled native plugin path instead of requiring a helper executable.
- Documentation, troubleshooting, Inspector reference, evidence templates, and third-party notices now describe the bundled Draco DLL flow.

### Verified

- Runtime validation suite passed.
- Phase 87, Phase 88, and Phase 89 targeted validation passed.
- Release package validation passed.
- Manual Foxglove validation confirmed Inspector Draco availability, `/unity/point_cloud_draco` schema, and 3D point-cloud rendering.

## 1.6.0 - 2026-05-16

### Added

- MCAP indexed reader surface with summary, metadata, attachment, chunk, message, and CRC validation paths exposed for replay preflight and smoke testing.
- Camera output modes for `foxglove.CompressedVideo`, including H.264 via FFmpeg, H.265/HEVC via FFmpeg, H.264 via Cisco OpenH264 runtime installation, and an experimental Windows Media Foundation H.264 backend.
- Subscription-aware heavy-topic demand gating so expensive camera, scene, laser, transform, and point-cloud payload work runs only when a subscriber or MCAP recorder needs it.
- Global default publisher rate policy and fixed-rate next-due scheduling to keep live publish cadence stable under variable Unity frame rates.
- First-layer high-throughput point-cloud QoS with point-count budget, packed-byte budget, first-point sampling, uniform-stride sampling, voxel-grid LOD, and a protocol-level point-cloud smoke probe.
- Demo point-cloud smoke source for visible 1000-point Foxglove 3D panel validation.

### Changed

- Reorganized the manager Inspector into workflow-oriented sections and added focused Inspector surfaces for MCAP replay preflight, camera output selection, and point-cloud QoS.
- Clarified FFmpeg setup as manual guidance rather than automatic installation, while keeping OpenH264 runtime installation explicit and pinned.
- Synchronized package metadata, README version references, changelog, and release notes for v1.6.0.

### Fixed

- Improved live publish cadence so configured rates no longer collapse because of frame-to-frame remainder loss.
- Reduced unnecessary heavy-topic work when Foxglove panels are not subscribed, improving camera and point-cloud runtime behavior.

### Verified

- Runtime validation suite passed.
- Release package validation passed.
- Manual Foxglove smoke validation covered H.264/H.265/OpenH264 camera video and point-cloud QoS visualization.

## 1.5.0 - 2026-05-14

### Added

- 200-series follow-up note for the multi-client playback-control timeout storm observed when Foxglove Desktop and Foxglove Web are connected at the same time.

### Changed

- Reorganized runtime and editor package folders by feature/category while preserving namespaces, public APIs, serialized fields, and Unity `.meta` GUIDs.
- Renamed broad source roots to clearer package-facing names, including `Runtime/Components`, `Runtime/Utilities`, and `Runtime/Schemas/MessageDefinitions`.
- Grouped generated protobuf artifacts under `Runtime/Schemas/Proto/Generated/Messages` and descriptor artifacts under `Runtime/Schemas/Proto/Generated/Descriptors`.
- Grouped MCAP I/O, Core session/replay/recording assets, Transport WebSocket/security/clock code, Editor tooling, and component-side publishers/adapters into focused folders.
- Synchronized package metadata, README version references, changelog, and release notes for v1.5.0.

### Fixed

- Reduced normal WSS client churn noise by keeping TLS/WebSocket pre-handshake disconnect diagnostics quiet by default, with opt-in logging still available for debugging.

### Verified

- Runtime validation suite passed.
- Release package validation passed.
- Quick performance baseline passed.

## 1.4.0 - 2026-05-13

### Added

- Unity-native secure WebSocket mode through `ManagedWssBackend`, using PFX certificates and `SslStream` while reusing the managed WebSocket protocol path.
- Optional shared query-token gate with fixed-time comparison and redacted Inspector/log display.
- Root CA distributor and Inspector local-development certificate generation workflow for WSS smoke tests.
- FoxRun `OnTrigger` publish mode for explicit event-style telemetry snapshots.
- Paused MCAP replay scrubbing with scene-only latest-at snapshots and bounded panel-history rebuild after seek debounce.

### Changed

- `FoxgloveManager` now exposes `WebSocket` / `SecureWebSocket` transport mode selection and WSS security fields in the Inspector.
- Hosted Foxglove Web URL generation now matches the official plain-loopback behavior and switches to `wss://` only when secure mode is selected.
- Replay seek handling now clears stale data-priority queues, broadcasts `didSeek` playback state, and suppresses live publishers during replay more consistently.
- Script documentation now points to the reorganized `Scripts/release`, `Scripts/build_tools`, `Scripts/performance`, and `Scripts/smoke` entry points.

### Fixed

- Hardened WebSocket handshake limits, playback-clock reads, service lifecycle cleanup, client-publish state cleanup, replay bounds checks, and generated FoxRun source escaping.

### Verified

- Historical verification evidence for v1.4.0 was not recorded in this changelog before tagging.
- Treat this entry as release-history documentation only; do not use it as validation evidence for later releases.

## 1.3.0 - 2026-05-12

### Added

- Internal release-document and package-metadata synchronization for the v1.3.0 package line.

### Changed

- README badges, package metadata, and release note links were aligned for v1.3.0.

### Verified

- Historical verification evidence for v1.3.0 was not recorded in this changelog before tagging.
- Treat this entry as release-history documentation only; do not use it as validation evidence for later releases.

## 1.2.0 - 2026-05-11

### Added

- Dedicated typed sensor publishers for `foxglove.PointCloud`, `foxglove.LaserScan`, and `foxglove.CameraCalibration`.
- Shared message builders for point cloud, laser scan, and camera calibration payload construction.
- Runtime validation and manual acceptance notes for Phase 49 sensor typed publisher parity.

### Fixed

- Completed the `foxglove.PointCloud` JSON schema field item metadata so Foxglove Desktop can parse JSON mode.

### Verified

- Runtime validation suite: `All checks passed.`
- Release package validation: `27 check(s) passed.`
- Manual FullDemo smoke verified PointCloud, LaserScan, and CameraCalibration in Protobuf and JSON modes.

## 1.1.0 - 2026-05-10

### Added

- Camera protobuf parity: `FoxgloveCameraPublisher` can publish `/unity/camera` as official `foxglove.CompressedImage` protobuf.
- Shared camera protobuf builder for constructing `foxglove.CompressedImage` messages with raw JPEG bytes in the official `bytes data` field.
- Runtime validation for camera protobuf payload roundtrip, timestamp mapping, frame ID, format, and raw byte preservation.

### Changed

- New `FoxgloveManager` components now default Publisher Encoding to Protobuf.
- JSON camera publishing remains available through Manager or per-publisher encoding override.
- JSON-only publishers continue to fall back to JSON automatically under the Protobuf default.
- Schema coverage documentation now identifies protobuf as the preferred camera streaming path.

### Verified

- Runtime validation suite: `All checks passed.`
- Release package validation: `27 check(s) passed.`
- Quick performance baseline: `10/10 PASS`.

## 1.0.0 - 2026-05-09

### Added

- WebSocket server: pure C# implementation of RFC 6455, supporting the Foxglove WebSocket protocol (subprotocol `foxglove.sdk.v1`)
- JSON and Protobuf encoding: JSON serialization for all Foxglove schema messages; Protobuf with official schema catalog (46 schemas) and encoding policy
- Schema support: `foxglove.FrameTransform`, `foxglove.SceneUpdate`, `foxglove.CompressedImage`, `foxglove.Log` (JSON); full official Foxglove proto catalog
- Unity MonoBehaviour integration: `FoxgloveManager`, `FoxgloveTransformPublisher`, `FoxgloveSceneCubePublisher`, `FoxgloveCameraPublisher`, `ProtobufPublisher<T>`
- Publisher encoding policy: global manager default, per-publisher override, dual-format Transform/SceneCube, Protobuf-only generic publisher
- FoxRun: `[FoxRun]` attribute for one-line auto-publish to Foxglove topics, with dual-track Roslyn ISG + Player build `.g.cs` fallback
- Parameters: `getParameters` / `setParameters`, with `parametersSubscribe` / `parametersUnsubscribe` for real-time push
- Services: `advertiseServices` / `unadvertiseServices` / `callService`, main-thread-safe `DrainServiceCalls()` dispatch
- ConnectionGraph: publisher/subscriber topology broadcast
- ClientPublish: Foxglove-to-Unity message publishing
- Assets: `fetchAsset` support with configurable multiple Asset Roots
- PlaybackControl: playback control command support
- MCAP Writer: real-time WebSocket message recording to .mcap files
- MCAP Reader: .mcap file parsing, extracting Schema/Channel/Message/Attachment records
- MCAP Replay: replay recorded files to Foxglove
- MCAP compression: LZ4 and Zstd compression support
- MCAP Attachment/AttachmentIndex: record and index arbitrary binary attachments
- MCAP chunk CRC: generation and validation for chunk integrity
- MCAP summary CRC: Footer `summary_crc` generation and reader validation
- MCAP writer hot-path allocation reduction: direct-write message records into chunk buffer
- Transport backpressure: per-client bounded send queues with Control/Data priority, drop-oldest policy, slow-client disconnect
- Transport health/observability: read-only transport stats snapshot API and Inspector health section
- Performance baseline: quick/full .NET harness with JSON output and Python scripted runner
- IL2CPP build: link.xml preservation, batch build editor script
- `FoxgloveParameterComponent`: drag-and-drop parameter exposure component
- Automated dotnet tests covering all functional modules
- Demo project (`Unity2Foxglove`): ready-to-run demonstration scene
- Sample (`BasicVisualization`): minimal setup example
- Sample (`FullDemoVisualization`): complete experience with Parameters, Services, FoxRun, MCAP
- Logger bridge: `IFoxgloveLogger` interface, making protocol errors traceable in Unity Console, dotnet tests, and IL2CPP Player

### Changed

- Package renamed from `dev.foxglove.sdk` to `dev.unity2foxglove.sdk`
- Removed dependency on external Python bridge process; WebSocket server runs in-process in Unity
- Refactored Transport abstraction layer, supporting Managed Backend (pure C#) and Native Backend (reserved)

### Fixed

- Phase 16 code review: various code quality improvements, null checks, resource disposal

### Known Limitations

- WebGL platform is not supported (depends on `TcpListener`)
- macOS / Linux platforms have not been verified
- WSS/TLS and authentication are not implemented in v1.0.0. This historical limitation changed in v1.4.0: optional Unity-native WSS/TLS and a lightweight shared query-token gate are now available, but production authentication/authorization is still out of scope.
- Native Backend (C implementation) has not yet been integrated into the transport layer

### Phase189 Component MessagePack certification

- Added a maintained Unity acceptance scene, bounded manual coordinator, live/deterministic probe, batch diagnostic, and strict run-identity MCAP inspector.
- Component sessions freeze their active descriptors; pending topic/JSON edits apply only after Manager restart, and the final MessagePack generation owns the authoritative recording.
- MessagePack remains a custom-client format; built-in panels without schemaless MessagePack support are not evidence.
