# Time, coordinates and custom mappings

A generated FoxRun source takes one snapshot. Each selected output reads that snapshot. An ordinary publisher submits a typed value. The adapter does not decode Foxglove wire payloads.

## Align a capture

Select a single event, topic and frame ID. Compare the MCAP message log time to the Rerun `source_time` value in integer nanoseconds. Verify the payload as well. A difference of zero confirms recording fidelity for that event. It says nothing about synchronization between physical devices.

| Input | Timeline | Interpretation |
| --- | --- | --- |
| Manager UTC or Unix ROS header | `source_time` | Timestamp in Unix nanoseconds |
| Relative ROS or bag time | `sim_time` | Duration in nanoseconds. May move backwards after a seek. |
| Unity elapsed time | `unity_time` | Duration in nanoseconds, via the UnityMonotonic overload of `RerunTimelineBuilder.TryBuild` |
| Adapter ingestion | `log_time` | Diagnostic UTC snapshot time |
| Capture sequence | `log_tick` | Sequence per producer. It can restart with a new session. |

Never align unrelated clocks by their integer values. Use separate Native routers when topics use different domains. MCAP channel sequence numbers and Rerun ticks have independent owners.

## Interpret positions

Unity positions map to `(x, y, -z)` and rotations to `(-x, -y, z, w)`. The camera optical frame adds a half-turn around X. Native ROS forward-left-up vectors and the vector part of IMU quaternions map to `(-y, z, -x)`. The quaternion scalar stays unchanged. Apply each conversion once. Supply matching frame IDs for camera intrinsics and images. The adapter repeats the optical rotation at the capture time of a delayed image if it predates the first rotation. Intrinsics keep their own calibration timestamps.

VirtualImu reports absolute rotation. Look under `sensors/imu/<frame>/<topic>/orientation` for the world-space quaternion. The separate path prevents a moving parent frame from rotating the measurement a second time. Acceleration and angular velocity remain body-frame measurements.

## Register a conversion

Run this code before the Manager captures a session. Pass a provider on an inactive host, then activate that host. A registration applies to subsequent sessions of that provider.

```csharp
using Unity.FoxgloveSDK.Rerun;

public readonly struct Distance
{
    public readonly int Millimeters;
    public Distance(int millimeters) => Millimeters = millimeters;
}

public static class RangeMapping
{
    public static void Configure(RerunTransportProvider provider)
    {
        provider.Mappings.RegisterScalar<Distance>(d => d.Millimeters * 0.001);
    }
}
```

Publish a typed `Distance` value. A reading of 1250 becomes 1.25 metres. Use `RegisterText<T>` for a string or `RegisterUnityPose<T>` for a Unity pose. Registration does not teach the FoxRun generator a new wire format. Closed concrete types work without reflection. Do not register the same type twice or replace built-in scalar and sensor mappings.

JSON, Protobuf and MessagePack published manually continue through the existing Manager and optional mirror. They do not enter this typed conversion path.
