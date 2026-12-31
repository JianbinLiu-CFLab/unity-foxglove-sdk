# Scripts

Project-level helper scripts. Scripts under this directory are Python entry points so they can run on Windows, Ubuntu/Linux, and macOS without requiring PowerShell. All paths are resolved relative to each script location or the workspace root; no hardcoded absolute paths are required.

PowerShell boundary:

- Do not add new project-owned `.ps1` files under `Scripts/`.
- Use Python for durable project automation and manual acceptance helpers.
- PowerShell snippets may be used for one-off local debugging, but they are not repo assets or canonical workflows.
- Python orchestrators may call upstream/vendor PowerShell scripts only when the upstream toolchain requires them.

Directory layout:

```text
Scripts/
  validation/   Repository-wide validation and regression gates
    conformance/          Claim, adjudication, and managed conformance validation
    source_decomposition/ Shared source-layout helpers and decomposition regression tests
  smoke/        Runnable smoke probes, protocol clients, and live-tool helpers
    assets/     Asset fetch probes
    mcap/       MCAP generation and inspection probes
    replay/     Remote data loader and replay/cursor probes
    ros2/       ROS2, RViz2, and R2FU live probes
    websocket/  Foxglove WebSocket protocol probes
  architecture/ Static architecture checks
  mcap/         MCAP analysis, conformance, and inspection tooling
  native/       Native helper source and contracts
  package/      Unity package structure and public-content validation
  ros2forunity/ ROS2 For Unity artifact/package tooling by platform and distro
  unity_build/  Unity Player build entry points
  performance/  Benchmark and performance baselines
  release/      Version bump and release orchestration
  samples/      Sample-content synchronization
  schema/       Generated runtime schema catalog helpers
```

## Package Version Bump

Entry script:

```text
Scripts/release/bump_version.py
```

Purpose:

- Synchronize the Unity package version across `package.json`, runtime metadata validation, README badges, package README notes, changelog, and release-note stubs.
- Support a dry run before editing files.
- Release the Rerun package, which has its own versions and tags, with `--package rerun`. This changes its `package.json`, the version in `Scripts/package/validate_rerun_package.py`, and its changelog.
- Change nothing when one of the files cannot be changed.
- Avoid git commits, tags, GitHub releases, or DOI changes. Those remain manual release steps.

Check the current version in `Packages/backends/dev.terun.foxglove/package.json`, then preview the intended next release. The script accepts an earlier version if you supply one, except for the Rerun package.

```bash
read -r -p 'Next release version (MAJOR.MINOR.PATCH): ' next_version
python Scripts/release/bump_version.py "$next_version" --dry-run
python Scripts/release/bump_version.py --package rerun "$next_version" --dry-run
```

After reviewing the target version and the preview, omit `--dry-run` to apply that release bump.

## Unity IL2CPP Build

Build the demo from the repository root with [unity_il2cpp.py](unity_build/unity_il2cpp.py). It runs `FoxgloveBuild.BuildIl2CppFromCommandLine` and reports the build log and Player output paths.

Preview the target and paths first. A dry run also checks the required generated artifacts. Add `--allow-missing-unity` to the dry run to inspect the paths on a machine without Unity.

```bash
python Scripts/unity_build/unity_il2cpp.py --target win64 --dry-run
```

For a Windows build, close any Editor using the demo project, then run the following command. Use `--target linux64` on a configured Linux host. The target defaults to the host platform when omitted.

```bash
python Scripts/unity_build/unity_il2cpp.py --target win64
```

For macOS, open the demo on a Mac and choose **Foxglove > Build macOS IL2CPP**. The CLI accepts `--target macos --dry-run`, but its final build check treats the `.app` directory as a missing output.

Use `--unity` or set `UNITY_EXE` or `UNITY_PATH` to choose a specific Unity Editor executable.

Specifying output locations:

```bash
python Scripts/unity_build/unity_il2cpp.py --target win64 --log build/Unity/manual-win64-il2cpp.log
python Scripts/unity_build/unity_il2cpp.py --target win64 --build-dir build/Unity/manual-win64
python Scripts/unity_build/unity_il2cpp.py --target win64 --output build/Unity/manual-win64/WindowsIL2CPP/FoxgloveDemo.exe
```

