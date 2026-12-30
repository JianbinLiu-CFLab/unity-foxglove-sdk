# ROS2 Bridge Provider and Sample

`dev.unity2foxglove.ros2bridge` is the optional localhost sidecar transport
Provider. It depends directly on `dev.unity2foxglove.sdk` and has no package or
assembly dependency on `dev.unity2foxglove.ros2forunity`.

## Installation combinations

| Goal | Unity packages |
| --- | --- |
| Foxglove WebSocket, MCAP, replay, core Terun | `dev.unity2foxglove.sdk` |
| Sidecar ROS2 publish and subscribe | SDK + `dev.unity2foxglove.ros2bridge` |
| Direct in-process ROS2 | SDK + `dev.unity2foxglove.ros2forunity` + one matching runtime |
| Independent Bridge and native fanout | SDK + Bridge + R2FU + one matching R2FU runtime |

Bridge never needs an R2FU runtime or custom-typesupport binary inside Unity.
R2FU never needs the Bridge package. Installing both adds two independent
Providers; it does not merge their lifecycle or wire representation.

## One Manager, stable Provider IDs

The one `FoxgloveManager` Inspector owns routing:

- Publish selects zero or more stable Provider IDs;
- Subscribe selects exactly one Provider when subscriptions are enabled;
- a configured unavailable Provider fails closed with no fallback;
- uninstalled and unconfigured Providers are silent.

The stable IDs are:

```text
foxglove.websocket
unity2foxglove.r2fu
unity2foxglove.ros2bridge
```

Foxglove Publish Encoding and Subscribe Encoding are independent and apply
only to `foxglove.websocket`. Bridge always uses Provider-owned ROS type
mapping plus XCDR1 little-endian CDR. R2FU uses its own typed ROS path. Neither
ROS Provider consumes `TerunEncoding`.

## What the sample proves

The imported **ROS2 Bridge Sample** keeps ordinary sensor publishers and adds
three `foxglove_msgs/msg/Log` Terun contracts:

| Direction | Topic | Expected observation |
| --- | --- | --- |
| Publish | `/ros2_bridge_sample/publish` | ROS2 receives changing Unity values |
| Subscribe | `/ros2_bridge_sample/subscribe` | Unity displays remote A on the main thread |
| `PublishAndSubscribe` | `/ros2_bridge_sample/duplex` | Remote A is not immediately echoed; a later local B publishes once |

The sample scene is saved by `Ros2BridgeSampleSceneBuilder`, not handwritten
YAML. `Scripts/samples/sync_ros2_bridge_sample.py --dry-run` proves the package
sample and checked-in demo import are byte-identical, including Unity meta
files.

## Sidecar preflight and launch

Unity does not install, launch, restart, or update the sidecar. Build and
source it in a separate ROS2 shell:

```bash
source /opt/ros/$ROS_DISTRO/setup.bash
mkdir -p ~/u2f_ros2_ws/src
cd ~/u2f_ros2_ws/src
ln -s <repo>/Tools/ros2_bridge/unity2foxglove_ros2_bridge unity2foxglove_ros2_bridge
cd ~/u2f_ros2_ws
colcon build --packages-select unity2foxglove_ros2_bridge --symlink-install
source install/setup.bash
ros2 pkg prefix unity2foxglove_ros2_bridge
ros2 interface show foxglove_msgs/msg/Log
```

Then launch it explicitly:

```bash
ros2 launch unity2foxglove_ros2_bridge unity2foxglove_bridge.launch.py host:=127.0.0.1 port:=8767 payload_format:=cdr-with-encapsulation
```

The ROS2 Bridge sidecar is IPv4-loopback-only (`127.0.0.1`). The sidecar validates the
accepted peer family and address. Arbitrary remote hosts, wildcard/LAN/public
peers, TLS, ROS services, ROS actions, and ROS parameters are outside this
product boundary.

## Simulation time on `/clock`

The **Clock Publisher** component publishes Unity game time on `/clock` as
`rosgraph_msgs/msg/Clock`. ROS 2 nodes that set `use_sim_time` then use the same
time as the Unity sensors, also when Unity pauses, runs in slow motion, or drops
frames.

`/clock` changes the time of every `use_sim_time` node in the ROS domain, so
Unity never starts it by itself. Configure the scene before entering Play Mode.

