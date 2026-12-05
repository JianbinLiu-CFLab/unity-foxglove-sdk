# Unity2Foxglove ROS2 For Unity Runtime - Lyrical Win64

This package is an optional Windows x64 runtime for the Unity2Foxglove ROS2 For Unity integration. It carries the ROS2 For Unity runtime files, generated message assemblies, native ROS2 Lyrical DLLs, Fast DDS/RMW files, optional Zenoh RMW files, ros2cs files, metadata, inventory, and notices.

## Package Role

For the combined Unity2Foxglove workflow, install the [core SDK](../dev.unity2foxglove.sdk/README.md) and the ROS2 For Unity adapter, then select Lyrical under **Active Runtime** in the Manager Inspector. The adapter declares the SDK as a dependency. [Adapter installation and runtime selection](../dev.unity2foxglove.ros2forunity/README.md#runtime-selection)

For a runtime-only installation or diagnostics, use Unity Package Manager's **Install package from disk** and select `Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/package.json` in the checkout. This binary/runtime payload intentionally declares no UPM dependency on the facade package or any other package.

## One Runtime Policy

Install only one `dev.unity2foxglove.ros2forunity.runtime.*` package in a Unity project. Multiple ROS2 runtime packages can load conflicting native DLLs or generated message assemblies.

Do not import the old `Assets/Ros2ForUnity` asset folder and this package in the same project. Use either an external asset-folder runtime or this package runtime.

The script assembly is intentionally named `Unity2Foxglove.Ros2ForUnity.Runtime` across all three distros. The one-runtime policy and package conflict metadata identify incompatible combinations. The adapter's selector checks the project's manifest and resolved package lock for multiple runtimes.

## Runtime Identity

- ROS distro: Lyrical
- Platform: Windows x64
- Build type: standalone
- Default RMW implementation: `rmw_fastrtps_cpp`
- Supported RMW implementations: `rmw_fastrtps_cpp`, `rmw_zenoh_cpp`
- Runtime id: `r2fu-lyrical-win64`
- Artifact source: `Ros2ForUnity_lyrical_standalone_windows_x86_64.zip`
- SHA-256: `e676e08bab914b4d8640609826282b4a10c245afbdeb70b026879d166fe28893`

The runtime manifest is `RuntimeSupport/runtime-manifest.json`. The file inventory is `RuntimeSupport/r2fu-lyrical-win64-runtime-inventory.json`.

## Process Environment Contract

The standalone runtime configures the process-wide ROS environment. Start with `ROS_DISTRO` unset. The runtime sets it and records the current process ID in `R2FU_STANDALONE_ROS_DISTRO_OWNER_PID`. It prepends the packaged share prefix to `AMENT_PREFIX_PATH`.

The default `RMW_IMPLEMENTATION` is `rmw_fastrtps_cpp`. The package also supports `rmw_zenoh_cpp`. An explicit Manager Inspector selection takes precedence when entering Play Mode. In a standalone Player, an existing value must name a bundled middleware. The native libraries stay loaded for the lifetime of the process, so restart Unity after changing the runtime package, distro, or communication mode.

## Package Path Patch

The bundled `ROS2ForUnity.cs` keeps the upstream `Assets/Ros2ForUnity` lookup and adds a package-path fallback so Unity Editor can load this runtime from:

```text
Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/Runtime/Ros2ForUnity
```

In a Windows Player, the runtime reads metadata and the ROS share tree from `<PlayerName>_Data/StreamingAssets/Ros2ForUnity` and loads native plugins from `<PlayerName>_Data/Plugins/x86_64`.

## Network Acceptance Notes

WSL2 NAT can hide DDS discovery and should be treated as diagnostic-only for Windows package acceptance. Configure Windows Defender Firewall allow rules for Fast DDS UDP ports, then prefer Windows ROS2 Lyrical or a real remote Linux topology for final external-graph acceptance. Zenoh mode is Lyrical-only and requires selecting `rmw_zenoh_cpp` before ROS2 For Unity initializes, plus a reachable Zenoh router for routed topologies. Zenoh config files are mirrored under `Plugins/Windows/x86_64/share` for native runtime closure and `StreamingAssets/Ros2ForUnity/share` for Unity player access; package validation requires the mirrored files to stay byte-identical.

The bundled Zenoh router config is a development profile bound to `tcp/127.0.0.1:7447`. It exits if port `7447` is already bound, has no authentication or ACLs, enables read-only Zenoh adminspace for topology inspection, and keeps high pending/session limits for local graph startup bursts. External peers require an explicit ACL-protected deployment profile with lower connection limits and disabled adminspace.

## Support Boundary

This is a prototype runtime package. Fresh-project install acceptance and public release readiness are separate gates. Linux, macOS, Jazzy, Humble, and Ubuntu Lyrical runtime packages are not included here.

RobotecAI states that ROS2 For Unity is officially supported for AWSIM/Autoware users and that the Robotec team cannot support and maintain the project for the general community. Unity2Foxglove-specific packaging and support belong to Unity2Foxglove, not RobotecAI.
