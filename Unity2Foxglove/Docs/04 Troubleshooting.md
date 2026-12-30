# 1. Demo Troubleshooting

This document summarizes common issues you may encounter with the demo project and their solutions.

## 1.1 Purpose

Use this guide to diagnose demo-project-specific failures.

## 1.2 Application

Start here when Unity cannot open the demo, Foxglove cannot connect, `/debug/*` topics are missing, the camera is black, or service/parameter panels do not behave as expected.

## 1. Unity cannot open the project

**Symptom**: After clicking the project in Unity Hub, it does not respond for a long time or reports "Project cannot be opened".

**Troubleshooting steps**:

1. **Check the Editor version.** Use the one recorded in the demo's [ProjectVersion.txt](../ProjectSettings/ProjectVersion.txt).

2. **Rebuild the Library directory**:
   - Close Unity Hub
   - Delete the `Unity2Foxglove/Library/` directory (keep other files and directories)
   - Re-open the project with Unity Hub
   - Unity automatically re-imports all assets and compiles scripts (may take several minutes the first time)

3. **Check disk space**: the Library directory and compilation caches can consume significant disk space. Ensure sufficient free space.

4. **Kill processes**: if you are working on another Unity project simultaneously, Library conflicts may occur. Close all Unity instances and retry.

## 2. Compilation errors

**Symptom**: red compilation errors appear in the Console after opening the project.

**Troubleshooting steps**:

1. Open **Window > Package Manager** and look for `dev.terun.foxglove` under **In Project**. The demo's [manifest](../Packages/manifest.json) points to `file:../../Packages/backends/dev.terun.foxglove`. Check that the [SDK package manifest](../../Packages/backends/dev.terun.foxglove/package.json) exists at that location.

2. If the errors mention Newtonsoft.Json, check that Unity resolved `com.unity.nuget.newtonsoft-json` in [packages-lock.json](../Packages/packages-lock.json). The SDK declares this dependency in its own package manifest.

3. **Reimport**:
   - Right-click `Assets` in the Project window > **Reimport All** (takes a long time; use as a last resort)

## 3. Port 8765 is occupied

**Symptom**: after entering Play Mode, the Unity Console reports a port binding error, or Foxglove cannot connect.

**Troubleshooting steps**:

1. **Check port occupancy**:
   ```powershell
   netstat -ano | findstr 8765
   ```
   If the output contains entries in `LISTENING` state, the port is occupied.

2. If the listener is another instance of the demo, exit Play Mode or close that Player before starting the instance you want to test.

3. If the existing listener needs to stay running, choose a different port for the demo:
   - Select the `FoxgloveManager` GameObject in `SampleScene`
   - Find the `FoxgloveManager` component in the Inspector
   - Modify the `Port` field (default 8765)
   - Use the new port when connecting Foxglove

## 4. Foxglove cannot connect

**Symptom**: in Foxglove Desktop, after clicking "Open", the connection fails (red error or perpetual spinner).

**Troubleshooting steps**:

1. **Confirm IP address**:
   - The connection URL should be `ws://127.0.0.1:8765` (local loopback address)
   - Do not use `localhost` (may resolve abnormally under certain network configurations)
   - Do not use `ws://0.0.0.0:8765` (server bind address; clients cannot connect to this directly)

2. **Confirm Foxglove and Unity are on the same machine**:
   - The demo binds `127.0.0.1` by default, meaning only the local machine can connect
   - To access from another machine, modify the FoxgloveManager bind address

3. **Check which demo instance is running.** In the Editor, open `Assets/Scenes/SampleScene.unity` and enter Play Mode. For standalone acceptance, launch the built Player and use its log for startup errors. Connect to the host and port of that instance.

4. **Check Console logs**:
   - Open Unity Console (`Window > General > Console`)
   - Server startup log is printed when entering Play Mode
   - Confirm there are no WebSocket-related red errors

## 5. No /debug/ topics (Terun log topics absent)

**Symptom**: `/debug/position` or `/debug/health` are not visible in the Foxglove Topics list.

**Troubleshooting steps**:

1. In `SampleScene`, select the `Testlog` GameObject and confirm its `TestLog` component is active. This component declares `/debug/position` and `/debug/health`.
2. In the Editor, resolve any C# compilation errors. The Terun Roslyn generator produces C# during compilation. The runtime creates a `FoxgloveLogHub` and scans active log sources.
3. For an IL2CPP Player, check the Unity build log for the Terun preprocessing step and any subsequent generation or compile errors. Launch the resulting Player and reconnect Foxglove.
4. In the full layout's telemetry Raw Messages panel, select `/debug/position` and then `/debug/health`. Wait for new messages on each topic. See the [manual verification workflow](../README.md#manual-verification-workflow).

