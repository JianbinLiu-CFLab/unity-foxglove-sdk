# Inspector Reference

## Purpose

Use this page when you need field-by-field guidance for Unity2Rerun components in the Unity Inspector.

## Inspector Preflight

Custom Inspectors include a **Preflight** section with edit-time diagnostics. Preflight warnings do not publish data or start recording; they only inspect serialized settings and scene setup.

Safe repair buttons are explicit and Undo-friendly:

- reset the recording folder and file name to `Recordings` and `unity_recording`;
- clear an invalid Viewer executable path;
- reset live timeout and queue settings to defaults;
- enable Run In Background for live workflows;
- assign the found `RerunManager` when exactly one manager exists in the scene.

Preflight never chooses between multiple managers. If a scene has more than one `RerunManager`, assign the publisher's Manager field explicitly.

## RerunManager

The Inspector starts with the state of the recording. The settings follow in sections that open and close with a click. Settings of an output that `Output Mode` does not use are hidden.

### Status Summary

| Item | Meaning |
| --- | --- |
| RRD Recording | State of the `.rrd` file: `Off`, `Recording`, `Stopped` or `Failed`. It is `Off` when `Output Mode` is `LiveOnly`. |
| Live | `Off`, or the state of the connection, for example `Launching Viewer` or `Connected`. |
| Replay | `Opening`, `Paused`, `Playing` or `Failed`. Shown only while there is a replay. |
| File | The current or last `.rrd` file. Point at it to see the full path. |
| Error box | What went wrong and what to do about it. Shown only when there is a problem. |
| Open Rerun Viewer | Opens the Viewer on this computer, or finds the one that is already open. It also works with Auto Launch Viewer off. When it is disabled, the reason is shown below the buttons. |
| Open Folder | Shows the last recording in the file manager, or opens the recording folder. Disabled while the folder does not exist. |
| Start Recording / Stop Recording | Starts or stops recording. Play Mode only. |
| Start Replay | Opens Replay File Path. Play Mode only, and not during a recording. |
| Time, Play / Pause, Stop Replay | Replace the buttons above during a replay. |

### Output & Security

| Field | Meaning | Notes |
| --- | --- | --- |
| Application Id | Application name shown in Rerun Viewer. | Defaults to `unity_app`. |
| Output Mode | Selects file output, live output, or both. | `FileOnly` is the dependency-light default. |
| Record On Start | Starts recording automatically when the component starts. | Disable if code or UI should call `StartRecording()`. Disabling the component stops recording; enabling it again starts a new file. |
| Live Endpoint | Rerun gRPC endpoint. | Default is `rerun+http://127.0.0.1:9876/proxy`. Non-loopback endpoints require `rerun+https://` by default. |
| Reconnect | Keeps trying after a failed or lost connection. | When off, the first failure ends live output for this recording. |
| Auto Launch Viewer | Opens one Rerun Viewer on this computer and uses it for every recording. | The Viewer stays open after recording stops. |
| Viewer Executable Path | Full path to the `rerun` executable. | Leave empty to auto-detect from PATH. |
| Allow Attach To Existing Viewer | First looks for a Viewer that you started yourself at Live Endpoint. | Disabled by default. |
| Allow Insecure Remote Endpoint | Permits plaintext `rerun+http://` for non-loopback hosts. | Disabled by default; prefer `rerun+https://`. |
| Live Expected Server Cert Sha256 | Optional 64-character hex SHA-256 certificate pin for `rerun+https://` peers. | Applies only to TLS endpoints. Bearer tokens remain runtime-only via `SetLiveAuthToken(...)` or `UNITY2RERUN_LIVE_AUTH_TOKEN` and are never serialized. |

**Connection Limits**, inside this section:

| Field | Meaning | Notes |
| --- | --- | --- |
| Connect Timeout Ms | Live connection timeout. | Increase on slow machines. |
| Reconnect Delay Ms | Delay between live reconnect attempts. | Used after live transport failures. |
| Live Write Timeout Ms | Per-message live gRPC write deadline before cancelling and reconnecting. | Defaults to `3000` ms. |
| Max Live Queue Messages | Live queue message count limit before dropping. | File output is not dropped by this queue. |
| Max Live Queue Bytes | Maximum retained live queue payload bytes before dropping. | Defaults to `16 MiB`. |
| Max Live Single Message Bytes | Maximum single live message byte size before dropping. | Defaults to `4 MiB`; must not exceed `Max Live Queue Bytes`. |

### Publish Data

| Field | Meaning | Notes |
| --- | --- | --- |
| Default Publish Rate Hz | Rate for publishers whose Publish Rate Source is Use Manager Default, and for `[Terun]` values without `Hz`. | `0` or negative means every frame. |
| Run In Background | Keeps Unity updating while another app has focus. | Recommended when using Rerun Viewer or the sidecar panel. |
| Write View Coordinates | Writes the world coordinate convention at recording start. | Keep enabled unless you intentionally manage coordinates yourself. |

### RRD Record & Replay

| Field | Meaning | Notes |
| --- | --- | --- |
| Recording Prefix | Start of the file name. | The UTC start time is added, for example `unity_recording_20261225_143000_1234567Z.rrd`. If that file already exists, a number is added. |
| Recording Directory | Folder for `.rrd` files. | Empty means `Recordings` in the Unity project. Relative folders start at the project; `{PERSISTENT}` and `{TIMESTAMP}` are replaced. |
| Recording Compression | Compression for file recording. | Applies to `.rrd` Arrow payloads only; live gRPC remains uncompressed. |

**Replay**, inside this section. See [Replay a recording in Unity](13_Replay.md).

