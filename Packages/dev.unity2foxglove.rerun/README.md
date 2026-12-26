# Unity2Rerun SDK

Unity-native SDK for [Rerun](https://rerun.io): record Unity runtime data to `.rrd` files, stream live output to Rerun Viewer, and instrument scenes through code, Inspector components, or generated field logging.

## Version Requirements

- Unity 6000.0 LTSC or later (developed on 6000.3.14f1 LTSC; compatible with 6000.0.74f1 LTSC)
- Windows, for the Editor and for Players. See [supported platforms](#supported-platforms)
- Rerun Viewer / CLI 0.31.4+
- Optional live transport dependency: Cysharp `YetAnotherHttpHandler` 1.11.5 with its native dependency package. FileOnly `.rrd` output does not require it.

## Installation

In Unity Package Manager, choose **Install package from git URL...** and enter:

```text
https://github.com/JianbinLiu-CFLab/unity-foxglove-sdk.git?path=/Packages/dev.unity2foxglove.rerun
```

Add a tag at the end, for example `#rerun-v0.5.0`, to keep a released version. Unity installs the `com.unity.collections` dependency automatically.

Do not install this package together with the Foxglove SDK (`dev.unity2foxglove.sdk`). The two products are independent, and compilation stops with an error when a project contains both. [Choosing a package](Documentation~/en/14_Choosing_a_Package.md) compares them. If you used `dev.unity2rerun.sdk` before, see [Troubleshooting](Documentation~/en/11_Troubleshooting.md#moving-from-devunity2rerunsdk).

For live gRPC output, install Cysharp `YetAnotherHttpHandler` 1.11.5 as described in [Prerequisites](Documentation~/en/00_Prerequisites.md). FileOnly `.rrd` output does not require that dependency.

## Usage Paths

| Goal | Recommended path |
|------|------------------|
| Record and replay for the first time | Follow the [quick start](Documentation~/en/01_Installation_and_Quick_Start.md). It uses the sample Complete Scene. |
| Avoid writing code | Use [Publisher components](Documentation~/en/02_Publisher_Components.md). |
| Stream to a running Viewer | Read [Output modes and live troubleshooting](Documentation~/en/03_Output_Modes_and_Live_Troubleshooting.md). |
| Add image, camera, point-cloud, scan, or 3D geometry logging | Use [Interactive 3D control](Documentation~/en/07_Interactive_3D_Control.md) and the matching samples. |
| Add attribute-driven field logging | Use [RerunLog source generator](Documentation~/en/06_RerunLog_Source_Generator.md). |
| Build a standalone Player | Use [IL2CPP build guide](Documentation~/en/05_IL2CPP_Build_Guide.md). |
| Record from your own threads or tools | Use `RerunOutputSession`, see [Recording without a scene](Documentation~/en/15_Recording_Without_a_Scene.md). |

## Output Modes

| Mode | File output | Live output | Use when |
|------|-------------|-------------|----------|
| FileOnly | Yes | No | You want reliable `.rrd` artifacts and the fewest dependencies. |
| LiveOnly | No | Yes | You only need a running Viewer session. |
| FileAndLive | Yes | Yes | You want live visualization while keeping the `.rrd` file as the reliable artifact. |

## Features

- Rerun `.rrd` file recording with footer/manifests verified by `rerun rrd verify`
- Optional LZ4 compression for file-recorded Arrow payloads through `RerunManager.RecordingCompression`
- [Replay](Documentation~/en/13_Replay.md) of recorded poses and boxes in the Unity scene
- Live Rerun Viewer output through gRPC
- Read-only live transport health snapshot in `RerunManager` and the Inspector
- TextLog, Scalar, Transform3D, EncodedImage, Pinhole, Boxes3D, LineStrips3D, and Points3D publishing
- Sensor-oriented publisher components for camera images, camera pinhole metadata, point clouds, and planar laser scans
- Inspector-driven publishers and package samples
- `[RerunLog]` attribute-driven source generation, not runtime reflection
- Local loopback sidecar control sample with parameter-like state and action buttons for Unity-driven interactive demos
- IL2CPP standalone build support
- Unity-to-Rerun coordinate conversion

## Package Structure

| Path | Purpose |
|------|---------|
| `Runtime/Core` | Backend contracts, runtime state, entity paths, timelines, and compression modes. |
| `Runtime/Encoding` | Managed Rerun encoding, Arrow IPC chunks, protobuf wrapping, and payload compression. |
| `Runtime/IO/Rrd` | RRD writer, readers, queries and the clock of a replay. |
| `Runtime/Transport` | Backend fan-out and gRPC live transport. |
| `Runtime/Components` | `RerunManager`, publishers, attributes, and loopback control components. |
| `Runtime/Utilities` | Shared runtime helpers. |
| `Runtime/Plugins` | Apache Arrow, Google Protobuf, gRPC, and compression dependencies. |
| `Editor/SourceGenerators` | RerunLog Roslyn analyzer layout. |
| `Editor/Shared` | Shared source emitter for Editor and Player fallback. |

## Samples

| Sample | Purpose |
|--------|---------|
| Complete Scene | Ready-made scene for the quick start: a moving robot with a camera and range sensors, to record and replay. |
| Basic Rrd Recording | Minimal TextLog `.rrd` recording through `RerunManager`. |
| Publisher Components | Inspector-driven Transform, Scalar, and TextLog publishing. |
| Live Viewer | FileAndLive output with Rerun Viewer transport. |
| Generated RerunLog | Attribute-driven TextLog, Scalar, and Transform3D publishing. |
| Interactive 3D Control | EncodedImage, Pinhole, Boxes3D, Points3D, laser scan, trajectory, metrics, logs, and loopback sidecar control. |

## Type Coverage

Unity2Rerun writes these Rerun archetypes: `TextLog`, `Scalars`, `Transform3D`, `ViewCoordinates`, `EncodedImage`, `Pinhole`, `Boxes3D`, `LineStrips3D`, `Points3D` and `Clear`.

## Supported Platforms

| Platform | State |
| --- | --- |
| Windows Editor | Tested for every change |
| Windows Player with IL2CPP | Tested for changes of the runtime |
| Linux, macOS | Not tested in Unity. The parts without Unity (encoding, files, connection) are tested on Linux |
| WebGL | Not supported, because it has no threads and no access to files |

## Full Documentation

See [Documentation~/README.md](Documentation~/README.md).

## Citation / Research Positioning

If you use Unity2Rerun in research, please cite the [`CITATION.cff`](https://github.com/JianbinLiu-CFLab/unity-rerun-sdk/blob/main/CITATION.cff) of the original Unity2Rerun repository. Its [`PAPER.md`](https://github.com/JianbinLiu-CFLab/unity-rerun-sdk/blob/main/PAPER.md) has a concise research-positioning note. The files at the root of this repository describe Unity2Foxglove.

## License

Apache-2.0