## 6. Camera shows a black screen

**Symptom**: the Foxglove Image panel shows a completely black image for `/unity/camera`.

**Troubleshooting steps**:

1. In the Image panel, select `/unity/camera` and check whether new images arrive. In `SampleScene`, `Main Camera` has both a `Camera` and an enabled `FoxgloveCameraPublisher`.
2. Move the cube in front of the camera and check that the scene is lit. In the Editor, the Game view can help you check the framing. The publisher renders its own capture camera into a render texture and reads it back with `AsyncGPUReadback`.
3. For standalone acceptance, launch the graphical Player with graphics enabled. Check the Player log for camera capture or GPU readback errors.

## 7. Parameters panel is empty

**Symptom**: switching to the Parameters tab on the left side of Foxglove shows no parameters.

**Troubleshooting steps**:

1. Open the Parameters panel in [FoxgloveFullLayout.json](../Configs/FoxgloveFullLayout.json) and connect to the running demo.
2. In `SampleScene`, the `FoxgloveManager` GameObject holds both `FoxgloveManager` and `FoxgloveDemoSetup`. Check that both are enabled. The setup can find the manager on the same object when the Inspector reference is empty.
3. Check that the server advertises `parameters`. Once the runtime is available, the demo setup registers `/cube/color` and `/cube/scale`. If you restarted the scene or Player, reconnect to that instance and look for both names.

## 8. Services /cube/reset_pose not found

**Symptom**: the `/cube/reset_pose` service is not found in the Foxglove Service Call panel.

**Troubleshooting steps**:

1. Connect to the running demo and open the full layout's Call Service panel. It selects `/cube/reset_pose` with `{}` as the request.
2. If the service is missing, confirm that the server advertises `services` and `FoxgloveDemoSetup` is active on `FoxgloveManager`. Its `ResetPose` method carries a `[TerunService]` attribute. The generated provider registers the service through `FoxgloveServiceHub`. Check for compilation or registration errors in the Unity Console or Player log.
3. Move the cube, then call the service. A successful response contains `"status": "ok"` and the cube returns to the origin. A `cube not found` response means the service was reached but could not find the scene object.

## 9. MCAP recording file is empty

**Symptom**: after recording, the `.mcap` file size is 0 or very small.

**Troubleshooting steps**:

1. **Confirm data was transmitting during recording**:
   - Before recording, confirm topics in the Foxglove Topics list have data rates (bps > 0)
   - If all topics have a data rate of 0, no data is being transmitted and recording is naturally empty

2. **Check output directory permissions**:
   - The MCAP file save location must have write permission
   - Try saving to the Desktop or Documents directory (usually always writable)

3. **Confirm `_enableRecording` is on** (if FoxgloveManager has relevant configuration):
   - Check the FoxgloveManager component's recording-related settings

4. **Try recording for a longer time**:
   - Record for at least 10 seconds to ensure enough data

## 10. Layout import fails

**Symptom.** The layout import fails, or the imported layout is missing the panels used in acceptance.

1. Import the demo project's [FoxgloveFullLayout.json](../Configs/FoxgloveFullLayout.json) from `Unity2Foxglove/Configs/`.
2. If the file picker cannot access the checkout, open this JSON file in a text editor and use Foxglove's paste-layout import with its full contents.
3. Check for the Call Service panel configured for `/cube/reset_pose` and the Publish panel configured for `/unity/client_log`. See the [expected panels](../README.md#expected-panels) for the complete layout.

## 11. IL2CPP build issues

For IL2CPP build-specific issues, refer to the troubleshooting section in **[03 Building IL2CPP Standalone](03%20Building%20IL2CPP%20Standalone.md)**.

## 12. Still unresolved

If none of the above steps resolve the issue, collect the following information:

- Unity version (`Help > About Unity`)
- Foxglove Desktop version (`Help > About`)
- Operating system version
- Relevant Unity Console messages for an Editor run, or the Player log for a standalone run
- `.mcap` recording file (if there are recording issues)

Then consult the SDK documentation (`Packages/backends/dev.terun.foxglove/Documentation~/`) or file an issue.
