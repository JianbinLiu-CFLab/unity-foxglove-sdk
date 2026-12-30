# RViz2 PointCloud2 Acceptance

This source-only sample publishes a generic unorganized point cloud through the optional ROS2 For Unity route. It uses Unity2Foxglove `PointCloudFrame` data, packs it with `PointCloudPackedDataBuilder`, maps the packed fields to `sensor_msgs/msg/PointCloud2`, and publishes the result on `/points`.

It also publishes `/tf` so RViz2 can use `map` as the fixed frame:

```text
map -> base_link -> point_cloud_sensor
```

The sample is generic and not vendor-specific. It does not add organized clouds, PointCloud2 subscription, LiDAR vendor presets, MarkerArray, Camera/Image, MCAP replay fanout, rosbag2, or any core SDK ROS2 dependency.

## Requirements

- A Unity project with `dev.unity2foxglove.ros2forunity`.
- A ROS2 For Unity runtime package or external ROS2 For Unity import.
- The compile symbol `UNITY2FOXGLOVE_ROS2_FOR_UNITY`.
- A sourced ROS2 and RViz2 environment (on Windows, use `<ros2-root>\.pixi\envs\default\python.exe <ros2-root>\Scripts\ros2-script.py`).

## Unity Setup

1. In Package Manager, import the `RViz2 PointCloud2 Acceptance` sample.
2. Add `UNITY2FOXGLOVE_ROS2_FOR_UNITY` if the runtime package did not add it automatically.
3. Add `Rviz2PointCloud2Sample` to a scene object.
4. Enter Play Mode and wait for the component status to report ready and publish counts to increase.

When this sample runs alone, leave `Publish Shared Base Tf` enabled. When it runs in the consolidated v1 acceptance scene with the LaserScan sample, turn `Publish Shared Base Tf` off so the LaserScan sample owns `map -> base_link` and this sample only publishes `base_link -> point_cloud_sensor`.

The default topic is `/points` because that is the common RViz2 convention for point cloud displays. The message type is `sensor_msgs/msg/PointCloud2` because it is the ROS2 standard point cloud message RViz2 understands directly.

The v1 payload is an animated synthetic wave with 1000 points, 50 columns, 0.08 m spacing, and 0.35 m wave height. It remains unorganized:

```text
height = 1
width = 1000
```

Open the included `rviz2_pointcloud2.rviz` config in RViz2 once Unity is publishing. Leave `ROS_AUTOMATIC_DISCOVERY_RANGE` unset for same-machine discovery unless you are deliberately debugging discovery behavior.

## Manual ROS2 Commands

Run these after your ROS2 environment is sourced. On Windows, invoke `<ros2-root>\.pixi\envs\default\python.exe <ros2-root>\Scripts\ros2-script.py` in place of bare `ros2`.

```text
$ ros2 topic info -v /tf
$ ros2 topic info -v /points
$ ros2 topic echo --once /tf tf2_msgs/msg/TFMessage
$ ros2 topic echo --once /points sensor_msgs/msg/PointCloud2
```

Repository maintainers can also run the automated Windows acceptance helpers documented under **ROS2 Sample Acceptance Helpers** in `Scripts/README.md`.

## PASS Criteria

- `/tf` and `/points` each have a publisher endpoint from `unity2foxglove_phase129_pointcloud2`.
- `/tf` echo contains `map`, `base_link`, and `point_cloud_sensor`.
- `/points` echo contains `frame_id: point_cloud_sensor`, `height: 1`, `width: 1000`, non-empty fields, and non-empty data.
- RViz2 shows the TF tree and receives the PointCloud2 display without persistent fixed-frame, missing-transform, stale-transform, or extrapolation errors.
