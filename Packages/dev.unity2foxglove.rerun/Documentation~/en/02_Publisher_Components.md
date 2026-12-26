# Publisher Components

Publisher components let you record Rerun data through the Unity Inspector — no code required.

## RerunManager

The central hub. One per scene, typically on a dedicated `Rerun` GameObject.

| Field | Description |
|-------|-------------|
| Application Id | Name shown in Rerun Viewer |
| Output Mode | FileOnly / LiveOnly / FileAndLive |
| Recording Directory | Folder for `.rrd` files. Empty = `Recordings` in the Unity project |
| Recording Prefix | Start of the file name. The UTC start time is added to every file |
| Default Publish Rate Hz | Rate for publishers that follow the Manager and for `[Terun]` values without `Hz` |
| Recording Compression | `.rrd` file payload compression: None or Lz4. Live output remains uncompressed |
| Record On Start | Start recording automatically on Play |
| Write View Coordinates | Write `RIGHT_HAND_Y_UP` on `world` entity |

## RerunTransformPublisher

Publishes a Transform's position and rotation to `world/<entity>`.

| Field | Description |
|-------|-------------|
| Target | Transform to publish. Empty = self |
| Use Local Transform | Write the pose relative to the parent object, which must be published too. Off: the object appears at its place in the world |
| Include Children | Also publish every active object below the target |
| Entity Path | Custom path. Empty = auto from GameObject |
| Publish Rate Source | Follow the Manager's rate (default for components added in the Editor) or use this component's own rate (default for components added by a script at runtime) |
| Publish Rate Hz | 0 = every frame, 10 = 10 Hz. Every recording also starts with one publish |

Rerun combines the poses along an entity path: `world/Base/Arm` moves together with `world/Base`. The components for
poses, boxes, cameras, point clouds and laser scans take this into account, so their objects and points appear at
their place in the world wherever you put them. Data below a moving object can have its own rate, because it is placed
by the last recorded pose of that object. Until it is published again, the Viewer moves it along with the object.
For the same reason, your own timelines (`SetTimeSequence`, `SetTimeTimestampNs`, `SetTimeDurationNs`) must not go back
within one recording. The Console warns once if they do. To begin again at zero, start a new recording.

For a robot or another hierarchy, turn on **Include Children** on the topmost object. One component then publishes all
poses, captured at the same moment and written in the background. Entities below the target are named after their
objects, so objects that share a parent need different names.

The `Log...` methods of `RerunManager` write positions as you pass them. Below an entity with a pose, they must be
relative to that entity.

The Inspector warns when publishers in one hierarchy do not fit together. Entities have no scale. Distances are
measured in the world, so objects below a scaled parent are still at the right place.

One pose is one row. In the Unity Editor about 2,700 poses per second can be encoded, for example 90 objects at 30 Hz.
Larger hierarchies are published less often than requested, and the Inspector shows how many publishes were skipped.
An output records all poses of a hierarchy or none, so it needs room for all of them: a file takes up to 8,192 objects,
and the Viewer as many as `Max Live Queue Messages` allows (2,048 by default). Rows that wait to be written count too.

## RerunBoxPublisher

Publishes an object as a box, for example a cube, an obstacle or the bounds of a robot.

| Field | Description |
|-------|-------------|
| Target | Object to show as a box. Empty = self |
| Size | Edge lengths before the scale of the object. A Unity cube has the size 1, 1, 1 |
| Color | Box color |

The box is centered at the origin of the object. The component also publishes the pose of the object, unless a
`RerunTransformPublisher` already does.

## RerunSystemInfoPublisher

Publishes frame rate and memory use below `system`, and a description of the device once per recording.

| Entity | Content |
|--------|---------|
| `system/fps`, `system/frame_time_ms` | Average since the last publish |
| `system/gc_memory_mb`, `system/mono_used_mb` | Managed memory |
| `system/allocated_mb`, `system/reserved_mb` | Memory used and reserved by Unity |
| `system/info` | Application, Unity version, operating system, device model, processor and graphics device. The name of the computer is not recorded |

It publishes every five seconds by default and at most five times per second. Release builds leave out the memory values
that Unity only measures in the Editor and in development builds.

## RerunScalarPublisher

Publishes a numeric value to `<entity>`.

| Field | Description |
|-------|-------------|
| Source | Built-in data source (Fps, DeltaTime, TransformPosition, Constant, etc.) |
| Constant Value | Value when source is Constant |
| Target | Transform for position/rotation sources |

## RerunTextLogPublisher

Publishes a text log entry to `logs/<entity>`.

