# Changelog

All notable changes to Unity2Rerun SDK are documented here.

The format is based on [Keep a Changelog](https://keepachangelog.com/).

---

## Unreleased

### Added

- `Recording Directory` and `Recording Prefix` on `RerunManager`. Every file name
  contains the UTC start time, so recordings no longer overwrite each other.
- `Default Publish Rate Hz` on `RerunManager` and `Publish Rate Source` on
  publishers. Publishers added in the Editor follow the Manager. Publishers a script
  adds at runtime use their own rate until `PublishRateSource` is `UseManagerDefault`.
- Replay of `.rrd` files in Unity: `Enable Replay` on `RerunManager`, or `StartReplay()` from a
  script, moves the objects of the scene the way they were recorded, with play, pause, seek, speed
  and loop. Nothing is recorded or sent meanwhile, and stopping puts all objects back.
- `Reconnect` on `RerunManager`, `LastError` and `GetRecordingDiagnostics()`.
- The `RerunManager` Inspector is grouped like the `FoxgloveManager` Inspector. It starts
  with the state of the recording and explains problems. **Open Rerun Viewer** and
  **Open Folder** work with the mouse only.
- `log_tick` and `source_time` timelines. Rows logged in the same frame share
  their `source_time`.
- `RerunPointCloudPublisher.PublishPoints(...)` publishes a cloud from a script right away.
  `Voxel Size Meters` and `Max Points` thin out large clouds. Both are off by default.
- `Use Local Transform` and `Include Children` on `RerunTransformPublisher`. One component can
  publish a whole robot, with every pose captured at the same moment.
- `RerunBoxPublisher` shows an object as a box. `RerunSystemInfoPublisher` records frame rate,
  memory use and a description of the device.
- `RerunLaserScanPublisher.PublishRanges(...)` publishes a scan from a script right away.
- `RerunManager.LogClear(...)` removes an entity, or everything below it, from the Viewer.
- `isStatic` on the `RerunManager` methods for poses, pinholes, boxes, line strips and points
  writes data that is valid at every time, for example a map.
- Sample **Complete Scene**: a moving robot with a camera and range sensors, ready to record and
  replay. The quick start of the manual uses it.
- The Inspector of every publisher has the same order and shows the measured publish rate in
  Play Mode. It explains objects that are moved twice, objects that share an entity path, and
  images that do not fit their pinhole.
- `SkippedFrames` and `SkippedClouds` count what a publisher left out because it could
  not encode fast enough.
- Optional LZ4 compression for `.rrd` file Arrow payloads through `RerunManager.RecordingCompression`.

### Changed

- One attribute, `[Terun]`, replaces `[RerunLog]`, `[RerunScalar]` and `[RerunTransform]`. The type of
  the value decides what is recorded. Replace the three names in your scripts, and `RateHz` with `Hz`
  inside these attributes. Compiler errors start with `TERUN` instead of `RERUNLOG`.
- `RerunManager` opens files, Viewers and connections in the background. Play Mode
  no longer waits for the Viewer, and file and live output no longer stop each other.
- New `RerunManager` components record to `Recordings` in the Unity project.
  Components from older scenes keep their folder; `Output Path` is converted
  automatically, and fixed file names now get the start time too.
- The automatically opened Viewer stays open after recording stops and is used again.
- Disabling `RerunManager` stops recording. Enabling it again starts a new file when
  `Record On Start` is on.
- Camera settings are recorded at every publish tick instead of once.
- Recordings store up to 0.2 seconds of small rows of one entity together. A file with ten scalars
  at 50 Hz is about 89 % smaller. Point clouds and large images are written as before.
- Camera images are read back and encoded without blocking the main thread, and point
  clouds are encoded in the background. Stopping a recording waits for the last ones.
  Camera images now need a graphics device with asynchronous readback.
- A point cloud whose points disappear is cleared in the Viewer, and so is a laser scan without
  valid ranges.
- `RerunPinholeCameraPublisher` without an `Entity Path` uses the path of its camera, like
  `RerunCameraImagePublisher`, instead of `world/camera`. The Viewer then draws the image into the
  camera frustum. Set `Entity Path` to `world/camera` to keep the old path.
- Camera publishers that you add to an object with a camera now use that camera. Before, they used
  the main camera until you assigned another one.
- `RerunPinholeCameraPublisher` leaves the camera pose to a `RerunTransformPublisher` that already
  writes it.
- The package is now `dev.unity2foxglove.rerun` and is developed in the Unity2Foxglove repository.
  It was `dev.unity2rerun.sdk`. Assembly names, namespaces and script references are
  unchanged, so scenes keep their components.
- The package depends on `com.unity.collections` 2.5.7. Unity installs it
  automatically. Without it a new project had no `System.Runtime.CompilerServices.Unsafe`.
  It also needs the built-in module `com.unity.modules.physics`, because a replay pauses physics.
- Compilation stops with an explanation when the Foxglove SDK
  (`dev.unity2foxglove.sdk`) is installed in the same project.
- Live gRPC output is encoded from uncompressed Arrow messages even when `.rrd` file recording uses LZ4.

### Removed

- The constants `RerunPinhole.CameraXyzDown` and `RerunPinhole.CameraXyzForward`. They described the
  camera frustum that pointed backwards. Use `CameraXyzUp` and `CameraXyzBack`.
- The scripting define that turned off the bundled Protobuf and LZ4 DLLs in
  projects that also contained the Foxglove SDK. The two packages can no longer
  share a project.

### Fixed

- Recordings of IL2CPP builds stopped after the first row, without an error. The Editor was
  not affected.
- Object names with spaces, punctuation or letters outside of English appeared as numbers in the
  Viewer. `Demo Points` was `Demo32Points`. Their entity paths change in new recordings.
- The camera frustum and its image pointed backwards in the 3D view of the Viewer.
- Player builds failed when a script without `partial` inherited from a script with an attribute on
  its class.
- A wrong entity path in an attribute gave a compiler error that did not name the place.

## 0.4.0 - 2026-05-17

### Added

- `RerunPinhole` encoding and `RerunManager.LogPinhole` for Rerun `Pinhole` camera metadata.
- `RerunPinholeCameraPublisher`, `RerunPointCloudPublisher`, and `RerunLaserScanPublisher` sensor-oriented publisher components.
- Phase 11 smoke `.rrd` writer covering Pinhole, EncodedImage association, point clouds, and planar laser-scan visualization.

### Validation

- xUnit runtime suite passed 66/66 tests.
- `build/RRD/phase11_sensor_smoke.rrd` passed `rerun rrd verify`.
- Manual replay confirmed `/world/camera`, `/world/points`, `/world/laser_scan`, and `/world/laser_scan_outline`.

## 0.3.0 - 2026-05-10

### Added

- RRD footer and manifest finalization by default.
- Official `rerun rrd verify` compatibility for Phase3 and Phase8 smoke recordings.
- `EncodedImage`, `Boxes3D`, and `LineStrips3D` archetype support.
- Interactive 3D Control sample with camera image, cube box, trajectory, metrics, logs, and loopback sidecar control.
- Read-only live transport health snapshot API and Inspector diagnostics.
- `[RerunLog]` attribute-driven source generation and IL2CPP build-time generated-file fallback.
- FileOnly, LiveOnly, and FileAndLive output modes.

### Changed

- `RrdRerunBackend.Flush()` now flushes the stream without finalizing it.
- `RrdRerunBackend.Shutdown()` writes the full RRD End message and StreamFooter.
- Test smoke writers now use the same backend finalization path as runtime recording.

### Fixed

- Removed the known `Missing RRD footer / no RRD manifests` limitation for newly generated files.
- Prevented live transport diagnostics from changing bounded-queue send semantics.

### Known Limitations

- Windows Editor and Windows Standalone IL2CPP Player are the verified targets.
- Phase 8 sidecar control is Windows Editor focused; Player sidecar support remains a later validation item.
- Live gRPC requires project-level `YetAnotherHttpHandler`.