| Field | Meaning | Notes |
| --- | --- | --- |
| Enable Replay | Replays a recording when the component starts. | Nothing is recorded or sent then, also with Record On Start. |
| Replay File Path | The `.rrd` file. | Relative paths start at the Unity project; `{PERSISTENT}` is replaced. **Use Latest** selects the newest file of the recording folder. |
| Replay Auto Play | Plays as soon as the file is open. | When off, the replay waits at the start. |
| Replay Speed | `1` is the recorded speed. | Can be changed during a replay. |
| Replay Loop | Starts again at the end. | Can be changed during a replay. |
| Replay Targets | Objects for entity paths. | Only needed for paths that no publisher and no object name gives. |

**Check File** opens the recording in the background and shows its length, poses without an object in the open scenes, and missing or damaged parts.

### Control

In Play Mode: the address and command count of the control page, and **Open Authorized Control Panel** while it is running.

### Diagnostics

In Play Mode: queued, written and dropped messages of the `.rrd` file; queued, sent and dropped messages, reconnects and write timeouts of the live connection; and the last error of each output.

Edit Mode Preflight checks include blank Application Id, a recording folder inside the package, a recording prefix that cannot be a file name, invalid live endpoint, non-loopback plaintext `rerun+http://` rejection risk, invalid TLS certificate SHA-256 pin format or non-HTTPS pin mismatch, invalid Viewer executable path, invalid live numeric/byte/timeout settings, a missing replay file, and Run In Background being disabled for live or sidecar workflows.

## Shared Publisher Fields

The Inspector of every publisher has the same order: the settings of the component, **Publish Rate**, **Entity** and **Preflight**. All `RerunPublisherBase` publishers share these fields:

| Field | Meaning | Notes |
| --- | --- | --- |
| Manager | Target `RerunManager`. | Leave empty to auto-detect one in the scene. |
| Entity Path | Rerun entity path. | Leave empty to derive from the GameObject hierarchy where supported. |
| Publish Rate Source | Follows the Manager's Default Publish Rate Hz, or uses the rate of this component. | Components added in the Editor follow the Manager. Components a script adds at runtime use their own rate. In a script, set `PublishRateSource` to `UseManagerDefault` to follow the Manager. |
| Publish Rate Hz | Publish cadence. | `0` or negative means every frame. Setting it from code selects Override Local. |
| Publish On Enable | Starts publishing when enabled. | Disable for manual `PublishOnce()` workflows. |
| Warn If Manager Missing | Logs a warning if no manager is found. | Useful while setting up scenes. |

In Play Mode, **Actual Rate** shows how often the component really publishes. **Skipped** appears when images, point clouds or hierarchies were left out because earlier data was still being encoded.

Publisher Preflight shows manager resolution, entity path preview, publish cadence, and component-specific setup warnings. `0` or negative Publish Rate Hz means every frame; camera image, point cloud, and laser scan publishers warn when configured this way because they can be heavier than text, scalar, or transform publishers.

## Publisher-Specific Fields

| Component | Fields | Notes |
| --- | --- | --- |
| Rerun Text Log Publisher | Message, Level, Repeat, Append Frame Count | Publishes TextLog entries. If Repeat is false, it publishes once then stops. |
| Rerun Scalar Publisher | Source, Constant Value, Target | Source includes FPS, delta times, frame count, transform position/rotation axes, and constant values. Target appears for transform-based sources. |
| Rerun Transform Publisher | Target, Use Local Transform, Include Children | Publishes the target transform, or this GameObject's transform when empty. Preflight warns when two publishers write one object, when a local pose has no published parent, and when objects share an entity path. |
| Rerun Box Publisher | Target, Size, Color | Publishes the object as a box together with its pose. |
| Rerun System Info Publisher | None | Publishes frame rate and memory below `system`, at most five times per second. |
| Rerun Camera Image Publisher | Camera, Width, Height, Format, JPEG Quality, Max Encoded Bytes | Captures a camera to JPEG or PNG and encodes in the background. Oversized frames can be dropped and logged. |
| Rerun Pinhole Camera Publisher | Camera, Width, Height, Image Plane Distance, Frustum Color, Line Width, Publish Camera Pose | Publishes the camera settings at every publish tick, so a changed focal length is recorded, and optionally the camera pose on the same entity path. |
| Rerun Points3D Publisher | Point Count, Cloud Radius, Point Radius, Color, Animate | Generates a synthetic point cloud around the component transform to test the 3D view. |
| Rerun Point Cloud Publisher | Sources, Use Children When Sources Empty, Default Color, Default Radius, Voxel Size Meters, Max Points | Publishes transform-derived points, or points from code through `PublishPoints(...)` and `SetFrame(...)`. |
| Rerun Laser Scan Publisher | Beam Count, Angle Min/Max, Range Min/Max, Publish Points, Publish Line Strip, Animate Synthetic Ranges, Point Color, Line Color, Point Radius | Publishes scan points and an optional outline line strip. External ranges can be provided from code. |
| Rerun Interactive Control Bridge | Manager, Target, Preferred Port, Start On Enable, Allow In Standalone Player, Control URL | Disabled by default and Editor-only unless opted in. Play Mode Inspector exposes **Start/Stop Control Server**, **Open Authorized Control Panel**, and **Copy Authorized URL** without logging session tokens. |

## Defaults To Keep

- Keep `Run In Background` enabled when using live Viewer or sidecar control.
- Keep `FileOnly` for dependency-light file smoke tests.
- Use `FileAndLive` when you want live Viewer updates while retaining a reliable `.rrd` artifact.
- Leave the entity paths of camera image and pinhole empty, or set both to the same path, so the Viewer draws the image into the frustum. Preflight warns when their resolutions differ.
