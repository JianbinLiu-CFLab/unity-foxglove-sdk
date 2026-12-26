# Troubleshooting

## Purpose

Use this page when something does not work. Look first at the top of the `RerunManager` Inspector: it names problems of the recording, the live connection and the replay, and says what to do.

## Compilation Stops Because The Foxglove SDK Is Installed

The Console shows:

```text
Unity2Foxglove SDK (dev.unity2foxglove.sdk) and Unity2Rerun SDK (dev.unity2foxglove.rerun) cannot be installed in the same project. Remove one of them in Window > Package Manager.
```

Keep the one you need and remove the other. If Unity asks to enter Safe Mode, exit Safe Mode first, or delete the package line from `Packages/manifest.json`. To use both, create one Unity project for each. [Choosing a package](14_Choosing_a_Package.md) compares them and explains the reason.

The ROS 2 packages `dev.unity2foxglove.ros2bridge` and `dev.unity2foxglove.ros2forunity` need the Foxglove SDK. Remove them too when you keep the Rerun package.

## Moving From dev.unity2rerun.sdk

This package replaces `dev.unity2rerun.sdk` 0.4.0. Scenes and prefabs keep working, because script references, assembly names and namespaces are unchanged. Scripts keep working too, except for the attributes in step 4.

1. Close the open scene without saving, or commit your project first.
2. Remove `dev.unity2rerun.sdk` in Package Manager. If the project contains the Foxglove SDK, remove that as well. The Console shows errors until the next step is done.
3. Install `dev.unity2foxglove.rerun` as described in [Installation](01_Installation_and_Quick_Start.md#install-the-package).
4. If your scripts use `[RerunLog]`, `[RerunScalar]` or `[RerunTransform]`, [replace them with `[Terun]`](06_Terun_Attribute.md#from-rerunlog-to-terun).
5. Delete the old samples in `Assets/Samples`, and import them again if you use them.
6. Open a scene with a `RerunManager` and look at its Inspector.

What is different afterwards:

- Every recording gets its start time in the file name. A fixed file name in the old `Output Path` becomes the start of the name.
- The path of a pinhole camera is the path of the camera object. Set `Entity Path` to `world/camera` to keep the old one.
- Objects with spaces, punctuation or non-English letters in their name have readable paths. `Demo Points` was `Demo32Points`.
- Disabling `RerunManager` stops the recording.

The [changelog](../../CHANGELOG.md) has the complete list.

## Inspector Preflight Warning Appears

The custom Inspector checks common setup issues before Play Mode. Warnings are advisory unless the field value is clearly invalid.

Common fixes:

1. Use the reset button if Recording Directory is inside `Packages/dev.unity2foxglove.rerun`.
2. Add one `RerunManager`, or assign a specific Manager when the scene has more than one.
3. Use `rerun+http://127.0.0.1:9876/proxy` for loopback or `rerun+https://host:port/proxy` for non-loopback live endpoints (plaintext remote endpoints are rejected unless Allow Insecure Remote Endpoint is enabled).
4. If Live Expected Server Cert Sha256 is set, use a `rerun+https://` endpoint and a 64-character hex SHA-256 fingerprint.
5. Clear Viewer Executable Path if it points to a missing file.
6. Use Reset Live Defaults if timeouts, queue counts, or byte budgets are invalid.
7. Keep Run In Background enabled for live Viewer or sidecar workflows.

Preflight does not start recording, publish data, or change fields unless you click a repair button.

## `.rrd` File Missing Or Empty

Check:

1. `RerunManager` is enabled and recording.
2. Output Mode is `FileOnly` or `FileAndLive`.
3. Recording Directory is a folder you can write to. When it is not, the Console names the reason.
4. At least one manager API call or publisher emitted data.
5. Play Mode stopped cleanly so the file could close.

Then try the [sample scene](01_Installation_and_Quick_Start.md#record-and-replay-the-sample-scene). If it records, compare its `Rerun` object with yours.

## A Recording Ends Too Early

- If Unity crashed or was closed by force, up to 0.2 seconds of poses, numbers and log messages are missing at the end, and the file has no index. Viewer and replay can still open it.
- If **Dropped** in **Diagnostics** is not zero, more data was logged than the disk could write. Lower the publish rates or the image size.

## Images, Points Or Hierarchies Come Less Often Than Requested

**Actual Rate** in the Inspector of the publisher shows the real rate, and **Skipped** counts what was left out. At most three images, clouds or hierarchies of one component are encoded at the same time. When the computer is too slow, the next one is left out, so that Unity stays responsive. Use a smaller image, JPEG instead of PNG, **Voxel Size Meters** or **Max Points** for clouds, or a lower rate.

## Replay Does Not Start Or Objects Do Not Move

1. The Console says that a recording is running: tick **Enable Replay** before you press Play, or click **Stop Recording** first.
2. The top of the Inspector shows an error: click **Check File**. It names damaged, cut and unsuitable files.
3. **Check File** lists poses without an object: open the scene that was recorded, or assign the objects in **Replay Targets**.
4. An object moves back at once: another script moves it in `LateUpdate`. Turn that script off during the replay.
5. Objects are at the wrong place: look at the same time in Rerun Viewer. If they are wrong there too, the publishers of the recording did not fit together. See [Rerun Transform Publisher](02_Publisher_Components.md#reruntransformpublisher).

[Replay a recording in Unity](13_Replay.md) explains how objects are found.

## Rerun Viewer Cannot Connect

Check:

1. Output Mode is `LiveOnly` or `FileAndLive`.
2. Rerun Viewer is running, or Auto Launch Viewer is enabled.
3. The live endpoint matches the Viewer proxy endpoint.
4. Cysharp `YetAnotherHttpHandler` and its native dependency package are installed.
5. The port of Live Endpoint is not used by another program. With Auto Launch Viewer the Console names the port.

If live setup is not needed, use `FileOnly` and open the `.rrd` after recording.

## Live Connection Works But No Data Appears

Check:

1. Publishers are enabled and have a positive Publish Rate Hz, or `0` for every frame.
2. A `RerunManager` is present and recording.
3. Entity paths are valid and visible in the Viewer.
4. The Viewer is not showing an old saved layout that filters the current entities.
5. File output contains the expected streams when opened from the saved `.rrd`.

Use `FileAndLive` while diagnosing so the file remains a source of truth.

## RRD Verify Fails

Check:

1. Recording stopped cleanly before verification.
2. The command points to the final `.rrd`, not a file still being written.
3. The file was generated by the current SDK revision.

Run:

```powershell
rerun rrd verify Recordings/example.rrd
rerun rrd stats Recordings/example.rrd
```

## How To Verify LZ4 Is Active

File compression is recorded in Rerun ArrowMsg metadata. Do not rely only on file size. Run the comparison test in [RRD compression](08_RRD_Compression.md#validation), which reads that metadata from both kinds of file.

Live gRPC payloads remain uncompressed even when file recording compression is LZ4.

## LZ4 File Is Not Smaller Than None

Small recordings, already-compressed images, and metadata-heavy files may not shrink much. LZ4 is active only when the ArrowMsg compression metadata says it is active. Compare stored payload bytes and declared uncompressed bytes rather than only the final file size.

## Camera Image Is Blank Or Missing

Check:

1. `RerunCameraImagePublisher` has an active Camera, or `Camera.main` exists.
2. Width and Height are greater than zero.
3. Format is JPEG or PNG.
4. Max Encoded Bytes is not lower than the encoded frame size.
5. The Unity Game view camera renders visible content.

Oversized dropped frames are logged to `logs/rerun/image`.

If the Inspector warns about image dimensions, JPEG quality, or Max Encoded Bytes, fix those first before diagnosing Viewer layout.

## Pinhole And Image Alignment Looks Wrong

Check:

1. `RerunCameraImagePublisher` and `RerunPinholeCameraPublisher` use the same entity path.
2. Width and Height match the captured image resolution.
3. Publish Camera Pose is enabled when you expect a moving camera.
4. ViewCoordinates are written by `RerunManager`.

Changed camera settings are recorded at the next publish tick. Use `RepublishPinhole` to publish them immediately.

## Point Cloud Or Laser Scan Is Missing

Check:

1. Point cloud sources are assigned, or Use Children When Sources Empty is enabled and child transforms exist.
2. Laser scan range limits allow the generated or external ranges.
3. Publish Points and/or Publish Line Strip are enabled.
4. Entity paths match what you are viewing in Rerun.

The laser scan outline is emitted at the scan entity path with `_outline` appended.

If the Inspector warns that both scan outputs are disabled, enable Publish Points or Publish Line Strip. If it warns about every-frame publishing, lower Publish Rate Hz before using larger point clouds or scans.

## Data From `[Terun]` Is Missing

Check:

1. The script is not part of an assembly definition (`.asmdef`).
2. The scene has an active `RerunManager`.
3. The component with `[Terun]` is active in Play Mode.
4. The recording lasts longer than one second. `RerunManager` looks for new scripts once per second.

The Terun Attribute sample records `logs/terun`, `metrics/terun_fps` and `world/terun_cube`. [Terun attribute](06_Terun_Attribute.md#compiler-errors) explains the compiler errors.

## Sidecar Control URL Does Not Open

Check:

1. `RerunInteractiveControlBridge` is enabled.
2. Start On Enable is enabled, or `StartServer()` was called.
3. Preferred Port is free, or read the runtime Control URL field for the fallback port.
4. Unity keeps updating while the browser has focus; keep Run In Background enabled.

The sidecar is local loopback only. It is intended for sample control, not remote production control.

## IL2CPP Build Or Player Runtime Issue

Check:

1. The Unity target platform module is installed.
2. A file recording works before you diagnose live output.
3. The live transport is installed in the project when live output is used.
4. The scene with `RerunManager` is in the scene list of the build.

Use the IL2CPP build guide for the complete build workflow.
