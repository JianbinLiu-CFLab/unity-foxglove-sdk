# Unity Packages

Every folder with a `package.json` is one Unity package, and the folder name is the package ID.
`Scripts/package/package_catalog.py` lists the same packages for the repository scripts, so a new
package must be added there as well.

## Folders

`<distro>` is `humble`, `jazzy`, or `lyrical`.

| Folder | Package | Purpose |
| --- | --- | --- |
| `backends/` | `dev.terun.foxglove` | Foxglove SDK |
| `backends/` | `dev.terun.foxglove.gateway.win64` | Preview: sends Foxglove topics to Foxglove Cloud |
| `backends/` | `dev.terun.rerun` | Rerun SDK, used without the Foxglove SDK |
| `ros2/` | `dev.terun.ros2.native` | ROS 2 inside the Unity process |
| `ros2/` | `dev.terun.ros2.bridge` | ROS 2 through a separate sidecar process |
| `ros2/` | `dev.terun.ros2.interfaces` | `.msg` sources of custom messages |
| `ros2/runtimes/` | `dev.terun.ros2.runtime.<distro>.win64` | ROS 2 libraries and standard messages for `dev.terun.ros2.native` |
| `ros2/runtimes/` | `dev.terun.ros2.interfaces.<distro>.win64` | Compiled custom messages for `dev.terun.ros2.native` |

## How the Packages Connect

The arrows show how data flows at runtime, not the dependencies in `package.json`.

### Foxglove

```mermaid
flowchart LR
    SDK["dev.terun.foxglove"]
    NATIVE["dev.terun.ros2.native"]
    BRIDGE["dev.terun.ros2.bridge"]
    GATEWAY["dev.terun.foxglove.gateway.win64"]
    subgraph RUNTIMES["Install exactly one runtime"]
        HUMBLE["Humble"]
        JAZZY["Jazzy"]
        LYRICAL["Lyrical"]
    end
    SIDECAR["Bridge sidecar, built for your ROS 2 distribution"]
    APP(["Foxglove app"])
    CLOUD(["Foxglove Cloud"])
    ROS(["ROS 2 nodes"])
    SDK <-->|WebSocket| APP
    SDK --> GATEWAY --> CLOUD
    SDK <--> NATIVE
    NATIVE <--> HUMBLE <--> ROS
    NATIVE <--> JAZZY <--> ROS
    NATIVE <--> LYRICAL <--> ROS
    SDK <--> BRIDGE
    BRIDGE <-->|local TCP| SIDECAR
    SIDECAR <--> ROS
```

ROS 2 has two independent routes:

- **Native:** ROS 2 runs inside Unity on Windows x64. `dev.terun.ros2.native` needs one runtime
  package for Humble, Jazzy, or Lyrical. Its `package.json` does not declare the runtime, because
  the project chooses the distribution. Custom messages also need `dev.terun.ros2.interfaces` and
  the compiled messages for the same distribution.
- **Bridge:** Unity contains no ROS 2 libraries. You build the
  [sidecar](../Tools/ros2_bridge/unity2foxglove_ros2_bridge/README.md) in your own ROS 2 workspace
  and run it on the same machine. Use this route for a distribution without a runtime package. The
  Bridge tests cover only Humble, Jazzy, and Lyrical, so other distributions are untested.

### Rerun

```mermaid
flowchart LR
    RERUN["dev.terun.rerun"]
    VIEWER(["Rerun Viewer"])
    FILE(["RRD file"])
    RERUN -->|live gRPC| VIEWER
    RERUN -->|recording| FILE
```

The ROS 2 packages currently depend on the Foxglove SDK, so they do not work with Rerun.

## Packages That Exclude Each Other

- **Foxglove or Rerun:** a project that contains `dev.terun.foxglove` and
  `dev.terun.rerun` does not compile.
- **One ROS 2 distribution:** install one runtime package, and at most one typesupport package, for
  the same distribution.

Each `package.json` names the packages that it excludes in `terunConflicts`.

## Compose a Project

Run this from the repository root. It writes the `file:` references of one profile into the
`Packages/manifest.json` of a Unity project:

```powershell
python -m Scripts.package.compose_unity_manifest --project <unity-project-dir> --profile <profile> [--distro <distro>]
```

| Profile | Packages |
| --- | --- |
| `core` | The Foxglove SDK |
| `bridge` | `core` and `dev.terun.ros2.bridge` |
| `gateway` | `core` and `dev.terun.foxglove.gateway.win64` |
| `native` | `core`, `dev.terun.ros2.native`, and the runtime of `--distro` |
| `native-custom` | `native`, `dev.terun.ros2.interfaces`, and the typesupport of `--distro` |

- `--distro` is required for the two native profiles and rejected for the others.
- `--dry-run` shows the result without writing it.
- The command removes conflicting packages and native ROS 2 packages that the profile does not use.
  It keeps all other entries.
- Rerun has no profile. Add `Packages/backends/dev.terun.rerun/package.json` with Unity Package
  Manager.

[Package Combinations](../README.md#package-combinations) explains which packages a project needs.
