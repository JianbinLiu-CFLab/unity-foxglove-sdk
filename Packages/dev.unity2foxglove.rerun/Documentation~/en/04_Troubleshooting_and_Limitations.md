# Diagnose output

## Start with one event

Choose FileOnly, use a writable directory, and check the active session in the provider Inspector. Publish one known sample, disable the Manager, and open the displayed RRD path. Check the entity, time and value. Then add the live endpoint.

| Symptom | First check |
| --- | --- |
| Duplicate shared assemblies | Apply `UNITY2RERUN_USE_EXTERNAL_SHARED_DEPS` on the active build target and check for additional NuGet copies. |
| Provider unselected | Check the Manager default publish list and the topic's explicit IDs. Restart the Manager after editing. |
| `rerun` command not found | Install the Viewer as described in [Installation](01_Installation_and_Dependencies.md), then restart Unity Hub and Unity so they read the new `PATH`. |
| No window after **Open Rerun Viewer** | Another program already uses the endpoint port. It may be a Viewer that is already open. Close it or choose another port. |
| No Viewer data | Check the server address, the HTTP/2 handler and both prerequisite packages. Compare reconnects with completed local sends. |
| RRD missing or empty | Check file faults, write permission, the actual generation-specific filename and the number written after stop. Check whether replay is suppressing live sources. |
| No DDS | Confirm the Native package, runtime, scripting define, domain and QoS. Check the bridge topic and router result. |
| No camera | Use a graphics device with asynchronous readback. Choose JPEG and a nonempty frame ID. Check the sensor rejection diagnostic. |
| Missing cloud | Inspect frame bytes, point count, ingress rate budget, finite coordinates, output format and the per-sink queue limits. |

The disk and live senders have separate bounded queues. Full queues drop or reject data. File writes, live admissions, completed send calls and receiver observations measure different stages. Reconnecting resends recording metadata and may leave gaps. Live messages have a 4 MiB limit. Queue limits exclude in-flight writes and temporary encoding buffers. A timed-out stop leaves cleanup with the worker until the blocked operation returns.

## Current limits

- Rerun output is publish-only. Replay suppression blocks live routes. Rerun-driven control and offline MCAP conversion are outside this package.
- Use finite scalars. Integer precision is limited to the inclusive range from −2^53 to 2^53. TextLog accepts up to 64 KiB of UTF-8.
- Use JPEG for Unity camera output. Raw RGB, H.264, H.265 and Draco are unsupported. Native compressed-image ingress accepts JPEG and PNG.
- Native point clouds reject invalid coordinates as a whole. Intensity can map to grayscale. The original intensity channel is not preserved. IMU components are admitted separately.
- Scene updates support permanent named boxes and uniform-color line strips that follow their frame. Enable **Frame Locked** on the cube publisher. An unlocked entity rejects the whole Rerun update because it would need a fixed pose at capture time. Deletion, expiry, indexed geometry and other primitive types are unsupported.
- The Windows sample uses one Manager. The adapter excludes WebGL. See the [sensor table](../../README.md#unity-sensor-output) for the full mapping limits.