| Field | Description |
|-------|-------------|
| Message | Log body text |
| Level | INFO, WARN, ERROR, DEBUG, TRACE |
| Repeat | Publish continuously (false = one-shot) |
| Append Frame Count | Add frame number to message |

## RerunPoints3DPublisher

Publishes a small synthetic Rerun `Points3D` point cloud around the GameObject. It only tests the 3D view. Use `RerunPointCloudPublisher` for real points.

| Field | Description |
|-------|-------------|
| Point Count | Number of points to emit |
| Cloud Radius | Synthetic cloud radius around the GameObject |
| Point Radius | Rerun visual radius per point |
| Color | Point color |
| Animate | Rotate the synthetic point cloud over time |

## RerunPinholeCameraPublisher

Publishes Rerun `Pinhole` camera metadata, optionally with the camera pose on the same entity path. By default it uses the path of the camera object, like `RerunCameraImagePublisher`, so the Viewer draws the image into the frustum. Use the same resolution for both.

| Field | Description |
|-------|-------------|
| Camera | Camera to describe. Filled in when you add the component to an object with a camera. Empty = `Camera.main` |
| Entity Path | Empty = path of the camera object, for example `world/Main Camera` |
| Width / Height | Resolution used by `Pinhole:resolution` |
| Image Plane Distance | Frustum image-plane distance in the 3D view |
| Frustum Color | Wireframe color |
| Line Width | Wireframe radius used by Rerun `Radius` |
| Publish Camera Pose | Also publish `Transform3D` on the camera entity, unless a `RerunTransformPublisher` already does |

The camera space has the same axes as the world entity: `[3, 1, 6]` (right, up, back). It matches the camera pose, so the frustum looks where the camera looks. The first implementation derives `fx` and `fy` from Unity's vertical FOV and assumes `fx == fy`, which is suitable for visualization but not calibrated camera intrinsics.

## RerunPointCloudPublisher

Publishes external point-cloud frames or a set of Transform sources through Rerun `Points3D`.

| Field | Description |
|-------|-------------|
| Sources | Transforms used as point positions |
| Use Children When Sources Empty | Publish child transforms when no source array is assigned |
| Default Color | Point color for transform-derived points |
| Default Radius | Rerun visual radius per point |
| Voxel Size Meters | Keep one point per cube of this edge length. 0 keeps all points |
| Max Points | Largest number of points per cloud. More points are thinned out evenly. 0 = no limit |

Scripts have two ways to publish points in world space:

- `PublishPoints(positions, colors)` publishes right away, independent of the publish rate. The arrays can be
  changed as soon as it returns. It returns `false` without a recording, or while three earlier clouds are
  still being encoded.
- `SetFrame(RerunPointCloudFrame frame)` stores a cloud that the component publishes at its own rate until
  `ClearFrame()`. A frame without points clears the cloud.

Limits, conversion and encoding run in the background. `SkippedClouds` counts the clouds that were left out
because earlier ones were not finished.

## RerunLaserScanPublisher

Publishes planar laser-scan ranges as `Points3D` and, optionally, a `LineStrips3D` outline. The component casts no rays: a script provides the ranges. Without ranges it draws a generated demo scan.

| Field | Description |
|-------|-------------|
| Beam Count | Number of synthetic demo ranges when no external ranges are provided |
| Angle Min / Max | Scan fan in degrees. 0 is the right side of the object (its X axis), 90 is its front (its Z axis). For a sensor that looks ahead, use 0 to 180 |
| Range Min / Max | Valid range window |
| Publish Points | Emit `world/laser_scan` `Points3D` |
| Publish Line Strip | Emit `world/laser_scan_outline` `LineStrips3D` |
| Point Radius | Rerun visual radius per point |

Scripts have two ways to provide real scan data:

- `PublishRanges(ranges)` publishes right away, independent of the publish rate. It returns `false` without a recording.
- `SetRanges(ranges)` stores a scan that the component publishes at its own rate until `ClearRanges()`.

Invalid, NaN, infinite, or out-of-range samples are skipped. An empty scan, or one without any valid sample, removes the
last one from the Viewer. Only `ClearRanges()` returns to the demo scan.

## Clear and static data from scripts

`RerunManager.LogClear("world/part")` removes an entity from the Viewer from the current time on, with
`recursive: true` together with all entities below it. Earlier data stays in the recording and is visible again when you
move the time cursor back.

The `Log...` methods for poses, pinholes, boxes, line strips and points have an `isStatic` parameter. Static data is
valid at every time and needs to be written only once, for example for maps, fixed sensors and geometry that does not
move. Static data hides later data with a time on the same entity, so do not mix both.
