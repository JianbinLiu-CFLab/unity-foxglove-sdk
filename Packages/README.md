# Unity Packages

Every folder with a `package.json` is one Unity package, and the folder name is the package ID.
`Scripts/package/package_catalog.py` lists the same packages for the repository scripts, so a new
package must be added there as well.

## Layers

```mermaid
flowchart TB
    subgraph Backends["Backends"]
        SDK["dev.terun.foxglove"]
        GATEWAY["dev.terun.foxglove.gateway.win64"]
        RERUN["dev.terun.rerun"]
    end
    subgraph Ros2["ROS 2, only with the Foxglove SDK"]
        BRIDGE["dev.terun.ros2.bridge"]
        NATIVE["dev.terun.ros2.native"]
        INTERFACES["dev.terun.ros2.interfaces"]
    end
    subgraph Runtimes["ROS 2 binaries: choose one distribution"]
        RUNTIME["dev.terun.ros2.runtime.DISTRO.win64"]
        TYPESUPPORT["dev.terun.ros2.interfaces.DISTRO.win64"]
    end
    GATEWAY --> SDK
    BRIDGE --> SDK
    NATIVE --> SDK
    TYPESUPPORT --> INTERFACES
    TYPESUPPORT --> NATIVE
    TYPESUPPORT --> RUNTIME
    SDK -. "cannot be installed together" .- RERUN
```

An arrow is a dependency in `package.json`. `DISTRO` is `humble`, `jazzy`, or `lyrical`.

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
