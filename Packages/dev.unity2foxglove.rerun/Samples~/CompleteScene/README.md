# Complete Scene

A small robot drives around some crates. It moves an arm, looks through a camera and measures distances. All of it is recorded, so this scene is a good first test of recording and replay. You do not need the live transport.

## Record

1. Open `CompleteScene.unity` and press Play.
2. Stop after about ten seconds.
3. Select `Rerun`, click **Open Folder** in its Inspector, and open the new file in Rerun Viewer.

## Replay

1. Select `Rerun` and open **RRD Record & Replay**.
2. Click **Use Latest**, then **Check File**. No pose is without an object.
3. Tick **Enable Replay** and press Play.

## What Is in the Scene

| Object | Components | In the recording |
| --- | --- | --- |
| Rerun | Rerun Manager, Scalar, System Info, Text Log | `metrics/fps`, `system/...`, `logs/scene` |
| Robot | Transform with Include Children | the pose of `world/Robot` and of everything below it |
| Body, UpperArm, LowerArm, Crate1 to Crate5 | Box | boxes |
| Eye | Camera Image, Pinhole Camera | the image and the frustum at `world/Robot/Eye` |
| Lidar | Laser Scan, Point Cloud | `world/laser_scan`, `world/laser_scan_outline`, `world/point_cloud` |

`RerunCompleteSceneRobot` moves the robot and measures the distances with `Physics.Raycast`. It gives them to the two sensor components with `PublishRanges` and `PublishPoints`. Copy this part when your own sensor provides the data.
