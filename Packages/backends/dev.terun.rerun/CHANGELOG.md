# Changelog

All notable changes to this package are documented here.

The format is based on [Keep a Changelog](https://keepachangelog.com/).

---

## Unreleased

The first release of the package.

### Added

- `RerunManager` records `.rrd` files, streams to Rerun Viewer, or does both. Files, Viewers and connections open in the
  background, and file and live output do not stop each other.
- Recordings go to `Recordings` in the Unity project, or to `Recording Directory`. Every file name contains the UTC start
  time, so recordings do not overwrite each other. Files can be compressed with LZ4.
- Recordings store small rows of one entity together. A file with ten scalars at 50 Hz is about 89 % smaller that way.
- `Auto Launch Viewer` and **Open Rerun Viewer** open a Viewer, which stays open for the next recording. `Reconnect` keeps
  trying after a lost connection.
- Publisher components for text, numbers, poses, boxes, camera images, pinhole cameras, point clouds, laser scans and
  information about the system. `Include Children` on `RerunTransformPublisher` publishes a whole robot, with every pose
  captured at the same moment.
- `PublishPoints(...)` and `PublishRanges(...)` publish a point cloud or a laser scan from a script. `Voxel Size Meters` and
  `Max Points` thin out large clouds.
- `Default Publish Rate Hz` on `RerunManager` for all publishers that do not set their own rate. A publisher that a script
  adds uses its own rate until `PublishRateSource` is `UseManagerDefault`.
- Images and point clouds are encoded in the background. `SkippedFrames` and `SkippedClouds` count what was left out because
  the computer was too slow. Camera images need a graphics device with asynchronous readback.
- `RerunManager` methods for scripts: `LogScalar`, `LogText`, `LogTransform`, `LogPinhole`, `LogBoxes3D`, `LogLineStrips3D`,
  `LogPoints3D` and others. `isStatic` writes data that is valid at every time, for example a map. `LogClear` removes an
  entity, or everything below it.
- `[Terun]` records the fields and properties of a script and the pose of its object, also in IL2CPP Players. The type of the
  value decides what is recorded. It is in the namespace `Terun`, and values without `Hz` follow the default publish rate of
  the Manager.
- Replay of `.rrd` files in Unity: `Enable Replay` on `RerunManager`, or `StartReplay()` from a script, moves the objects of
  the scene the way they were recorded, with play, pause, seek, speed and loop. Nothing is recorded or sent meanwhile, and
  stopping puts all objects back.
- The timelines `log_tick` and `source_time`. Rows of the same frame share their `source_time`.
- `RerunOutputSession` records without a scene, for example from tools and other threads.
- The Inspector of `RerunManager` starts with the state of the recording and explains problems. The Inspectors of the
  publishers show the measured rate, and explain objects that are moved twice, objects that share an entity path, and images
  that do not fit their pinhole.
- Six samples. **Complete Scene** is a moving robot with a camera and range sensors, ready to record and replay.

### Known limitations

- The Windows Editor and Windows Players with IL2CPP are tested. macOS and Linux are not tested in Unity.
- Live output needs `YetAnotherHttpHandler` in the project.
- The package cannot be installed in the same project as the Foxglove SDK (`dev.unity2foxglove.sdk`). Compilation then stops
  with an explanation.
