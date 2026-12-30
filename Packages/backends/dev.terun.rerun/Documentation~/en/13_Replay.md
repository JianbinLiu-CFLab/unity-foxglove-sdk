# Replay a Recording in Unity

`RerunManager` can move the objects of a scene the way a `.rrd` file recorded them. It needs no Viewer and no other package.

## Start a Replay

1. Select the `RerunManager` and open **RRD Record & Replay**.
2. Choose the file with `...`, or click **Use Latest** for the newest file of the recording folder.
3. Click **Check File**. It shows the length of the recording and lists poses that have no object in the open scenes.
4. Turn on **Enable Replay** and enter Play Mode. Nothing is recorded or sent then.

In Play Mode, the box at the top of the Inspector has **Play**, **Pause**, **Stop Replay** and a slider for the time. **Start Replay** opens the file without **Enable Replay**. If a recording is running, click **Stop Recording** first.

## From a Script

```csharp
manager.ReplayFilePath = "Recordings/robot.rrd";
manager.ReplaySpeed = 0.5f;
if (manager.StartReplay())
    manager.SeekReplay(12.5);
```

| Member | Meaning |
| --- | --- |
| `StartReplay()` | Opens `ReplayFilePath` in the background. Returns `false` during a recording and if the `RerunManager` is disabled. |
| `PlayReplay()`, `PauseReplay()`, `StopReplay()` | `PlayReplay` starts again if the replay is at its end. `StopReplay` closes the file. |
| `SeekReplay(seconds)` | Goes to a time since the start of the recording. The scene follows a moment later. |
| `ReplaySpeed`, `ReplayLoop` | Can be changed at any time. `Time.timeScale` has no effect on the replay. |
| `ReplayTime`, `ReplayDuration` | In seconds. The length is zero until the file is open. |
| `ReplayState`, `ReplayError` | `Off`, `Opening`, `Paused`, `Playing` or `Failed`, and the reason for `Failed`. |
| `SetReplayTarget(path, transform)` | Selects the object for an entity path. |

## Which Object Moves

For every entity with a pose, the replay looks for an object in this order:

1. the object in **Replay Targets** or `SetReplayTarget`;
2. the object of a transform, box or pinhole publisher with this entity path, also below a publisher with `Include Children`;
3. the object at this place in the hierarchy: `world/Robot/Arm` is the object `Arm` below `Robot`.

Active objects come before inactive ones. Poses without an object are listed in the Console and do not disturb the others.

Like the Viewer, the replay combines the poses along the entity path. An object that is at the wrong place in the Viewer is at the same wrong place here. An object without a recorded pose at the current time, for example after `LogClear`, is where it was before the replay.

If several entities belong to one object, for example a transform and a box publisher with different rates, the newest recorded pose counts.

Boxes without an object are drawn as wireframes, at most 1000. An object with a `RerunBoxPublisher` for the same path also gets the recorded size.

## During a Replay

- Nothing is recorded or sent: `StartRecording()` only writes a warning, and publishers and logs do nothing.
- The control page refuses commands.
- 3D physics stands still in the whole scene.
- Poses are written after scripts and animations, so that these do not move the objects away. A script that moves objects in its own `LateUpdate` can still disturb the replay. Turn it off for the replay.

`StopReplay()`, disabling the `RerunManager` and leaving Play Mode put all objects back and let physics run again.

## Limits

- Objects are looked for once, when the file is open. After you load another scene, call `SetReplayTarget` or start the replay again.
- Only poses and boxes are replayed. Open the file in the Rerun Viewer to see images, points, plots and logs.
- The recording needs the timeline `source_time`, which this package always writes.
- Scales, matrices and named frames of recordings from other programs are not used.
- A recording that ends in the middle, for example after a crash, is replayed up to there. Opening it takes longer, because it has no index.
