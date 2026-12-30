# Interactive 3D Control Sample

## Purpose

This sample is the broadest Unity2Rerun manual acceptance scene. It combines Unity Game view interaction, Rerun 3D visualization, camera image publishing, pinhole metadata, optional point-cloud and laser-scan publishers, metrics, text logs, and a local loopback sidecar control page.

## Setup

1. Create a cube and add `RerunInteractiveCubeController`.
2. Add `RerunManager` to the scene and choose `FileOnly` or `FileAndLive`.
3. Add `RerunInteractive3DPublisher` to the cube or a nearby driver object.
4. Add `RerunInteractiveControlBridge` to the cube or a nearby driver object if sidecar control is needed.
5. Add `RerunCameraImagePublisher` to a camera-facing object or the camera itself.
6. Add `RerunPinholeCameraPublisher` to the same camera when the Viewer should draw the images into the camera frustum. Both publishers use the path of the camera by default. If you set an entity path on one of them, set the same path on the other one.
7. Optionally add `RerunPointCloudPublisher` or `RerunLaserScanPublisher` for point-cloud or planar scan visualization.

Keep `Run In Background` enabled on `RerunManager` when using the sidecar page. Sidecar commands are received on a loopback HTTP thread and applied from Unity `Update`.

## Controls

- Left mouse drag: rotate the cube in the Game view.
- Right mouse drag: pan the cube in the camera plane.
- Mouse wheel: zoom or scale the cube.
- `R`: reset the Unity-side pose.

## Expected Output

Expected Rerun streams:

- `world/cube` for Transform3D and Boxes3D
- `world/cube_trajectory`
- `world/Main Camera`, or the path of your camera, with the image and, if `RerunPinholeCameraPublisher` is added, the frustum
- `metrics/interactive/fps`
- `metrics/interactive/trajectory_points`
- `metrics/interactive/command_count`
- `logs/rerun/control`
- `logs/rerun/image`

Optional streams:

- `world/points` if `RerunPoints3DPublisher` is added
- `world/laser_scan`
- `world/laser_scan_outline`

## Sidecar Control

The bridge is disabled by default (`_startOnEnable = false`) and restricted to the Unity Editor by default (`_allowInStandalonePlayer = false`). When started, it binds only to `127.0.0.1` on preferred port `18765` (falling back to a free loopback port if busy) and generates a fresh 256-bit per-session capability token.

To open the panel during Play Mode:

1. Select the GameObject with `RerunInteractiveControlBridge`.
2. In the Inspector (or component context menu), click **Start Control Server** (unless you explicitly enabled `_startOnEnable`).
3. Click **Open Authorized Control Panel** (or **Copy Authorized URL**).

The sidecar enforces:

- loopback-only bind (`127.0.0.1`)
- per-start 256-bit capability token (`AuthorizedControlUrl` for `GET /`, and `X-Rerun-Control-Token` or `Authorization: Bearer` for `/state` and `/command`)
- loopback `Host` and same-origin `Origin` checks
- `Content-Type: application/json` for `POST /command`, plus request size, timeout, and concurrency limits
- session token kept out of Console output and `logs/rerun/control` RRD recordings

The sidecar exposes action buttons, writable `cube.color` and `cube.scale` state, pose state, current color, command count, last command, and the base control URL.

## Manual Acceptance

- Move the cube in the Unity Game view and confirm `world/cube` and `world/cube_trajectory` update.
- Confirm that the path of the camera displays the image when the camera publisher is enabled.
- Confirm that the camera frustum appears in the 3D view and contains the image when `RerunPinholeCameraPublisher` is added.
- Confirm metrics update while Play Mode runs.
- Open the sidecar URL, apply a color or scale command, and confirm `logs/rerun/control` and `metrics/interactive/command_count` update.
- Stop Play Mode and verify the generated `.rrd` file.

## Troubleshooting Notes

- If old metrics appear in the Viewer, reset the Viewer layout or open a fresh layout.
- If sidecar commands do not apply while the browser has focus, enable Run In Background.
- If the camera image is missing, confirm an active camera exists and Max Encoded Bytes is not too low.
- If point or scan streams are missing, confirm the optional publishers are present and enabled.
