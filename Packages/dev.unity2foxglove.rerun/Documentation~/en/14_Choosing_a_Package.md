# Choosing a Package

This repository contains two independent products. Each Unity project uses one of them.

| | Rerun package | Foxglove SDK |
| --- | --- | --- |
| Package | `dev.unity2foxglove.rerun` | `dev.unity2foxglove.sdk` |
| Viewer | Rerun Viewer | Foxglove |
| Recordings | `.rrd` | `.mcap` |
| Replay in Unity | Poses and boxes | Poses and more, see its manual |
| Main component | `RerunManager` | `FoxgloveManager` |
| Fields of a class | `[RerunLog]` | `[FoxRun]` |
| Commands from the viewer to Unity | No. A local control page for demos only | Parameters, services and publishing |
| Virtual lidar and IMU sensors | No. A script provides the data | Yes |
| ROS 2 | No | With `dev.unity2foxglove.ros2bridge` or `dev.unity2foxglove.ros2forunity` |

Choose by the viewer that your team uses. Choose the Foxglove SDK if you need ROS 2 or want to change values in Unity from the viewer.

## Why Not Both

The packages contain different versions of the same libraries, and two managers would record and replay the same scene independently. When both are installed, Unity stops compiling and the Console names the two packages. Remove one of them.

The ROS 2 packages of this repository need the Foxglove SDK, so they cannot be installed with the Rerun package either.

To use both products, create one Unity project for each. They can run at the same time.

## Opening Foxglove Recordings in Rerun

The Rerun command line converts `.mcap` files, for example recordings of the Foxglove SDK:

```powershell
rerun mcap convert recording.mcap -o recording.rrd
```

Converted files are for the Viewer. The replay in Unity does not play them, because they have no `source_time` timeline.
