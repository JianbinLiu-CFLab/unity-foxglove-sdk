# Unity Packages

Every folder with a `package.json` is one Unity package, and the folder name is the package ID.
`Scripts/package/package_catalog.py` lists the same packages for the repository scripts, so a new
package must be added there as well.

## Layers

```mermaid
flowchart TB
    subgraph Backends["Backends"]
        SDK["dev.unity2foxglove.sdk"]
        GATEWAY["dev.unity2foxglove.remotegateway.win64"]
        RERUN["dev.unity2foxglove.rerun"]
    end
    subgraph Ros2["ROS 2, only with the Foxglove SDK"]
        BRIDGE["dev.unity2foxglove.ros2bridge"]
        NATIVE["dev.unity2foxglove.ros2forunity"]
        INTERFACES["dev.terun.ros2.interfaces"]
    end
    subgraph Runtimes["ROS 2 binaries: choose one distribution"]
        RUNTIME["dev.unity2foxglove.ros2forunity.runtime.DISTRO.win64"]
        TYPESUPPORT["dev.terun.ros2.interfaces.typesupport.DISTRO.win64"]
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

- **Foxglove or Rerun:** a project that contains `dev.unity2foxglove.sdk` and
  `dev.unity2foxglove.rerun` does not compile.
- **One ROS 2 distribution:** install one runtime package, and at most one typesupport package, for
  the same distribution.

Each `package.json` names the packages that it excludes in `unity2foxgloveConflicts`.

## Compose a Project

Run this from the repository root. It writes the `file:` references of one profile into the
`Packages/manifest.json` of a Unity project:

```powershell
python -m Scripts.package.compose_unity_manifest --project <unity-project-dir> --profile <profile> [--distro <distro>]
```

| Profile | Packages |
| --- | --- |
| `core` | The Foxglove SDK |
| `bridge` | `core` and `dev.unity2foxglove.ros2bridge` |
| `gateway` | `core` and `dev.unity2foxglove.remotegateway.win64` |
| `native` | `core`, `dev.unity2foxglove.ros2forunity`, and the runtime of `--distro` |
| `native-custom` | `native`, `dev.terun.ros2.interfaces`, and the typesupport of `--distro` |

- `--distro` is required for the two native profiles and rejected for the others.
- `--dry-run` shows the result without writing it.
- The command removes conflicting packages and native ROS 2 packages that the profile does not use.
  It keeps all other entries.
- Rerun has no profile. Add `Packages/dev.unity2foxglove.rerun/package.json` with Unity Package
  Manager.

[Package Combinations](../README.md#package-combinations) explains which packages a project needs.
