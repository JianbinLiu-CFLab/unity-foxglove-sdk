# Unity2Foxglove Remote Gateway - Win64

Optional Windows x64 package for publishing Unity2Foxglove topics to
Foxglove Cloud through the official Foxglove Remote Access Gateway C ABI.

The gateway is disabled by default. On Windows x64 Editor and WindowsStandalone64 it can mirror local channel registrations and publications to Foxglove Cloud for outbound-only visualization. ClientPublish, Services, Parameters, Assets and ConnectionGraph are outside the gateway's scope.

## Status

This package is a preview, kept as a base for future extension. No other Unity2Foxglove package depends on it. Local WebSocket connections, MCAP recording and ROS 2 work without it.

- **Paid service:** Foxglove Remote Access requires a Pro or Enterprise plan. The Free and Academic plans do not include it ([Foxglove pricing](https://docs.foxglove.dev/docs/pricing), checked December 2026). The connection always goes through Foxglove Cloud.
- **Tested:** the native library builds from the pinned commit, and local tests cover its options layout, start and stop, and message logging.
- **Not tested:** the package has never been validated against Foxglove Cloud. If you have a paid plan, run the acceptance steps below before you rely on it.

## Install and configure

1. Install the [core SDK](../dev.terun.foxglove/README.md) first. The gateway's [package manifest](package.json) declares it as the only direct UPM dependency.
2. In Unity Package Manager, install this package from disk by selecting `Packages/backends/dev.terun.foxglove.gateway.win64/package.json` in the checkout used for the native build. This step also applies to the repository demo, whose default manifest omits the gateway.
3. Add `FoxgloveRemoteGatewayController` to the scene GameObject that has `FoxgloveManager`, or assign that manager in the controller's Inspector. Leave **Enable Remote Gateway** off, save the scene and close the project before launching it with the acceptance helper.

The controller reads `FOXGLOVE_DEVICE_TOKEN` first. The Editor can also read the `Unity2Foxglove.RemoteGateway.DeviceToken` key from `EditorUserSettings`. The acceptance helper requires the environment variable in the shell that launches Unity. Keep production tokens out of scenes and logs.

## What changes in the cloud

The gateway uses the Foxglove SDK defaults, so Foxglove Cloud can show less detail than the local connection:

- Point clouds are compressed with Draco, which is lossy. Positions and `float32` fields are quantized to 12 bits, points can be reordered, and points with non-finite values are removed. Common per-point time, range, angle and index fields are not sent.
- Images are sent as video.
- Any other message over 100 KiB is dropped, and Foxglove shows a warning. For point clouds, the limit applies after compression. Large meshes and scene updates can hit it.

The local WebSocket connection and MCAP recordings keep the original data.

## Native build

For a fresh build, prepare a clean Foxglove SDK checkout in `third-party/foxglove-sdk-remotegateway/` at the `sourceCommit` in the [native artifact manifest](Runtime/Plugins/Windows/x86_64/foxglove-gateway-native-artifact.json). It is separate from `third-party/foxglove-sdk/`, which follows the bundled schemas and can be at a newer commit.

```powershell
git clone https://github.com/foxglove/foxglove-sdk.git third-party/foxglove-sdk-remotegateway
git -C third-party/foxglove-sdk-remotegateway checkout --detach <sourceCommit>
```

The [native build helper](../../../Scripts/remotegateway/build_foxglove_c_win64.py) checks that revision and builds its `c/` crate with Cargo for `x86_64-pc-windows-msvc` and the `remote-access` feature.

The script builds outside `Packages/` first, records artifact metadata, and only
copies approved plugin files into `Runtime/Plugins/Windows/x86_64/` when
explicitly requested. The tracked manifest stays unchanged during that copy and
remains the skip-build trust anchor; use `--update-package-manifest` only when a
reviewed artifact replacement is intended, then commit the resulting manifest.

## Real Foxglove Cloud acceptance

The checkout includes the artifact manifest. The helper builds, copies and verifies `foxglove.dll` before launching Unity. Run it from the repository root in the PowerShell session where you set `FOXGLOVE_DEVICE_TOKEN`.

```powershell
python Scripts/remotegateway/run_cloud_acceptance.py
```

The helper opens the repository's `Unity2Foxglove/` demo by default. Use `--project-path` for another project and `--unity-exe` for a specific Editor. It prints the path to the run checklist. Use `--skip-native-build` only with a DLL matching the artifact manifest committed at `HEAD`.

Manual validation steps:

1. Wait for Unity to finish compiling and open the scene containing the manager and controller.
2. Enter Play Mode.
3. Confirm the local `FoxgloveManager` is running and the local WebSocket path
   still works.
4. Enable `Enable Remote Gateway` on `FoxgloveRemoteGatewayController`.
5. Expect Unity Console to log:
   `[Foxglove] Remote gateway started. Publishing to Foxglove Cloud.`
6. In Foxglove Cloud, confirm the device is online, outbound topics appear, and
   visualization data is live.
7. Toggle `Enable Remote Gateway` off and on multiple times.
8. Exit and re-enter Play Mode, then repeat one enable/disable cycle.

Pass criteria:

- With the default-off checkbox cleared, confirm that the gateway stays disconnected while local publishing continues.
- Failure closed: missing token, invalid token, or missing native DLL produces a
  warning/failure state without breaking the local WebSocket link.
- Cloud outbound path: existing visualization topics mirror to Cloud after the
  success log.
- Lifecycle: repeated toggles and Play Mode shutdown do not hang Unity and do
  not leave native gateway threads running.

Do not commit generated `foxglove.dll`, `foxglove.dll.lib`, or `foxglove.pdb`.
