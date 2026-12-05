# Unity2Foxglove Demo Project

This project demonstrates the [Unity2Foxglove SDK](../Packages/dev.unity2foxglove.sdk/README.md) in the Unity Editor and in a standalone Player.

## Purpose

- Exercise the SDK features configured in the checked-in sample scene
- Provide a visual manual acceptance environment for each feature (Transform publishing, scene cube, camera streaming, parameters, services, FoxRun logging)
- Provide an IL2CPP Player build entry point to verify SDK behavior in production builds

## Application

Use this project when you want a complete, ready-to-run demo instead of installing the package into a separate Unity project. For package integration guidance, start from `Packages/dev.unity2foxglove.sdk/Documentation~/README.md`.

## Opening the project

1. Open **Unity Hub**
2. Click **Add** in the top-right > **Add project from disk**
3. Select this directory (`Unity2Foxglove/`)
4. Wait for Unity to import assets and compile scripts.
5. In the Project window, open `Assets/Scenes/SampleScene.unity`.

## Requirements

- The demo's [ProjectVersion.txt](ProjectSettings/ProjectVersion.txt) specifies Unity `6000.3.14f1`.
- Install the target platform's IL2CPP Build Support module to build a Windows, Linux or macOS standalone Player.
- For command-line builds, the examples use Python 3.12.

The demo's [package manifest](Packages/manifest.json) selects the Jazzy Win64 runtime and its matching typesupport package for Windows ROS2. If you remove the optional Windows runtime for a core-only demo, remove its Win64 typesupport entry as well.

The Manager Inspector also offers the Lyrical Win64 runtime package. To use Humble or Jazzy instead, exit Play Mode, select the runtime in the Foxglove Manager Inspector and let Unity reimport the packages. Restart the Editor if a different ROS2 runtime has already entered Play Mode in that process.

## Sample scene contents

Sample scene file: `Assets/Scenes/SampleScene.unity`

The scene includes the following feature demonstrations:

| Feature | Component | Description |
|---------|-----------|-------------|
| Transform publishing | `FoxgloveTransformPublisher` | Publishes `/tf` from `unity_world` to `Cube` with a target rate of 10 Hz. |
| Scene cube | `FoxgloveSceneCubePublisher` | Publishes the colored cube on `/scene` with a target rate of 10 Hz. |
| Camera streaming | `FoxgloveCameraPublisher` | Captures the view from `Main Camera` and publishes compressed images on `/unity/camera`. |
| Mouse interaction | `MouseDragCube` | Left-drag rotates the cube, right-drag translates it and scrolling changes its scale. |
| Parameters | `FoxgloveDemoSetup` | Exposes writable `/cube/color` and `/cube/scale` values. |
| Services | `FoxgloveDemoSetup` | Provides `/cube/reset_pose` to restore the cube's position, rotation, scale and color. |
| FoxRun logging | `TestLog` | Publishes `/debug/position` and `/debug/health` through its `[FoxRun]` annotations. |

GameObjects used by the acceptance steps:

```mermaid
flowchart TD
  Scene["SampleScene"]
  Camera["Main Camera"]
  Cube["Cube"]
  Foxglove["FoxgloveManager"]
  Hub["Testlog"]
  CameraComp["FoxgloveCameraPublisher"]
  CubeComp["Transform, Scene, MouseDrag"]
  ManagerComp["FoxgloveManager, FoxgloveDemoSetup"]
  HubComp["TestLog with FoxRun topics"]

  Scene --> Camera
  Scene --> Cube
  Scene --> Foxglove
  Scene --> Hub
  Camera --> CameraComp
  Cube --> CubeComp
  Foxglove --> ManagerComp
  Hub --> HubComp
```

## Entering Play Mode

Click the **Play** button in the Unity Editor toolbar (or press `Ctrl+P`). The server automatically starts at `ws://127.0.0.1:8765`.

## Connecting to Foxglove

1. Open **Foxglove Desktop** ([download](https://foxglove.dev/download))
2. Click **Open connection** > select **Foxglove WebSocket**
3. Enter URL: `ws://127.0.0.1:8765`
4. Click **Open** to connect

## Importing the layout

Import [FoxgloveFullLayout.json](Configs/FoxgloveFullLayout.json) using Foxglove Desktop's layout import. The file is under `Configs/` in this demo project.

## Expected panels

| Panel | What to check |
|-------|---------------|
| 3D | The cube published on `/scene` is visible. |
| Raw Messages (transform) | `/tf` messages identify `unity_world` as the parent and `Cube` as the child. |
| Image | `/unity/camera` shows the sample camera's view. |
| Call Service | `/cube/reset_pose` is selected with an empty JSON request (`{}`). |
| Topic Graph | The demo topics appear while Foxglove is connected. |
| Plot | `/tf.translation.x`, `/tf.translation.y` and `/tf.translation.z` show the cube's translation. |
| Parameters | `/cube/color` (RGBA) and `/cube/scale` are available to edit. |
| Publish | The preset sends a `foxglove.Log` message to `/unity/client_log`. |
| Raw Messages (telemetry) | `/debug/position` is selected initially. |

## Manual verification workflow

1. In the Unity Game view or standalone Player window, left-drag to rotate the cube, then right-drag to translate it. Check that the 3D cube and camera image follow the movement and that the translation plot changes during the right-drag. Scroll to change the cube's scale.
2. In Parameters, set `/cube/color` to `[1, 0, 0, 1]` and check that the 3D cube turns red. Set `/cube/scale` to `2` and check its size in Unity or the Image panel. The `/scene` cube has a fixed size in the 3D panel.
3. Call `/cube/reset_pose` with `{}`. Check that the response contains `"status": "ok"`, the cube returns to the origin with identity rotation, and the color and scale return to green and `1`. New translation samples should be zero.
4. In Publish, send the preset `foxglove.Log` message to `/unity/client_log`. Look for a `[ClientMsg]` entry containing `topic=/unity/client_log` in the Unity Console or the Player log.
5. In the telemetry Raw Messages panel, wait for new samples on `/debug/position`. Change the selected topic to `/debug/health` and confirm new samples arrive there too.

For help with a missing panel or topic, see [Demo Troubleshooting](Docs/04%20Troubleshooting.md).

## IL2CPP build

For Windows, close the demo in the Editor and run the following from the repository root. On a configured Linux host, use `--target linux64`.

```powershell
python Scripts/unity_build/unity_il2cpp.py --target win64
```

On macOS, build from **Foxglove > Build macOS IL2CPP** in the Unity Editor. The Python wrapper's final file check rejects macOS app bundles. Launch the Player from the path reported by the build and repeat the manual verification workflow. See the [IL2CPP Build Guide](Docs/03%20Building%20IL2CPP%20Standalone.md).

Only `Assets/Scenes/SampleScene.unity` is included in the demo project's build
scene list. ROS2 and RViz2 acceptance scenes are Editor/manual smoke scenes and
are intentionally not part of the default standalone player.

## Troubleshooting

See **[Docs/04 Troubleshooting](Docs/04%20Troubleshooting.md)** for common issues and solutions.

## Notes

- **This is a test/demo project, not a template for new projects.** To use the SDK in your own Unity project, import the `dev.unity2foxglove.sdk` package via Package Manager and refer to the samples under the Samples directory.
- The demo resolves its local SDK packages from the repository checkout.
- Each time the project opens, Unity recompiles scripts automatically. If you encounter compilation errors, first confirm that `dev.unity2foxglove.sdk` is correctly linked in Package Manager.
