# Validation and Acceptance

## Purpose

Use this page before publishing a release, merging documentation changes, or closing a manual Unity acceptance pass.

## Automated Checks

Run from the repository root:

```powershell
python -B Scripts/package/validate_rerun_package.py
python -B Scripts/package/validate_rerun_package.py --generator check
dotnet test Packages/dev.unity2foxglove.rerun/Tests/Runtime/Unity.RerunSDK.Core.Tests/Unity.RerunSDK.Core.Tests.csproj
python -B Scripts/release/run_rerun_integration_validation.py --modes rerun-only --il2cpp all --output build/rerun-integration
git diff --check
```

The second command builds the `[RerunLog]` source generator and compares it with the DLL that Unity loads. If you changed the generator, run it with `--generator update` and commit the new DLL.

The integration command needs Unity 6000.3.14f1 with Windows IL2CPP support, and the Rerun CLI. It creates a new Unity project that contains only this package, runs the EditMode tests, builds a Player and verifies the file that the Player recorded. Then it adds the Foxglove SDK, checks that Unity reports only the package conflict, removes the SDK and checks that the project compiles again.

Expected pass signals:

- package validation reports `PASS` for every check;
- runtime tests pass with zero failures;
- `build/rerun-integration/summary.json` reports `PASS` for every step;
- `git diff --check` prints no whitespace errors.

## Manual Unity Acceptance

### Project Open

1. Run `python -B Scripts/release/run_rerun_integration_validation.py --create-project build/rerun-dev` and open `build/rerun-dev` in Unity.
2. Wait for import and compilation to finish.
3. Confirm the Console has no compile errors, missing script warnings, missing type warnings, or namespace resolution errors.

### Inspector Preflight

1. Select a default `RerunManager` and confirm Preflight is a single line without problems.
2. Set Recording Directory to a folder under `Packages/dev.unity2foxglove.rerun` and confirm the warning about the package folder appears.
3. Click the reset button and confirm Recording Directory is empty and Recording Prefix is `unity_recording`.
4. Set Output Mode to `FileAndLive`, enter an invalid Live Endpoint or a non-loopback plaintext `rerun+http://` endpoint, and confirm an endpoint warning appears.
5. Enter an invalid TLS certificate pin or a pin on a `rerun+http://` endpoint and confirm a certificate-pin warning appears.
6. Set Viewer Executable Path to a missing file and confirm the clear button removes it.
7. Set live numeric/byte/timeout limits to invalid values and confirm Reset Live Defaults restores all defaults.
8. Add a publisher with no manager in the scene and confirm a missing-manager warning appears.
9. Add exactly one `RerunManager` and confirm the publisher offers Assign Found Manager.
10. Add a second `RerunManager`, clear the publisher Manager field, and confirm the Inspector asks for explicit assignment instead of guessing.
11. Set a heavy publisher such as Camera Image, Point Cloud, or Laser Scan to Publish Rate Hz `0` and confirm the every-frame warning appears.
12. During Play Mode, confirm the Diagnostics section of `RerunManager` shows `Queued Bytes` and `Write Timeouts`, and `RerunInteractiveControlBridge` exposes explicit Start/Open/Copy actions without logging the session token.

Expected result: Preflight warnings are specific, repair buttons only change fields when clicked, and Unity Undo can revert the repair.

### Manager Inspector With The Mouse Only

1. Add `RerunManager` to an empty scene and confirm Status Summary shows RRD Recording `Off` and Live `Off`.
2. With Output Mode `File Only`, confirm Open Rerun Viewer is disabled and the reason is shown.
3. Set Output Mode to `File And Live`, click Open Rerun Viewer and confirm one Viewer opens while Unity stays responsive.
4. Enter Play Mode and confirm RRD Recording `Recording`, Live `Connected` and data in the same Viewer.
5. Click Stop, then Start, and confirm a second file and still one Viewer.
6. Click Open Folder and confirm the last recording is selected.
7. Leave Play Mode, set Viewer Executable Path to a missing file, click Open Rerun Viewer and confirm the reason is shown.

### Basic RRD File Smoke

1. Import or set up the Basic Rrd Recording sample.
2. Run Play Mode for a few seconds.
3. Stop Play Mode and open the Console output path.
4. Verify the file with `rerun rrd verify`.

Expected streams:

- `logs/unity`
- `metrics/fps`
- `world/cube`

### Publisher Components Smoke

1. Create a `Rerun` GameObject with `RerunManager`.
2. Create a visible cube named `SampleCube`.
3. Add `RerunPublisherSampleDriver` and assign `SampleCube`.
4. Run Play Mode and open the generated `.rrd`.

Expected streams:

- `logs/unity`
- `metrics/fps`
- `world/cube`

### Live Viewer Smoke

Run this only when Cysharp `YetAnotherHttpHandler` is installed.

1. Set `RerunManager` Output Mode to `FileAndLive`.
2. Enable Auto Launch Viewer or start Rerun Viewer manually.
3. Run Play Mode.
4. Confirm live TextLog, Scalar, and Transform3D updates appear in the Viewer.
5. Stop Play Mode and verify the generated `.rrd`.

Expected result: live output may reconnect or fail without breaking file output.

### Generated RerunLog Smoke

1. Add `RerunManager`.
2. Add `RerunGeneratedLogSample` to a visible cube.
3. Run Play Mode long enough for at least one publish tick.
4. Open the generated `.rrd`.

Expected streams:

- `logs/generated`
- `metrics/generated_fps`
- `world/generated_cube`

### Interactive 3D Control Smoke

1. Set up the Interactive 3D Control sample.
2. Run Play Mode.
3. Move the cube in the Game view.
4. Open the sidecar Control URL if `RerunInteractiveControlBridge` is enabled.
5. Stop Play Mode and open the generated `.rrd`.

Expected streams:

- `world/cube`
- `world/cube_trajectory`
- `camera/main`
- `metrics/interactive/fps`
- `metrics/interactive/trajectory_points`
- `metrics/interactive/command_count`
- `logs/rerun/control`
- `logs/rerun/image`

Optional streams:

- `world/points`
- `world/Main Camera`, or the path of the camera you use
- `world/laser_scan`
- `world/laser_scan_outline`

## Public Documentation Hygiene

The `docs check` workflow scans these pages for local machine paths, placeholders, broken links and Obsidian embeds. Run it by opening a pull request, or copy its two steps from `.github/workflows/docs-check.yml`.