See the [IL2CPP Build Guide](../Unity2Foxglove/Docs/03%20Building%20IL2CPP%20Standalone.md) for prerequisites and Player acceptance steps.

## Performance Baseline

Entry script:

```text
Scripts/performance/run_baseline.py
```

Purpose:

- Run SDK performance scenarios through the .NET performance project.
- Support quick and full modes.
- Write JSON summaries under `build/performance/` by default.

Basic usage:

```bash
python Scripts/performance/run_baseline.py --quick
python Scripts/performance/run_baseline.py --full
python Scripts/performance/run_baseline.py --quick --output build/performance/
```

## Full Demo Sample Sync

Entry script:

```text
Scripts/samples/sync_full_demo.py
```

Purpose:

- Synchronize the project demo assets into the package `Samples~` layout.
- Keep package sample contents reproducible from the workspace.

Basic usage:

```bash
python Scripts/samples/sync_full_demo.py --dry-run
python Scripts/samples/sync_full_demo.py
```

## Unity Package Validation

Entry script:

```text
Scripts/package/validate_unity_package.py
Scripts/package/validate_source_generator_dll.py
```

Purpose:

- Validate package metadata, required files, public docs, sample declarations, sample assets, and forbidden generated artifacts before release.
- Rebuild the checked-in Roslyn source generator DLL in Release mode and verify the tracked analyzer DLL is byte-for-byte fresh.

Basic usage:

```bash
python Scripts/package/validate_unity_package.py
python Scripts/package/validate_source_generator_dll.py
python Scripts/package/validate_source_generator_dll.py --update
```

## Local CI

Entry script:

```text
Scripts/release/run_ci.py
```

Purpose:

- Run the local release checks that mirror the GitHub Actions package, docs, analyzer, and test gates.
- Apply a per-command timeout so a hung child process cannot stall local CI indefinitely.

Basic usage:

```bash
python Scripts/release/run_ci.py
python Scripts/release/run_ci.py --only dotnet
UNITY2FOXGLOVE_CI_TIMEOUT=1200 python Scripts/release/run_ci.py
```

`UNITY2FOXGLOVE_CI_TIMEOUT` is measured in seconds. It defaults to `600`; increase it on slow machines or set a smaller value when debugging timeout behavior.

## Schema: ROS 2 .msg Catalog

Entry script:

```text
Scripts/schema/generate_ros2_msg_schema_catalog.py
```

After cloning, run `python Scripts/setup/restore_third_party.py --restore`.

Purpose:

- Read the local official Foxglove ROS 2 `.msg` snapshot from `third-party/foxglove-sdk/schemas/ros2`.
- Generate the package runtime catalog at `Packages/ros2/dev.terun.ros2.bridge/Runtime/Schemas/Ros2Msg/FoxgloveRos2MsgSchemaCatalog.cs`.
- Embed merged `.msg` schema text with deterministic source counts and SHA-256 provenance.

Basic usage:

```bash
python Scripts/schema/generate_ros2_msg_schema_catalog.py
```

## Smoke: Phase 34 Attachment MCAP

Entry script:

```text
Scripts/smoke/mcap/phase34_attachment_mcap.py
```

Purpose:

- Generate a small MCAP file containing a schema, channel, message chunk, attachment, attachment index, chunk index, statistics, summary offsets, footer, and CRCs.
- Self-check the generated file so it can be used as an interop smoke fixture.

Basic usage:

```bash
python Scripts/smoke/mcap/phase34_attachment_mcap.py
python Scripts/smoke/mcap/phase34_attachment_mcap.py --output build/test_mcap/phase34_attachment_smoke.mcap
```

## Smoke: Phase 40 Slow Camera Client

Entry script:

```text
Scripts/smoke/websocket/phase40_slow_camera_client.py
```

Purpose:

- Connect to a local Foxglove WebSocket server.
- Subscribe to `/unity/camera`, or fall back to a channel ID range when advertise is not observed.
- Stop reading after subscribing so camera backpressure behavior can be observed.

Basic usage:

