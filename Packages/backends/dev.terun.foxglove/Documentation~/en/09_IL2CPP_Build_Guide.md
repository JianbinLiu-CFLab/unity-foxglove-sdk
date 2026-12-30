## 1. Purpose

Use this page to build and verify a standalone Unity Player with Unity2Foxglove enabled.

## 2. Workflow

You will run the cross-platform build script, watch progress logs, find the output Player and log file, and verify Foxglove topics in the Player.

## 3. Before You Build

Use the `Unity2Foxglove` demo project for the standard repository build.

Check:

- Unity Hub has the target platform module installed.
- Python is available from your terminal.
- The repository package dependency uses a relative path.
- The demo runs in Editor Play Mode first.

## 4. Build from the Repository Root

Run:

```powershell
python Scripts/unity_build/unity_il2cpp.py --target win64
```

Other targets:

```powershell
python Scripts/unity_build/unity_il2cpp.py --target linux64
python Scripts/unity_build/unity_il2cpp.py --target macos
```

If Unity is not auto-detected, pass it explicitly:

```powershell
python Scripts/unity_build/unity_il2cpp.py --target win64 --unity "path/to/Unity"
```

## 5. Watch Build Progress

The script prints elapsed time and important Unity log lines so the terminal does not look frozen.

Important log lines:

```text
[FoxgloveBuild] Starting Windows IL2CPP Player build...
[TerunBuildPreprocess] Generating Terun build artifacts...
Build succeeded
```

If Terun debug topics are expected in the Player, the preprocess lines are important.

## 6. Output Files

Build output and logs are written under:

`build/Unity/`

Typical Windows Player output:

`build/Unity/WindowsIL2CPP/FoxgloveDemo.exe`

Typical build log:

`build/Unity/<target>-il2cpp-<timestamp>.log`

## 7. Verify the Player

1. Run the Player.
2. Open Foxglove Desktop.
3. Connect to `ws://127.0.0.1:8765`.
4. Verify expected topics:
   - `/tf`
   - `/scene`
   - `/unity/camera`
   - `/debug/...` if the demo includes Terun sources
5. Open Parameters and Service Call panels if using the Full Demo.
6. Call `/cube/reset_pose` with `{}`.

## 8. Common Failures

| Symptom | Likely cause | Fix |
|---|---|---|
| Unity exits with code `1` | Build failed. | Open the log path printed by the script. |
| No `/debug/...` topics in Player | The class is not `partial`, or its asmdef does not reference `Unity.FoxgloveSDK`. | Fix the declaration and look for generator diagnostics in the build log. |
| Foxglove connects but topics are empty | Player is not running or server did not start. | Check Player log and port `8765`. |
| JSON messages become `{}` in Player | Linker preservation problem. | Verify the build log contains `[TerunBuildPreprocess] Wrote Terun_link.xml`; the SDK generates the effective linker input before every Player build. |
| Compression-related build error | Compression DLLs are missing or excluded. | Verify package plugin DLLs and asmdef references. |

## 9. Scope Exclusions

This page is the practical build path. For source generator internals, linker behavior, and runtime architecture, read [10_Architecture](10_Architecture.md).

## Component MessagePack IL2CPP/AOT note

Generated Component MessagePack codecs use direct generated access and must survive stripping/AOT. Run the Component MessagePack runtime marker and the Windows IL2CPP build from the exact release tip; do not substitute a reflection-only probe for Player evidence.
