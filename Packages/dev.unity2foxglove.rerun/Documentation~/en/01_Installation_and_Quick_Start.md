# Installation & Quick Start

This page takes you from an empty Unity project to a recording that you can watch in Rerun Viewer and replay in Unity. It needs no code.

You need Unity 6000.0 or later on Windows, and the Rerun Viewer: `pip install rerun-sdk`. See [Prerequisites](00_Prerequisites.md).

## Install the Package

1. Open `Window > Package Manager`.
2. Click `+` > `Install package from git URL...` and enter:

   ```text
   https://github.com/JianbinLiu-CFLab/unity-foxglove-sdk.git?path=/Packages/dev.unity2foxglove.rerun
   ```

   To keep a released version, add its tag at the end, for example `#rerun-v0.5.0`. The [releases page](https://github.com/JianbinLiu-CFLab/unity-foxglove-sdk/releases) lists the tags that exist; tags of this package start with `rerun-v`.

   With a copy of the repository on your disk, use `Install package from disk...` instead and select `Packages/dev.unity2foxglove.rerun/package.json`.

Unity also installs `com.unity.collections`.

Do not install this package in the same project as the Foxglove SDK (`dev.unity2foxglove.sdk`). See [Choosing a package](14_Choosing_a_Package.md). If the project contains the old package `dev.unity2rerun.sdk`, follow [Moving from dev.unity2rerun.sdk](11_Troubleshooting.md#moving-from-devunity2rerunsdk) first.

## Record and Replay the Sample Scene

### 1. Open the scene

In Package Manager, select **Unity2Rerun SDK**, open the **Samples** tab and import **Complete Scene**. Open `CompleteScene.unity` from the imported folder in `Assets/Samples`.

### 2. Record

Press Play. A small robot drives around some crates. Stop after about ten seconds.

### 3. Find the file

Select the object `Rerun`. The top of its Inspector shows the file. Click **Open Folder** to see it in the file manager. Recordings are in the folder `Recordings` of the Unity project, and every file name contains its start time.

### 4. Look at it in the Viewer

Drag the file into Rerun Viewer, or run `rerun <file>`. You see the robot, the crates, the image of its camera, the distances of its range sensor, the frame rate and a log message.

### 5. Replay it in Unity

1. Select `Rerun` and open **RRD Record & Replay** in its Inspector.
2. Click **Use Latest**, then **Check File**. It shows the length of the recording and no missing object.
3. Tick **Enable Replay** and press Play. The robot drives the recorded way. Move the time slider at the top of the Inspector.

Untick **Enable Replay** to record again. More in [Replay a recording in Unity](13_Replay.md).

### 6. Watch live

1. Install the live transport as described in [Prerequisites](00_Prerequisites.md#live-transport-grpc).
2. Select `Rerun` and set **Output Mode** in **Output & Security** to `File And Live`.
3. Press Play. A Viewer opens and shows the scene while it runs.

If something does not work, the reason is shown at the top of the Inspector of `Rerun`. See also [Troubleshooting](11_Troubleshooting.md).

## Add It to Your Own Scene

1. Create an empty GameObject, name it `Rerun` and add **Rerun Manager**. The default settings record to a file.
2. Add a publisher to every object that you want to see:

   | You want to see | Add |
   | --- | --- |
   | Where an object is | **Rerun Transform Publisher**. For a robot, add it to the topmost object and tick **Include Children**. |
   | Its shape as a box | **Rerun Box Publisher** |
   | What a camera sees | **Rerun Camera Image Publisher** and **Rerun Pinhole Camera Publisher**, both on the camera |
   | Points or distances of a sensor | **Rerun Point Cloud Publisher** or **Rerun Laser Scan Publisher**, and a script that provides the data |
   | A number over time | **Rerun Scalar Publisher** |
   | Frame rate and memory | **Rerun System Info Publisher**, on `Rerun` |

3. Press Play.

A publisher finds the `RerunManager` of the scene by itself. [Publisher components](02_Publisher_Components.md) explains their settings.

## From a Script

```csharp
using Unity.RerunSDK.Unity;
using UnityEngine;

public class MinimalRecorder : MonoBehaviour
{
    [SerializeField] private RerunManager _rerun;

    private void Update()
    {
        if (!_rerun.IsRecording) return;
        _rerun.LogTransform("world/cube", transform);
        _rerun.LogScalar("metrics/speed", 1.5);
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (_rerun.IsRecording) _rerun.LogText("logs/collisions", $"Hit {collision.collider.name}");
    }
}
```

`RerunManager` starts and stops the recording itself. Untick **Record On Start** to call `StartRecording()` and `StopRecording()` from your script. For fields that change often, [RerunLog](06_RerunLog_Source_Generator.md) writes this code for you.
