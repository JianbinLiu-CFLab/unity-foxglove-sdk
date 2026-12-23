# Datasets

Local folder for recorded sensor data, such as LiDAR, camera, and IMU bags.
Put your own recordings here to view them in RViz2 or Unity.

Git tracks only this README. Everything else in this folder is ignored.

## What to Put Here

| Your recording | What to do |
| --- | --- |
| ROS 1 `.bag` file | Convert it once (see [Convert a ROS 1 Bag](#convert-a-ros-1-bag)) |
| ROS 2 bag folder with `.mcap` | Use it as is |
| ROS 2 bag folder with `.db3` | Use it as is, or [convert it to `.mcap`](../Tools/ros2_datasets/README.md#use-the-window) |

Keep the original files and the converted bags apart. Create the folders you
need:

```text
datasets/
  README.md
  rosbag1/
    <name>.bag        # your ROS 1 bags
  mcap/
    <name>_15s/       # converted 15-second clip (.mcap + metadata.yaml)
    <name>/           # full converted bag, or your own ROS 2 bag folder
```

The original `.bag` file is only read, never changed.

## Convert a ROS 1 Bag

Follow the [step-by-step guide](../Tools/ros2_datasets/README.md). It covers the
setup, the conversion, and playback in RViz2.

The converter finds topics by message type, so topic names do not matter:

| ROS 1 message | Result in the ROS 2 bag |
| --- | --- |
| `sensor_msgs/PointCloud2`, `sensor_msgs/Imu`, `sensor_msgs/CompressedImage`, `tf2_msgs/TFMessage` | Same message type |
| `livox_ros_driver/CustomMsg`, `livox_ros_driver2/CustomMsg` | `sensor_msgs/msg/PointCloud2` |
| `sensor_msgs/Image` (`rgb8`, `bgr8`, `mono8`) | JPEG `sensor_msgs/msg/CompressedImage` on `<topic>/compressed` |

Topics with other message types are skipped and listed.

## Before You Copy Large Files

- **Cloud sync**: if the repository is inside a synced folder, exclude
  `datasets/` from syncing first. `.gitignore` does not stop cloud uploads.
- **Disk space**: converted bags are not compressed. A full conversion can need
  more space than the original bag.
- **Sharing**: recordings can show faces, license plates, and locations. Check
  the license and privacy terms of a dataset before you share it or anything
  made from it.

## Keep Data Somewhere Else

Set `U2F_DATASET_ROOT` to use a different folder, for example a larger drive or
one folder shared by several clones:

```powershell
$env:U2F_DATASET_ROOT = '<path-to-your-datasets>'
```

Relative bag names are read from the first location that is set:
`--dataset-root`, `U2F_DATASET_ROOT`, or this folder. Absolute paths are used as
they are.
