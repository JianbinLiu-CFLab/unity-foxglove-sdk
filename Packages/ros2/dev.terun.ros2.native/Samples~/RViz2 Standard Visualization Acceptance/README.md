# RViz2 Standard Visualization Acceptance

This source-only sample verifies the optional ROS2 For Unity route with standard ROS2 visualization messages. It publishes `tf2_msgs/msg/TFMessage` on `/tf` and `sensor_msgs/msg/LaserScan` on `/scan` for RViz2.

It is intentionally narrow. It does not add PointCloud2, MarkerArray, Camera/Image, MCAP replay fanout, rosbag2, or any core SDK ROS2 dependency.

## Requirements

- A Unity project with `dev.unity2foxglove.ros2forunity`.
- A ROS2 For Unity runtime package or external ROS2 For Unity import.
- The compile symbol `UNITY2FOXGLOVE_ROS2_FOR_UNITY`.
- A sourced ROS2 and RViz2 environment (on Windows, use `<ros2-root>\.pixi\envs\default\python.exe <ros2-root>\Scripts\ros2-script.py`).

## Unity Setup

1. In Package Manager, import the `RViz2 Standard Visualization Acceptance` sample.
2. Add `UNITY2FOXGLOVE_ROS2_FOR_UNITY` if the runtime package did not add it automatically.
3. Add `Rviz2TfLaserScanSample` to a scene object.
4. Enter Play Mode and wait for the component status to report ready and publish counts to increase.

The sample publishes this frame tree:

```text
map -> base_link -> laser
```

RViz2 should use `map` as the fixed frame. Open the included `rviz2_tf_laserscan.rviz` config in RViz2 once Unity is publishing. Leave `ROS_AUTOMATIC_DISCOVERY_RANGE` unset for same-machine discovery unless you are deliberately debugging discovery behavior.

## Manual ROS2 Commands

Run these after your ROS2 environment is sourced. On Windows, invoke `<ros2-root>\.pixi\envs\default\python.exe <ros2-root>\Scripts\ros2-script.py` in place of bare `ros2`.

```text
$ ros2 topic info -v /tf
$ ros2 topic info -v /scan
$ ros2 topic echo --once /tf tf2_msgs/msg/TFMessage
$ ros2 topic echo --once /scan sensor_msgs/msg/LaserScan
```

Repository maintainers can also run the automated Windows acceptance helpers documented under **ROS2 Sample Acceptance Helpers** in `Scripts/README.md`.

## PASS Criteria

- `/tf` and `/scan` each have a publisher endpoint from `unity2foxglove_phase128_rviz2`.
- `/tf` echo contains `map`, `base_link`, and `laser`.
- `/scan` echo contains `frame_id: laser` and non-empty finite ranges.
- RViz2 shows the TF tree and receives the LaserScan display without persistent fixed-frame, missing-transform, stale-transform, or extrapolation errors.
