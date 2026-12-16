# Multi-Endpoint Telemetry

Open **MultiEndpointTelemetry.unity** and enter Play Mode. In the Game view the rotating rig looks at a ring of range targets. The panel shows yaw, active session, WebSocket state and Rerun counters.

- **Foxglove + Rerun** starts the loopback listener on port 8765 and records MCAP and RRD under `Recordings`.
- **Rerun** records locally without starting the listener.
- **ROS2 + Rerun** needs the ROS2 For Unity Native package and a matching runtime. It uses the packed LiDAR configuration. Other modes use raw point clouds. Only one scan source runs at a time.

The sample starts in FileAndLive. Install YetAnotherHttpHandler 1.11.5 with its dependencies and start Rerun Viewer on port 9876, or choose FileOnly on **Telemetry endpoints** for offline use. The sample controls this inactive object and the rig on startup. To change the first mode, edit **Initial Routes** on **Sensor range** before Play.

Check `/sample/yaw`, `/sample/image/compressed`, `/sample/imu` and `/sample/points`. The sample uses layer 8 for raycast targets. Run it as a standalone scene. Switching outputs closes one recording and starts another. For bag messages and Native ingress see the adapter manual under `Documentation~/en`.
