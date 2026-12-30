# RViz2 MarkerArray Acceptance

This source-only sample publishes one animated cube scene marker through the optional ROS2 For Unity route. It maps deterministic Unity marker state to `visualization_msgs/msg/MarkerArray` and publishes it on `/markers`.

The marker frame is fixed directly in `map`. The sample also publishes one minimal `/tf` transform, `map -> phase130_marker_origin`, so RViz2's Fixed Frame can resolve `map` without a persistent fixed-frame warning:

```text
frame_id = map
tf = map -> phase130_marker_origin
topic = /markers
type = visualization_msgs/msg/MarkerArray
```

The sample is intentionally narrow. It does not add arbitrary marker types, mesh resources, text markers, interactive markers, PointCloud2, Camera/Image, MCAP replay fanout, rosbag2, or any core SDK ROS2 dependency.

## Requirements

- A Unity project with `dev.unity2foxglove.ros2forunity`.
- A ROS2 For Unity runtime package or external ROS2 For Unity import.
- The compile symbol `UNITY2FOXGLOVE_ROS2_FOR_UNITY`.
- A sourced ROS2 and RViz2 environment (on Windows, use `<ros2-root>\.pixi\envs\default\python.exe <ros2-root>\Scripts\ros2-script.py`).

## Unity Setup

1. In Package Manager, import the `RViz2 MarkerArray Acceptance` sample.
2. Add `UNITY2FOXGLOVE_ROS2_FOR_UNITY` if the runtime package did not add it automatically.
3. Add `Rviz2MarkerArraySample` to a scene object.
4. Enter Play Mode and wait for the component status to report ready and publish counts to increase.

The default topic is `/markers` because that is the common RViz2 convention for marker displays. The message type is `visualization_msgs/msg/MarkerArray` because RViz2 understands it directly.

Marker IDs are deterministic positive 31-bit values produced from stable marker names with FNV-1a. `DELETE` uses the same namespace and ID as the previous `ADD`, and the sample also emits `DELETEALL` periodically to prove cleanup behavior. Marker lifetime is zero, which means the marker persists until another marker message deletes or replaces it. To leave RViz2 clean after a manual run, stop after a `DELETEALL` frame has been observed or restart RViz2 before the next run.

Open the included `rviz2_markerarray.rviz` config in RViz2 once Unity is publishing. Leave `ROS_AUTOMATIC_DISCOVERY_RANGE` unset for same-machine discovery unless you are deliberately debugging discovery behavior.

## Manual ROS2 Commands

Run these after your ROS2 environment is sourced. On Windows, invoke `<ros2-root>\.pixi\envs\default\python.exe <ros2-root>\Scripts\ros2-script.py` in place of bare `ros2`.

```text
$ ros2 topic info -v /tf
$ ros2 topic info -v /markers
$ ros2 topic echo --once /tf tf2_msgs/msg/TFMessage
$ ros2 topic echo --once /markers visualization_msgs/msg/MarkerArray
```

Repository maintainers can also run the automated Windows acceptance helpers documented under **ROS2 Sample Acceptance Helpers** in `Scripts/README.md`.

## PASS Criteria

- `/tf` has a publisher endpoint from `unity2foxglove_phase130_markerarray` and echoes `map -> phase130_marker_origin`.
- `/markers` has a publisher endpoint from `unity2foxglove_phase130_markerarray`.
- `/markers` echo contains `frame_id: map`, namespace `unity2foxglove`, type `CUBE`, and zero marker lifetime.
- RViz2 shows the Grid and MarkerArray display without persistent fixed-frame or stale marker errors.
