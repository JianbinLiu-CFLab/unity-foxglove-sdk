# Unity2Foxglove Rerun Adapter (`dev.unity2foxglove.rerun`)

Optional FileOnly Rerun telemetry output Provider (`unity2foxglove.rerun`) for `dev.unity2foxglove.sdk`.

## Host Project Installation (Route A)

Unity Package Manager only permits Git URL dependencies in the host project's `Packages/manifest.json` (never inside a package's own `package.json`). Add both `dev.unity2rerun.sdk` (pinned to the locked Route A commit with `?path=/Packages/dev.unity2rerun.sdk`) and `dev.unity2foxglove.rerun` in your Unity project's `Packages/manifest.json`:

```json
{
  "dependencies": {
    "dev.unity2foxglove.sdk": "1.9.7",
    "dev.unity2rerun.sdk": "https://github.com/JianbinLiu-CFLab/unity-rerun-sdk.git?path=/Packages/dev.unity2rerun.sdk#15b45af02d4a437dd620584dfa583db2fc5c0d17",
    "dev.unity2foxglove.rerun": "file:../../Packages/dev.unity2foxglove.rerun"
  }
}
```

When `dev.unity2foxglove.sdk` and `dev.unity2rerun.sdk` are installed in the same Unity project, add the following scripting define symbol in **Project Settings -> Player -> Scripting Define Symbols** for your target platform:

```text
UNITY2RERUN_USE_EXTERNAL_SHARED_DEPS
```

This disables the duplicate copies of `Google.Protobuf` (`3.29.3`), `K4os.Compression.LZ4` (`1.3.8`), and `K4os.Hash.xxHash` (`1.0.8`) bundled inside `dev.unity2rerun.sdk` so `dev.unity2foxglove.sdk` remains the sole active owner across Editor, Win64, and Linux64 targets.

## FoxRun and FileOnly output

Add the Rerun Transport Provider to the Manager GameObject. Select
`unity2foxglove.rerun` in the Manager publish list, or select it on a topic.
A topic without explicit IDs inherits the Manager defaults. The following
declaration selects both outputs even when the Manager defaults to WebSocket.

```csharp
[FoxRun("/robot/velocity", PublishTransportIds = new[] {
    FoxgloveWebSocketTransport.Id, "unity2foxglove.rerun"
})]
private float Velocity => _velocity;
```

To record without a WebSocket listener, select only the Rerun provider,
disable Foxglove output and use inherited topics. Rerun accepts publish
operations only. Explicit delivery policies and subscriptions are rejected.

| Captured value | Rerun output |
| --- | --- |
| Signed and unsigned integers, float, double | Scalar. Integers outside the inclusive range ±2^53 are rejected to prevent silent rounding. |
| bool | Scalar 0 or 1 |
| string | TextLog at INFO level, up to 64 KiB of valid UTF-8 |
| Vector2, Vector3 | Transform3D translation with identity rotation. Vector2 uses zero Z. |
| Quaternion, Pose | Transform3D with finite translation and unit rotation |

Single members use `telemetry/<topic>`. Grouped members have a child
entity per field. Unsupported members produce a rejection and other fields
still publish. The capture thread uses the generated accessors and never
decodes Foxglove wire data. Unity positions become (x, y, -z) and rotations
become (-x, -y, z, w). Canonical Transform3D payloads are already right-handed.

The Manager supplies one nanosecond timestamp to the capture. Rerun stores it
as `source_time`. The `log_tick` timeline preserves a generated object
sequence when available. Other captures use a zero-based per-topic counter
that restarts with each Manager transport session. MCAP assigns a separate
per-channel sequence on recording. Drops and suppressed outputs can make
recorded message counts differ.

## Recording lifecycle

Invalid configuration rejects registry capture. The registry freezes all
selected configurations before starting the outputs. An RRD open failure
appears in the Rerun publish status as `Failed` with diagnostic
`RERUN_OUTPUT`. Other providers stay available. A direct
`TryCaptureSession` call still requires a running output.

Each generation records to a unique
`<stem>.<yyyyMMdd-HHmmssfff>-g<generation>-<guid>.rrd` file.
The writer queue caps both bytes and message count. Slow disks can cause
drops, which appear in the session diagnostics. Shutdown has a bounded wait.
On timeout, the worker retains ownership and releases its resources when
the outstanding write returns (unity-rerun-sdk PR #24).
