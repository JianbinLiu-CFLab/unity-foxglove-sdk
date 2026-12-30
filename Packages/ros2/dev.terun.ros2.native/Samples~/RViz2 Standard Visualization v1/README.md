# RViz2 Standard Visualization v1

This docs/config kit consolidates the source-only ROS2 For Unity RViz2 workflow for the v1 topic set:

```text
/tf
/scan
/points
/markers
```

It is not a publisher sample by itself. Import the three publisher samples first:

```text
RViz2 Standard Visualization Acceptance
RViz2 PointCloud2 Acceptance
RViz2 MarkerArray Acceptance
```

Then import this kit if you want the combined RViz2 config and checklist.

## Scope

The v1 workflow is sample-driven. It covers `tf2_msgs/msg/TFMessage`, `sensor_msgs/msg/LaserScan`, generic unorganized `sensor_msgs/msg/PointCloud2`, and cube-only `visualization_msgs/msg/MarkerArray`.

It does not add CameraInfo, raw Image, CompressedImage, IMU, Odometry, PoseStamped, NavSatFix, services, actions, MCAP replay fanout, rosbag2 interop, or a global Inspector mapping UI. Normal Foxglove WebSocket, MCAP, Replay, Terun, and `foxglove_msgs` ROS2 bridge workflows remain separate from this optional ROS2 For Unity path. The core Unity2Foxglove SDK remains ROS-free.

## Requirements

- A Unity project with `dev.unity2foxglove.ros2forunity`.
- A ROS2 For Unity runtime package or external ROS2 For Unity import.
- The compile symbol `UNITY2FOXGLOVE_ROS2_FOR_UNITY`.
- A sourced ROS2 and RViz2 environment (on Windows, use `<ros2-root>\.pixi\envs\default\python.exe <ros2-root>\Scripts\ros2-script.py` and `<ros2-root>\bin\rviz2.exe`).

## Unity Setup

1. Import the three publisher samples listed above.
2. Add `UNITY2FOXGLOVE_ROS2_FOR_UNITY` if the runtime package did not add it automatically.
3. Add `Rviz2TfLaserScanSample`, `Rviz2PointCloud2Sample`, and `Rviz2MarkerArraySample` to scene objects.
4. Configure a single owner for each TF edge. In particular, avoid conflicting `map -> base_link` publishers. Preferred setup: let `Rviz2TfLaserScanSample` own `map -> base_link -> laser`, and turn off `Publish Shared Base Tf` on `Rviz2PointCloud2Sample` so it only publishes `base_link -> point_cloud_sensor`.
5. Enter Play Mode and wait for all publish counts to increase.
6. Launch RViz2 with the included `rviz2_standard_visualization.rviz` config.

## Manual ROS2 Diagnostics

Use bare ROS2 commands only after the ROS2 environment is already known-good. On Windows, prefer `<ros2-root>\.pixi\envs\default\python.exe <ros2-root>\Scripts\ros2-script.py`:

```text
$ ros2 topic info /tf
$ ros2 topic info /scan
$ ros2 topic info /points
$ ros2 topic info /markers
$ ros2 topic echo --once /tf
$ ros2 topic echo --once /scan
$ ros2 topic echo --once /points
$ ros2 topic echo --once /markers
```

Repository maintainers can also run the automated Windows acceptance helper and evidence templates documented under **ROS2 Sample Acceptance Helpers** in `Scripts/README.md`.

## RViz2 Checks

- Fixed Frame is `map`.
- TF shows `map`, `base_link`, `laser`, and `point_cloud_sensor`.
- LaserScan receives `/scan`.
- PointCloud2 receives `/points`.
- MarkerArray receives `/markers`.
- There are no persistent fixed-frame, missing-transform, stale-transform, or extrapolation errors.

## PASS Criteria

- All four topics (`/tf`, `/scan`, `/points`, `/markers`) echo live payloads from Unity.
- RViz2 displays TF, LaserScan, PointCloud2, and MarkerArray cleanly.

This kit does not bump the package version or create a release tag by itself. Versioning and release tags remain part of the separate release process.