```bash
python Scripts/smoke/websocket/phase40_slow_camera_client.py
python Scripts/smoke/websocket/phase40_slow_camera_client.py --advertise-timeout-seconds 15 --hold-seconds 120
python Scripts/smoke/websocket/phase40_slow_camera_client.py --no-fallback
```

Defaults:

- Host: `127.0.0.1`
- Port: `8765`
- Fallback channel IDs: `1..128`

## Smoke: Phase 144 Fragmented WebSocket Probe

Entry script:

```text
Scripts/smoke/websocket/phase144_fragmented_ws_probe.py
```

Purpose:

- Connect to a running Unity2Foxglove WebSocket server.
- Send a valid fragmented text subscribe message and confirm the connection
  stays open.
- Send malformed fragmented-frame sequences and confirm the server rejects
  only those client connections.

Basic usage while Unity Play Mode is running:

```bash
python Scripts/smoke/websocket/phase144_fragmented_ws_probe.py
python Scripts/smoke/websocket/phase144_fragmented_ws_probe.py --mode positive
python Scripts/smoke/websocket/phase144_fragmented_ws_probe.py --mode negative
python Scripts/smoke/websocket/phase144_fragmented_ws_probe.py --url ws://127.0.0.1:8765
```

## Smoke: TF WebSocket Client

Entry script:

```text
Scripts/smoke/websocket/tf_websocket_smoke.py
```

Purpose:

