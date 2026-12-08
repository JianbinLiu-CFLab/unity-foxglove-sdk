# Unity2Foxglove ROS2 For Unity Runtime - Humble Win64

This package is an optional Windows x64 runtime for the Unity2Foxglove ROS2 For Unity integration. It carries the ROS2 For Unity runtime files, generated message assemblies, native ROS2 Humble DLLs, Fast DDS/RMW files, ros2cs files, metadata, inventory, and notices.

## Package Role

For the combined Unity2Foxglove workflow, install the [core SDK](../dev.unity2foxglove.sdk/README.md) and the ROS2 For Unity adapter, then select Humble under **Active Runtime** in the Manager Inspector. The adapter declares the SDK as a dependency. [Adapter installation and runtime selection](../dev.unity2foxglove.ros2forunity/README.md#runtime-selection)

For a runtime-only installation or diagnostics, use Unity Package Manager's **Install package from disk** and select `Packages/dev.unity2foxglove.ros2forunity.runtime.humble.win64/package.json` in the checkout. The runtime declares no UPM dependencies.

## One Runtime Policy

Install only one `dev.unity2foxglove.ros2forunity.runtime.*` package in a Unity project. Multiple ROS2 runtime packages can load conflicting native DLLs or generated message assemblies.

Do not import the old `Assets/Ros2ForUnity` asset folder and this package in the same project. Use either an external asset-folder runtime or this package runtime.

The script assembly is intentionally named `Unity2Foxglove.Ros2ForUnity.Runtime` across all three distros. The one-runtime policy and package conflict metadata identify incompatible combinations. The adapter's selector checks the project's manifest and resolved package lock for multiple runtimes.

## Runtime Identity

- ROS distro: Humble
- Platform: Windows x64
- Build type: standalone
- RMW implementation: `rmw_fastrtps_cpp`
- Runtime id: `r2fu-humble-win64`
- Artifact source: `Ros2ForUnity_humble_standalone_windows_x86_64.zip`
- SHA-256: `c43282e591d503ad0526f14c4cade00d4e2123c488b640d614e74a54057a3c7b`

The runtime manifest is `RuntimeSupport/runtime-manifest.json`. The file inventory is `RuntimeSupport/r2fu-humble-win64-runtime-inventory.json`.

## Process Environment Contract

The standalone runtime configures the process-wide ROS environment. Start with `ROS_DISTRO` unset. The runtime sets it and records the current process ID in `R2FU_STANDALONE_ROS_DISTRO_OWNER_PID`. It prepends the packaged share prefix to `AMENT_PREFIX_PATH`.

The default `RMW_IMPLEMENTATION` is `rmw_fastrtps_cpp`. The package includes only `rmw_fastrtps_cpp`. An explicit Manager Inspector selection takes precedence when entering Play Mode. In a standalone Player, an existing value must name a bundled middleware. The native libraries stay loaded for the lifetime of the process, so restart Unity after changing the runtime package, distro, or communication mode.

## Known Artifact Debt

The current Humble artifact still carries OpenSSL 1.1.x runtime DLLs through its transitive ROS2/DDS closure. Those DLLs are not used by the default FastRTPS visualization path unless DDS security/TLS features are enabled, but OpenSSL 1.1.x is end-of-life. Treat this as an artifact refresh requirement: a future Humble runtime rebuild must move the transitive OpenSSL dependency to OpenSSL 3.x before this package is considered release-hardened.

## Package Path Patch

The bundled `ROS2ForUnity.cs` keeps the upstream `Assets/Ros2ForUnity` lookup and adds a package-path fallback so Unity Editor can load this runtime from:

```text
Packages/dev.unity2foxglove.ros2forunity.runtime.humble.win64/Runtime/Ros2ForUnity
```

In a Windows Player, the runtime reads metadata and the ROS share tree from `<PlayerName>_Data/StreamingAssets/Ros2ForUnity` and loads native plugins from `<PlayerName>_Data/Plugins/x86_64`.

## Network Acceptance Notes

WSL2 NAT can hide DDS discovery and should be treated as diagnostic-only for Windows package acceptance. Configure Windows Defender Firewall allow rules for Fast DDS UDP ports, then prefer Windows ROS2 Humble or a real remote Linux topology for final external-graph acceptance.

## Support Boundary

This is a prototype runtime package. Fresh-project install acceptance and public release readiness are separate gates. Linux, macOS, Jazzy, and Lyrical runtime packages are not included here.

RobotecAI states that ROS2 For Unity is officially supported for AWSIM/Autoware users and that the Robotec team cannot support and maintain the project for the general community. Unity2Foxglove-specific packaging and support belong to Unity2Foxglove, not RobotecAI.
