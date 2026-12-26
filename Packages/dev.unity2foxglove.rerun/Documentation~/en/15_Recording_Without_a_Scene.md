# Recording Without a Scene

`RerunManager` and the publishers are the normal way to record. `RerunOutputSession` is the part below them. It writes the same files and the same live output, but it needs no GameObject. Use it in tools, tests and programs that run on their own threads.

```csharp
using System;
using Unity.RerunSDK.Core;

public static class ScanRecorder
{
    public static void Run()
    {
        var options = new RerunOutputSessionOptions
        {
            ApplicationId = "scan_recorder",
            RrdPath = "Recordings/scan.rrd",
            WriteViewCoordinates = true,
        };
        using var session = new RerunOutputSession(options);
        for (var tick = 0; tick < 100; tick++)
        {
            var now = DateTime.UtcNow.Subtract(DateTime.UnixEpoch).Ticks * 100;
            var time = new RerunTimelineSnapshot(new[]
            {
                new RerunTimelineEntry("log_tick", tick, RerunTimelineKind.Sequence),
                new RerunTimelineEntry("source_time", now, RerunTimelineKind.TimestampNs),
            });
            session.WriteScalar("sensor/temperature", 20 + 0.1 * tick, time);
            session.WriteTransform3D("world/sensor", 0, 1, 0.1f * tick, 0, 0, 0, 1, time);
        }
        session.Stop();
        UnityEngine.Debug.Log($"{session.Diagnostics.Written} rows written, {session.Diagnostics.Dropped} dropped {session.Diagnostics.LastError}");
    }
}
```

## How It Works

- Every `Write...` call encodes the data and puts it into the queues of the outputs. A thread per output writes the queues. The lists that you pass must not change until the method returns.
- A call returns `true` when at least one output accepted the data. This does not mean that the data is on the disk or in the Viewer yet. When a queue is full, or after a failure, the data is dropped and counted.
- The file is opened in the background, too. If that fails, `IsRunning` becomes `false` and `Diagnostics.LastError` has the reason.
- `Stop()` writes what is waiting and completes the file. It waits at most `ShutdownTimeoutMilliseconds`, one second by default, for all outputs together. If the disk is blocked for longer, the thread completes the file when it can.

## Outputs

| `OutputMode` | Result |
| --- | --- |
| `FileOnly` (default) | A file at `RrdPath`. An existing file is replaced. |
| `LiveOnly` | A connection to a running Viewer at `GrpcEndpoint`. The session never starts a Viewer. |
| `FileAndLive` | Both, with the same recording ID. One output keeps working when the other one fails. |

| Counter | Meaning |
| --- | --- |
| `Diagnostics` | Rows of the file: queued, written, dropped, failed, and the last error |
| `LiveDiagnostics` | State of the connection, its queue and the last error |
| `LiveAccepted`, `LiveUnsent` | Messages that the live queue took, and messages that were lost while they were being sent |
| `LiveStopTimedOut` | `true` when the connection did not end in time |

## Values

- Positions, rotations and boxes are written as they are. Use `RerunCoordinateConverter` to convert values from Unity. With `WriteViewCoordinates` the entity `world` gets the axes that these converted values have: right, up, back.
- `WriteTransform3D` takes the position and the rotation as x, y, z, w. The pose is relative to the parent in the entity path. The overload with `parentFrame`, for example `tf#/frames/base`, is for a parent outside the path.
- `WritePoints3D` with an empty list removes the last points from the Viewer. Use it for a scan that saw nothing.
- `WritePinhole` with a timeline snapshot without entries is a fixed calibration. Otherwise, use the time of the image.
- `WriteBoxes3D` takes half sizes. `WriteLineStrips3D` needs at least two points per strip. Colors are RGBA numbers with red in the highest byte, for example `0xFF8000FF`.
- Give every row the timeline `source_time` if the file is to be [replayed in Unity](13_Replay.md).
