# R2FU Runtime Artifacts

This directory is the repository-local entry point for optional ROS2 For Unity
runtime artifacts used by local and CI validation scripts.

The current shared workstation cache contains the published
[ROS2 For Unity v1.1.0](https://github.com/JianbinLiu-CFLab/ros2-for-unity/releases/tag/v1.1.0)
ZIPs for Windows Humble, Jazzy, and Lyrical, and Ubuntu WSL2 Jazzy.

Do not commit generated runtime packages, ZIP files, DLLs, manifests, or build
outputs here. Distro subdirectories such as `jazzy/` and `lyrical/` are ignored.

Expected local shape:

```text
r2fu-runtime-artifacts/
  humble/
    windows_x86_64/
      Ros2ForUnity_humble_standalone_windows_x86_64.zip
  jazzy/
    windows_x86_64/
      Ros2ForUnity_jazzy_standalone_windows_x86_64.zip
    ubuntu_wsl2_x86_64/
      Ros2ForUnity_jazzy_standalone_ubuntu_wsl2_x86_64.zip
  lyrical/
    windows_x86_64/
      Ros2ForUnity_lyrical_standalone_windows_x86_64.zip
```

Keep each ZIP together with its matching `.sha256.txt` and `.manifest.json`.
After publishing a release, verify all three files against the published
asset digests, then copy the set from the versioned release directory into
the shared cache and verify it again through this entry point.

On a developer workstation, the distro subdirectories may be junctions or
symlinks to an external artifact cache. For example:

```text
r2fu-runtime-artifacts/humble -> <external-artifact-cache>/humble
r2fu-runtime-artifacts/jazzy   -> <external-artifact-cache>/jazzy
r2fu-runtime-artifacts/lyrical -> <external-artifact-cache>/lyrical
```

CI should download, restore, or build the required artifacts into this directory
before running validation. Scripts should prefer this path by default:

```text
<repo-root>/r2fu-runtime-artifacts
```

Validation scripts may also expose an explicit artifact-root argument or an
environment variable for machines that keep artifacts elsewhere.

The supported environment overrides are:

| Variable | Default | Applies to |
| --- | --- | --- |
| `R2FU_ARTIFACT_ROOT` | `<repo-root>/r2fu-runtime-artifacts` | Humble, Jazzy, and Lyrical sync scripts |
| `R2FU_EVIDENCE_DIR` | `<repo-root>/build/r2fu-sync-evidence` | Humble, Jazzy, and Lyrical sync scripts |
| `R2FU_JAZZY_ROS2_BIN` | `<repo-root>/ros2-windows/ros2_jazzy/bin` | Jazzy sync script only |

These variables select local input/output paths; they do not change the
runtime's ROS2 environment contract. Command-line artifact, evidence, and
Unity paths take precedence when the selected sync script exposes those
options. The artifact root must contain the distro-specific Windows x64 ZIP
under `<distro>/windows_x86_64/`.

The Windows sync scripts require the SHA-256 pinned by the checked-out SDK
revision. If that pin differs from the shared cache, supply the matching ZIP
with `--artifact-zip` or select its artifact root using `R2FU_ARTIFACT_ROOT`.

## Runtime Environment Contract

The first active runtime context acquires a process-wide lease for the ROS
variables it changes, snapshots unset and present values, and conditionally
restores values still equal to its own writes when the last safe shutdown
completes. Caller changes are preserved. A failed startup attempts the same
rollback; an incomplete restore keeps the lease pending and blocks a new
context until cleanup succeeds. The runtime may update `ROS_DISTRO`,
`AMENT_PREFIX_PATH`, `RMW_IMPLEMENTATION`, runtime-specific `RCUTILS_*` and
`ROS2CS_*`, and the native plugin `PATH`; domain, discovery, firewall, and
Zenoh configuration remain caller-owned. Native libraries cannot be unloaded or
safely mixed, so restart Unity after changing distro, runtime package, or
communication mode.