- Connect to a local Foxglove WebSocket server.
- Subscribe to the demo `/tf` channel.
- Print `MessageData` and `Time` frame details for manual inspection. Use the [Topic Rate Probe](#smoke-topic-rate-probe) below to measure cadence.

Basic usage:

```bash
python Scripts/smoke/websocket/tf_websocket_smoke.py
python Scripts/smoke/websocket/tf_websocket_smoke.py --port 8765 --max-frames 20
```

## Smoke: Topic Rate Probe

Entry script:

```text
Scripts/smoke/websocket/topic_rate_probe.py
```

Purpose:

- Connect to a running Foxglove WebSocket or WSS endpoint.
- Wait for `advertise`, find the requested topic's channel ID, and subscribe.
- Measure protocol-level `MessageData` cadence without relying on Foxglove UI rate smoothing.
- Print wall-clock rate, log-time rate, interval jitter, payload size, and a target-rate verdict.

The demo's [SampleScene](../Unity2Foxglove/Assets/Scenes/SampleScene.unity) configures both `/tf` and `/scene` publishers for 10 Hz. Use the configured publisher rate as the comparison target. Omitting `--target-hz` reports `MEASURED` when messages arrive. An advertised topic with no matching messages reports `NO_MESSAGES`.

For a nonempty run with `--target-hz 10` and the default tolerances, a wall-clock receive rate below 9.5 Hz gives `LOW`. At or above 9.5 Hz, the result is `JITTERY` if more than `max(1, message_count // 50)` intervals exceed 150 ms in either the receive times or the message log times. Otherwise the result is `PASS`.

```bash
python Scripts/smoke/websocket/topic_rate_probe.py --port 8765 --topic /tf --duration 15 --target-hz 10
python Scripts/smoke/websocket/topic_rate_probe.py --url ws://127.0.0.1:8765 --topic /scene --target-hz 10
```

For a local WSS endpoint configured with the example token `Terun`, use the same comparison target.

```bash
python Scripts/smoke/websocket/topic_rate_probe.py --url wss://127.0.0.1:8765 --insecure --token Terun --topic /tf --target-hz 10
```

## Smoke: fetchAsset Client

Entry script:

```text
Scripts/smoke/assets/fetch_asset_smoke.py
```

In the Unity Editor, enter Play Mode in the demo's `SampleScene`. Its `asset://demo/` root maps to `Unity2Foxglove/Assets/`. Run the following from the repository root to fetch [FoxgloveDemoSetup.cs](../Unity2Foxglove/Assets/Scripts/FullDemoVisualization/FoxgloveDemoSetup.cs). Pass the URI explicitly because the client's default omits the `FullDemoVisualization/` directory.

```bash
python Scripts/smoke/assets/fetch_asset_smoke.py --uri asset://demo/Scripts/FullDemoVisualization/FoxgloveDemoSetup.cs
```

The client waits for a binary `FetchAssetResponse` (opcode `4`) with the requested ID (default `42`). It reports `[PASS]` only when the status is `0` and the UTF-8 decoded payload contains the case-sensitive text `FoxgloveDemoSetup`. A file without that marker yields `[FAIL]` even when the server returns status `0`.

A passing run saves the payload to `build/smoke/fetched_demo.cs` by default. Use `--output` to choose a different path or `--output ""` in Bash to skip writing the file.

## Smoke: Phase 44 All Schemas MCAP

Entry script:

```text
Scripts/smoke/mcap/phase44_all_schemas_mcap.py
```

Purpose:

- Generate a protobuf all-schema MCAP smoke fixture through the runtime validation project.
- Keep manual smoke generation and automated validation on the same code path.

Basic usage:

```bash
python Scripts/smoke/mcap/phase44_all_schemas_mcap.py
python Scripts/smoke/mcap/phase44_all_schemas_mcap.py --output build/test_mcap/phase44_all_schemas_smoke.mcap
```

## Smoke: Phase 68 Indexed Reader

Entry script:

```text
Scripts/smoke/mcap/phase68_indexed_reader_smoke.py
```

Purpose:

- Open a Unity demo recording with the Phase 68 `McapIndexedReader`.
- By default, select the newest readable `.mcap` under `Unity2Foxglove/Recordings`.
- Verify summary indexes, chunk indexes, latest-message query, inverted time range behavior, and required topics.

Basic usage:

```bash
python Scripts/smoke/mcap/phase68_indexed_reader_smoke.py
python Scripts/smoke/mcap/phase68_indexed_reader_smoke.py Unity2Foxglove/Recordings/manual_recording.mcap
python Scripts/smoke/mcap/phase68_indexed_reader_smoke.py --mcap "Unity2Foxglove/Recordings/*.mcap"
python Scripts/smoke/mcap/phase68_indexed_reader_smoke.py --topic /tf --topic /scene
```

Defaults:

- Recording folder: `Unity2Foxglove/Recordings`
- Required topics: `/tf`, `/scene`
- Latest message sample: `5`

## MCAP Differential Conformance

Repository CI runs a release-blocking differential against the pinned official `foxglove/mcap` implementation:

```bash
python Scripts/mcap/conformance/run_mcap_conformance.py --release-blocking
```

## Component MessagePack Acceptance

The [Component MessagePack scene](../Unity2Foxglove/Assets/Scenes/ManualAcceptance/Phase189ComponentMessagePackAcceptance.unity) exercises scalar, nested, JPEG, and point-cloud publishers. Run the [manual acceptance helper](smoke/websocket/phase189_component_messagepack_manual.py) for the scene and its [WebSocket probe](smoke/websocket/phase189_component_messagepack_probe.py).

## Custom Terun ROS2 Interface Acceptance

For Windows-local Editor bring-up of locked custom Terun ROS2 interfaces, run the no-argument acceptance helper matching your ROS2 distro and RMW from the repository root:

| Distro / RMW | Command |
| --- | --- |
| Humble / Fast DDS (`rmw_fastrtps_cpp`) | `python Scripts/smoke/ros2/custom_message_humble_fastrtps_acceptance.py` |
| Jazzy / Fast DDS (`rmw_fastrtps_cpp`) | `python Scripts/smoke/ros2/custom_message_jazzy_fastrtps_acceptance.py` |
| Lyrical / Fast DDS (`rmw_fastrtps_cpp`) | `python Scripts/smoke/ros2/custom_message_lyrical_fastrtps_acceptance.py` |
| Lyrical / Zenoh (`rmw_zenoh_cpp`) | `python Scripts/smoke/ros2/custom_message_lyrical_zenoh_acceptance.py` |

See [Scripts/smoke/ros2/README.md](smoke/ros2/README.md) for prerequisite environment notes.

## ROS2 Acceptance Evidence Templates

Maintainer-only manual acceptance evidence templates for the optional ROS2 For Unity samples live under `Scripts/smoke/ros2/evidence_templates/` (kept out of distributed UPM `Samples~/` packages):

- [rviz2_tf_laserscan_evidence_template.md](smoke/ros2/evidence_templates/rviz2_tf_laserscan_evidence_template.md) — RViz2 Standard Visualization Acceptance (`/tf`, `/scan`)
- [rviz2_pointcloud2_evidence_template.md](smoke/ros2/evidence_templates/rviz2_pointcloud2_evidence_template.md) — RViz2 PointCloud2 Acceptance (`/tf`, `/points`)
- [rviz2_markerarray_evidence_template.md](smoke/ros2/evidence_templates/rviz2_markerarray_evidence_template.md) — RViz2 MarkerArray Acceptance (`/tf`, `/markers`)
- [rviz2_standard_visualization_evidence_template.md](smoke/ros2/evidence_templates/rviz2_standard_visualization_evidence_template.md) — RViz2 Standard Visualization v1 consolidated kit
- [ros2_standard_messages_evidence_template.md](smoke/ros2/evidence_templates/ros2_standard_messages_evidence_template.md) — ROS2 Standard Message Expansion (six standard topics)
- [virtual_lidar_pointcloud2_evidence_template.md](smoke/ros2/evidence_templates/virtual_lidar_pointcloud2_evidence_template.md) — Virtual LiDAR PointCloud2 Digital Twin

## ROS2 Sample Acceptance Helpers

Maintainer-only automated acceptance helpers for the optional ROS2 For Unity samples live under `Scripts/smoke/ros2/` and are kept out of distributed UPM `Samples~/` READMEs. On Windows, these helpers invoke `<ros2-root>\.pixi\envs\default\python.exe <ros2-root>\Scripts\ros2-script.py` and launch `<ros2-root>\bin\rviz2.exe` directly with required DLL paths added. Leave `ROS_AUTOMATIC_DISCOVERY_RANGE` unset for same-machine RViz2 acceptance unless deliberately debugging discovery behavior.

### RViz2 Standard Visualization Acceptance (`/tf`, `/scan`)

```text
python Scripts\smoke\ros2\phase128_rviz2_acceptance.py
python Scripts\smoke\ros2\phase128_rviz2_acceptance.py --ros2-root ros2-windows\ros2_jazzy --rviz-config "Packages\ros2\dev.terun.ros2.native\Samples~\RViz2 Standard Visualization Acceptance\rviz2_tf_laserscan.rviz"
python Scripts\smoke\ros2\launch_phase128_rviz2.py --ros2-root ros2-windows\ros2_jazzy --rviz-config "Packages\ros2\dev.terun.ros2.native\Samples~\RViz2 Standard Visualization Acceptance\rviz2_tf_laserscan.rviz"
```

### RViz2 PointCloud2 Acceptance (`/tf`, `/points`)

```text
python Scripts\smoke\ros2\phase129_pointcloud2_acceptance.py
python Scripts\smoke\ros2\phase129_pointcloud2_acceptance.py --ros2-root ros2-windows\ros2_jazzy --rviz-config "Packages\ros2\dev.terun.ros2.native\Samples~\RViz2 PointCloud2 Acceptance\rviz2_pointcloud2.rviz"
python Scripts\smoke\ros2\launch_phase129_rviz2.py --ros2-root ros2-windows\ros2_jazzy --rviz-config "Packages\ros2\dev.terun.ros2.native\Samples~\RViz2 PointCloud2 Acceptance\rviz2_pointcloud2.rviz"
```

### RViz2 MarkerArray Acceptance (`/tf`, `/markers`)

```text
python Scripts\smoke\ros2\phase130_markerarray_acceptance.py
python Scripts\smoke\ros2\phase130_markerarray_acceptance.py --ros2-root ros2-windows\ros2_jazzy --rviz-config "Packages\ros2\dev.terun.ros2.native\Samples~\RViz2 MarkerArray Acceptance\rviz2_markerarray.rviz"
python Scripts\smoke\ros2\launch_phase130_rviz2.py --ros2-root ros2-windows\ros2_jazzy --rviz-config "Packages\ros2\dev.terun.ros2.native\Samples~\RViz2 MarkerArray Acceptance\rviz2_markerarray.rviz"
```

### RViz2 Standard Visualization v1 (`/tf`, `/scan`, `/points`, `/markers`)

The helper launches RViz2 first, prints timestamped RViz2 startup diagnostics, and uses bounded echoes for all four topics as the hard gate. Pass `--no-launch-rviz` for CLI-only checks:

```text
python Scripts\smoke\ros2\phase131_standard_visualization_acceptance.py
python Scripts\smoke\ros2\phase131_standard_visualization_acceptance.py --ros2-root ros2-windows\ros2_jazzy --rviz-config "Packages\ros2\dev.terun.ros2.native\Samples~\RViz2 Standard Visualization v1\rviz2_standard_visualization.rviz"
python Scripts\smoke\ros2\launch_phase131_rviz2.py
```

### ROS2 Standard Message Expansion (six standard topics)

The helper launches RViz2 by default as a visual helper after collecting one message from all six topics. Pass `--no-launch-rviz` for CLI-only diagnostics:

```text
python Scripts\smoke\ros2\phase132_standard_messages_acceptance.py --ros2-root ros2-windows\ros2_jazzy
python Scripts\smoke\ros2\launch_phase132_rviz2.py
```

### Terun ROS2 Native Subscribe Four-Row Acceptance

Immediate Windows-local Lyrical/FastDDS loopback smoke (uses repo-local `ros2-windows/ros2_<distro>`):

```powershell
python Scripts/smoke/ros2/terun_inbound_lyrical_fastrtps_acceptance.py
```

Fixed four-row Linux interoperability scripts (`build/phase179/<profile-id>/`; a half-evidence helper exits `2` with `PEER_PUBLISH_COMPLETE_UNITY_PROOF_PENDING` until `--role correlate` emits final `PASS`):

| Profile script | Unity runtime | Linux peer |
| --- | --- | --- |
| `Scripts/smoke/ros2/terun_inbound_humble_fastrtps_acceptance.py` | Humble / FastDDS | Humble / `rmw_fastrtps_cpp` |
| `Scripts/smoke/ros2/terun_inbound_jazzy_fastrtps_acceptance.py` | Jazzy / FastDDS | Jazzy / `rmw_fastrtps_cpp` |
| `Scripts/smoke/ros2/terun_inbound_lyrical_fastrtps_acceptance.py` | Lyrical / FastDDS | Lyrical / `rmw_fastrtps_cpp` |
| `Scripts/smoke/ros2/terun_inbound_lyrical_zenoh_acceptance.py` | Lyrical / Zenoh | Lyrical / `rmw_zenoh_cpp` |

Manual three-role sequence (example Humble FastDDS Editor):

```powershell
$token = "phase179-humble-editor-001"
python Scripts/smoke/ros2/terun_inbound_humble_fastrtps_acceptance.py --role windows-editor --surface editor --token $token --unity-log "$env:LOCALAPPDATA\Unity\Editor\Editor.log"
python Scripts/smoke/ros2/terun_inbound_humble_fastrtps_acceptance.py --role correlate --surface editor --linux-summary-json build/phase179/humble-fastrtps/linux-editor.json --windows-summary-json build/phase179/humble-fastrtps/windows-editor.json
```

```bash
python3 <repo>/Scripts/smoke/ros2/terun_inbound_humble_fastrtps_acceptance.py --role linux-peer --surface editor --token "$token"
```

Manual Player sequence (same evidence contract; the Player helper never inherits `ros2-windows` PATH/DLL state):

```powershell
python Scripts/smoke/ros2/terun_inbound_humble_fastrtps_acceptance.py --role windows-player --player <Player.exe> --player-log <Player.log> --token <token>
python Scripts/smoke/ros2/terun_inbound_humble_fastrtps_acceptance.py --role correlate --surface player --linux-summary-json build/phase179/humble-fastrtps/linux-player.json --windows-summary-json build/phase179/humble-fastrtps/windows-player.json
```

```bash
python3 <repo>/Scripts/smoke/ros2/terun_inbound_humble_fastrtps_acceptance.py --role linux-peer --surface player --token <token>
```

For Lyrical Zenoh, pass `--zenoh-topology-id` plus one router ownership flag (`--zenoh-router <router>`, `--zenoh-router <session.json5>` setting `ZENOH_SESSION_CONFIG_URI`, or `--no-zenoh-router`), and configure Unity's Zenoh environment before its first `Ok()`.