1. On `FoxgloveManager`, set **Time Source** to `Simulation`. See the
   [Time Source reference](../../../dev.unity2foxglove.sdk/Documentation~/en/12_Inspector_Reference.md#311-time-source).
2. In **Data Transport > Publish Data > Publish Destinations**, select the ROS2
   Bridge.
3. On a GameObject, choose
   **Add Component > Foxglove > ROS2 Bridge > Clock Publisher**.
4. Start the sidecar, then the ROS 2 nodes with `use_sim_time`.

```bash
ros2 topic echo /clock
```

The component publishes after every physics step and every frame in which game
time advances. While `Time.timeScale` is `0`, it repeats the last time once per
second, so nodes that start later still get a valid time.

- Use only one `/clock` publisher in a ROS domain. Do not use this component
  together with `ros2 bag play --clock`. If the scene also has the R2FU Clock
  Publisher, only one of the two publishes. The other one logs a warning and
  waits.
- With `System` time, MCAP replay, or **Enable Playback Control**, the component
  publishes nothing and logs a warning.
- `/clock` has its own connection to the sidecar, so large point clouds and images
  on the main connection do not hold it up. It can arrive before sensor data that
  has an earlier time.
- An older sidecar has no connection for `/clock`. Unity then uses the main one and
  logs a warning, and large messages delay `/clock`. Build the sidecar again from the
  same version as the package.
- If this connection breaks and does not come back within 2 seconds, Unity also uses
  the main one and logs a warning. It returns to the separate connection as soon as
  that works again.
- When Unity itself pauses, for example to free memory, `/clock` pauses too.
- `/clock` stops while the sidecar is not connected and continues with the
  current time after a reconnect. Another Clock Publisher can take over in the
  meantime and then keeps `/clock` until it stops.
- If the sidecar runs with `--allowed-topic`, add `/clock` to the list. Otherwise
  the sidecar refuses it and the component logs a warning. A refusal is valid until
  the sidecar restarts. `/clock` then starts by itself.

## Protocol, CDR, and bounds

The package and C++ sidecar consume the same U2R2 v1/v2 byte authority. v1
publish and health compatibility remains frozen. v2 adds correlated publisher
and subscription operations, one data-session lease, bounded concurrent
health/provenance probes, fair per-contract data queues, reserved control
capacity, replay high-water marks, removal tombstones, and immutable reconnect
lease snapshots.

Inbound messages require exact `encoding: "cdr"`, representation
`xcdr1-le`, and the `00 01 00 00` encapsulation prefix. Official Foxglove ROS2
messages use generated registries; supported Terun DTOs use the Bridge
physical emitter and an exact generated ROS interface identity. Unsupported
types or representations are rejected rather than reinterpreted.

RViz2-native `sensor_msgs`, `tf2_msgs`, and `visualization_msgs` mappings are
outside this sample. Use the R2FU standard-visualization samples when native
RViz2 topics are required.

All header, payload, queue, contract, replay, tombstone, transient/in-flight,
handshake, read/write, join, and shutdown limits are immutable and listed in
[U2R2_PROTOCOL.md](U2R2_PROTOCOL.md).

One message can have up to 64 MiB. A sidecar from before this limit was raised
rejects messages above about 3.9 MiB, for example dense point clouds. Unity then
counts them as failed frames with the error `the request and response reservation
exceed replay bytes`. Build the sidecar again from the same version as the package.

Large messages also need time on the way to ROS 2. In a test with the Unity Editor
on Windows and the sidecar in WSL on the same computer, point clouds of 4, 7.5 and
12 MiB at 10 Hz all arrived. Unity stayed at its limit of 100 fps, and its longest
frame took 55 ms. The Bridge sends one message at a time, so other topics wait
behind a large cloud. Only `/clock` has a connection of its own. Other programs that
need the CPU make this worse. Reduce the points or the rate in this case.

The Bridge keeps the memory of sent point clouds and compressed images for the next
ones until its session ends, but not more than about 256 MiB. A cloud of 12 MiB takes
16 MiB, and up to eight clouds of a topic can wait to be sent. At the limit, the memory
that was not used for the longest time goes first.

64 MiB is the limit of the protocol, not a size that the default settings can send.
A message has to reach ROS 2 within **Send Timeout (ms)** of the Bridge settings,
1000 ms by default. A single 64 MiB message took longer in the Unity Editor. Unity
then counts it as a failed frame and connects again, which also interrupts all other
topics. Increase the timeout for messages of this size. The sidecar holds several
copies of a message while it publishes it, so its memory use grows with the largest
message.

## Lifecycle and diagnostics

The hidden serialized `Ros2BridgeTransportProvider` companion is created only
after explicit setup/selection. The Manager freezes selection into the next
session; Play Mode edits do not mutate the active session.

Observed neutral states are `Starting`, `Ready`, `Degraded`, `Reconnecting`,
`Failed`, and `Stopped`. Publish and Subscribe readiness are separate. A
connected socket cannot manufacture Subscribe readiness. Stable bounded
diagnostics expose contract/queue/resource counters and retired worker exits;
configuration alone is never reported as runtime success.

Shutdown stops admission, cancels reconnect/read work, closes the socket,
invalidates the generation, and joins workers while worker-reachable resources
remain alive. A delayed worker moves into the bounded retirement owner rather
than having its resources disposed underneath it.

## Provenance boundary

U2R2 and its implementation are original. The project reviewed architectural
ideas from Unity-Technologies/ROS-TCP-Connector; no implementation code or
comments were copied. The exact inspected revision, files, license blob, and
`materialCopied: false` result are frozen in
`Tools/ros2_bridge/unity2foxglove_ros2_bridge/PROVENANCE.json`. No additional
third-party notice is claimed for material that was not reused.

See [ROS2_PACKAGE_SPLIT_MIGRATION.md](ROS2_PACKAGE_SPLIT_MIGRATION.md) before opening
pre-split scenes or rebuilding scripts.
