# IL2CPP Build Guide

This document covers how to build the Unity2Foxglove Demo project as an IL2CPP standalone player and verify the SDK's behavior in an IL2CPP environment.

## 1. Purpose

Use this guide to build the demo project as an IL2CPP Player and verify Player-only behavior.

## 2. Application

Use the default sample scene to check standalone connectivity, camera output and FoxRun telemetry from Foxglove Desktop.

## 3. Why IL2CPP builds matter

IL2CPP compiles the demo ahead of time. The FoxRun prebuild step prepares generated C# and linker metadata. Connecting Foxglove Desktop to the resulting Player lets you check whether telemetry still arrives after compilation and managed stripping.

## 4. Prerequisites

### 4.1 Unity installation

1. Install the Editor version recorded in [ProjectVersion.txt](../ProjectSettings/ProjectVersion.txt) (currently `6000.3.14f1`).
2. In Unity Hub, add IL2CPP Build Support for the intended standalone target to that Editor installation.
3. Before a command-line build, close any Editor instance that has this project open.

### 4.2 Python environment

- Use Python 3.12 for the command-line examples. This is the version used by the Unity build workflow.
- Check the interpreter with `python --version`.

## 5. Basic build command

On Windows, run the following from the repository root. For a Linux build on a configured Linux host, replace `win64` with `linux64`.

```powershell
python Scripts/unity_build/unity_il2cpp.py --target win64
```

For macOS, open the demo in the Unity Editor on a Mac and choose **Foxglove > Build macOS IL2CPP**. The Python wrapper accepts `--target macos`, but its final output check expects a regular file and reports a missing Player for a valid `.app` directory. Use the bundle path from `Build succeeded:` in the Unity Console.

The command-line build locates Unity, prints the log and Player paths, and runs `FoxgloveBuild.BuildIl2CppFromCommandLine` in batch mode. The Unity build sets the IL2CPP backend and Medium managed stripping for the standalone Player.

## 6. Optional parameters

### 6.1 Specify the Unity executable

The script looks for Unity using `UNITY_EXE`, `UNITY_PATH` and Unity Hub installations. To select an Editor explicitly, substitute its executable path in the following command.

```powershell
python Scripts/unity_build/unity_il2cpp.py --target win64 --unity "<path-to-your-Unity.exe>"
```

### 6.2 Set the build directory

`--build-dir` sets the directory for this run. By default the script chooses a unique directory under `build/Unity/` and puts the log and platform-specific Player there. Custom paths are relative to the repository root.

```powershell
python Scripts/unity_build/unity_il2cpp.py --target win64 --build-dir build/Unity/my-custom-build
```

### 6.3 Set the Player output path

Use `--output` to override the executable path independently of the run directory.

```powershell
python Scripts/unity_build/unity_il2cpp.py --target win64 --output build/Unity/manual/WindowsIL2CPP/FoxgloveDemo.exe
```

### 6.4 Set the build log path

```powershell
python Scripts/unity_build/unity_il2cpp.py --target win64 --log build/Unity/custom-build.log
```

### 6.5 Preview a build

A dry run resolves the paths, checks the required generated artifacts and exits before launching Unity. Read the `Target:`, `Log:` and `Output:` lines. To inspect the paths on a machine without Unity, add `--allow-missing-unity` to the dry run.

```powershell
python Scripts/unity_build/unity_il2cpp.py --target win64 --dry-run
```

### 6.6 Adjust progress updates

```powershell
# Print build progress every 30 seconds (default 15 seconds)
python Scripts/unity_build/unity_il2cpp.py --target win64 --progress-interval 30
```

## 7. Build output structure

For command-line builds, use the paths printed for that run. These are the defaults relative to its build directory.

| Output | Location |
|--------|----------|
| Unity build log | `build.log` |
| Windows Player | `WindowsIL2CPP/FoxgloveDemo.exe` |
| Linux Player | `LinuxIL2CPP/FoxgloveDemo.x86_64` |

Keep the executable and its accompanying Unity data and runtime files together when launching the Player.

## 8. Verifying the build log

Open the Unity build log at the printed `Log:` path. `[FoxgloveBuild] Starting` identifies the Player build. `[FoxrunBuildPreprocess] Generating FoxRun source files...` marks the start of the FoxRun prebuild step. Check any subsequent generation or compile errors, then look for `Build succeeded:` and the actual Player path. Verify FoxRun output in the running Player as described below.

## 9. Running the IL2CPP Player

1. Exit Play Mode or close the other demo instance using port 8765. Launch the executable or app from the successful build with graphics enabled. The default build includes `Assets/Scenes/SampleScene.unity`.
2. On the same machine, connect Foxglove Desktop to `ws://127.0.0.1:8765` and import [FoxgloveFullLayout.json](../Configs/FoxgloveFullLayout.json).

## 10. IL2CPP Player verification checklist

Run the [demo's manual verification workflow](../README.md#manual-verification-workflow) against the Player. Use its window for mouse input and its Player log for client messages.

- [ ] The 3D panel shows the `/scene` cube. Translating it in the Player updates the `/tf` plot and moves the cube in 3D.
- [ ] The Image panel receives new `/unity/camera` frames while the cube moves.
- [ ] Changing `/cube/color` updates the 3D cube's color. Changing `/cube/scale` changes its size in the Player and the camera image. Calling `/cube/reset_pose` returns `status` equal to `ok` and resets the cube.
- [ ] Sending the configured `/unity/client_log` message produces a `[ClientMsg]` entry for that topic in the Player log.
- [ ] The telemetry Raw Messages panel receives samples when `/debug/position` and `/debug/health` are selected in turn.

## 11. Recording test results

It is recommended to record the following information for traceability:

| Item | Value |
|------|-------|
| Platform (target) | win64 / linux64 / macos |
| Unity version | (e.g., 6000.3.14f1) |
| Foxglove Desktop version | (e.g., 2.20.0) |
| Build log | Log from this build (the CLI prints its path) |
| Build result | Pass / Fail / Not run |
| FoxRun `/debug/*` topics | Pass / Fail / Not run |
| Manual acceptance items | Record the result of each check and mark those skipped as Not run |

## 12. Cross-platform notes

- Install the build support module and toolchain for the target platform. Use the Editor menu described in section 5 for macOS.
- A command-line dry run checks the configuration. Record compilation and Player acceptance separately for each platform you actually run.

## 13. Troubleshooting

### 13.1 Unity not found

```text
Unity executable was not found. Pass --unity or set UNITY_EXE/UNITY_PATH.
```

**Resolution**: use the `--unity` parameter to specify the path, or set the `UNITY_EXE` environment variable.

### 13.2 Build error: "IL2CPP module not installed"

Install the target platform's IL2CPP Build Support module for the Editor version used by the build.

### 13.3 Missing FoxRun prebuild output

Read the full Unity build log for preprocessing or compilation errors. After a successful build, launch that Player and subscribe to `/debug/position` and `/debug/health` in turn. Receiving fresh samples verifies the generated telemetry in that build.

### 13.4 Foxglove connection fails after Player starts

- On Windows, use `netstat -ano | findstr 8765` and check that the listening PID belongs to the Player you launched.
- Confirm the firewall does not block the Player's network connection
- See **[04 Troubleshooting](04%20Troubleshooting.md)** for more troubleshooting
