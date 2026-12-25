# Choose outputs for a scene

Select **Foxglove Manager** and tick **Rerun** under **Data Transport → Publish Data → Publish Destinations**. The Manager adds **Rerun Transport Provider** to the same GameObject and shows its settings. Choose the destinations before enabling the Manager. Rerun accepts publication only. Leave the subscribe provider empty unless another transport owns inbound commands.

| Goal | Manager publish IDs | Foxglove output | Rerun mode |
| --- | --- | --- | --- |
| WebSocket, MCAP and RRD | `foxglove.websocket`, `unity2foxglove.rerun` | On, enable recording | FileOnly |
| Both live viewers and files | Same two IDs | On, enable recording | FileAndLive |
| Local RRD only | `unity2foxglove.rerun` | Off | FileOnly |
| Rerun Viewer only | `unity2foxglove.rerun` | Off | LiveOnly |
| Native DDS and Rerun | `unity2foxglove.r2fu`, `unity2foxglove.rerun` | Off | FileOnly or FileAndLive |

For a Rerun-only project using this adapter, keep both SDK packages installed. The Manager supplies the clock and transport sessions without opening a WebSocket. Ordinary publishers inherit the Manager defaults. Explicit FoxRun selections affect only the declaring topic.

The Inspector shows the captured session and next-session settings separately. Disable the Manager, make changes and enable it again to apply them. Stopping the WebSocket alone leaves Rerun active. Each file session gets a new path. LZ4 applies only to RRD.

## Try the sensor range

In Package Manager, open **Unity2Foxglove Rerun Adapter → Samples → Multi-Endpoint Telemetry**. Import the sample, open `MultiEndpointTelemetry.unity` and press Play. A rotating camera observes a ring of targets. Compare the angle on screen with the plot for `/sample/yaw`. Inspect the JPEG, IMU axes and point returns. Use the on-screen buttons to change routes. Only one LiDAR configuration is active at a time.

The initial dual mode opens `ws://127.0.0.1:8765`. Files go to `Recordings` under the project or beside the Windows Player. For offline use, choose **File Only** on the inactive **Telemetry endpoints** object before entering Play Mode. For a Windows build, include the sample scene in Build Profiles, use IL2CPP and run with a graphics device.

## Native DDS and bag playback

Install the ROS2 For Unity adapter and one matching Windows runtime. For the repository layout, put the host project beside the checkout's `Packages` directory. The Editor looks for runtime candidates in that sibling directory. For example, a host at `unity-foxglove-sdk/Host` can use the following entries in `Host/Packages/manifest.json`.

```json
{
  "dependencies": {
    "dev.unity2foxglove.ros2forunity": "file:../../Packages/dev.unity2foxglove.ros2forunity",
    "dev.unity2foxglove.ros2forunity.runtime.jazzy.win64": "file:../../Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64"
  }
}
```

Merge these entries with the existing dependencies. Adjust the other relative paths if you move the host. Confirm that the Editor retains `UNITY2FOXGLOVE_ROS2_FOR_UNITY` after import. If it removes the symbol, check that the full selected package is present under the sibling `Packages` directory.

The sample enables its ROS2 button when the Native provider is available. Native output uses the compressed camera stream, IMU and packed LiDAR. The yaw value uses the generated FoxRun path. Custom ROS2 DTO publication needs compatible generated interfaces and type support.

To inspect a FAST-LIVO2 recording, first run `ros2 bag info <bag-directory>`. Identify topics of type `sensor_msgs/msg/PointCloud2`, `sensor_msgs/msg/CompressedImage` and `sensor_msgs/msg/Imu`. Raw Livox custom packets and raw images need conversion before this route can consume them.

1. Use a matching ROS domain and middleware on both sides. On **Telemetry endpoints** add the corresponding Native inbound bridges and one **Ingress Router**. Set the actual bag topics. Keep the incoming names separate from the sample's outgoing topics.
2. Select RosHeader for Unix header stamps or RosSimulation for relative stamps. Set the initial routes to Native before entering Play Mode. The router reads message stamps directly.
3. Run `ros2 bag play <bag-directory>`. Inspect the router result and Rerun entities under `ros2/<topic>`. Use `ros2 topic info <topic> --verbose` to check the publisher count and QoS. Ingress excludes the originating Native provider.
4. Stop the player and verify each completed file with `rerun rrd verify <file.rrd>`. A valid footer alone cannot establish that a sensor was received. Inspect the image, point positions and IMU components at a known stamp.

The separate ROS2 Bridge package supports its registered CDR bindings. It does not emit the Native inbound bridge events.
