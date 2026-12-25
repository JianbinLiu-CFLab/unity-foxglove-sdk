# Prerequisites

## Unity

- Unity 6000.0 LTSC or later (developed on 6000.3.14f1 LTSC; compatible with 6000.0.74f1 LTSC)
- Windows (Editor + Standalone Player). macOS/Linux are intended targets but not yet verified.
- IL2CPP Player support: Phase 6+

## Rerun Viewer

- [Rerun 0.31.4+](https://rerun.io)
- Install via `pip install rerun-sdk` or download from [GitHub Releases](https://github.com/rerun-io/rerun/releases)
- Ensure `rerun` (or `rerun.exe`) is on your PATH

## Live Transport (gRPC)

Live transport requires HTTP/2 gRPC support in Unity. Install **Cysharp YetAnotherHttpHandler** and its native dependency package.

Add to `Packages/manifest.json`:

```json
{
  "scopedRegistries": [
    {
      "name": "Unity NuGet",
      "url": "https://unitynuget-registry.openupm.com",
      "scopes": ["org.nuget"]
    }
  ],
  "dependencies": {
    "com.cysharp.yetanotherhttphandler.dependencies": "https://github.com/Cysharp/YetAnotherHttpHandler.git?path=src/YetAnotherHttpHandler.Dependencies#1.11.5",
    "com.cysharp.yetanotherhttphandler": "https://github.com/Cysharp/YetAnotherHttpHandler.git?path=src/YetAnotherHttpHandler#1.11.5"
  }
}
```

## RRD Compression

Optional `.rrd` LZ4 recording compression uses bundled K4os runtime DLLs in the Unity package. It does not add extra project-level setup for file recording, and it does not compress live gRPC payloads.

## Known Limitations

- `LiveOnly` mode requires a running Viewer; auto-launch is recommended.

## Shared dependencies in combined projects

The SDK bundles `Google.Protobuf` (`3.29.3.0`), `K4os.Compression.LZ4` (`1.3.8.0`), and `K4os.Hash.xxHash` (`1.0.8`) for standalone use. When a Unity project also installs another package providing compatible copies of these three assemblies (for example `dev.unity2foxglove.sdk`, with or without `dev.unity2foxglove.rerun`), add `UNITY2RERUN_USE_EXTERNAL_SHARED_DEPS` to the project scripting define symbols across every target (Editor and Player) that loads the packages. This disables the three Rerun copies through their PluginImporter constraints while preserving the files for standalone Rerun projects.

To return to a standalone Rerun setup after uninstalling the external provider (such as `dev.unity2foxglove.sdk`), remove `UNITY2RERUN_USE_EXTERNAL_SHARED_DEPS` from every build target's scripting define symbols and let Unity recompile so the three bundled Rerun DLLs re-activate. Leaving the define behind without an external provider causes missing-assembly compilation errors.
