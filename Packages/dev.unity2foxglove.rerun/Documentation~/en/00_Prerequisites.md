# Prerequisites

## Unity

- Unity 6000.0 LTSC or later (developed on 6000.3.14f1 LTSC; compatible with 6000.0.74f1 LTSC)
- Windows, for the Editor and for Players

| Platform | State |
| --- | --- |
| Windows Editor | Tested for every change |
| Windows Player with IL2CPP | Tested for changes of the runtime |
| Linux, macOS | Not tested in Unity. The parts without Unity (encoding, files, connection) are tested on Linux |
| WebGL | Not supported, because it has no threads and no access to files |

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

Unity then shows a notice about the new scoped registry. Close it.

## RRD Compression

Optional `.rrd` LZ4 recording compression uses bundled K4os runtime DLLs in the Unity package. It does not add extra project-level setup for file recording, and it does not compress live gRPC payloads.

## Known Limitations

- `LiveOnly` mode requires a running Viewer; auto-launch is recommended.
- The Rerun package and the Foxglove SDK cannot be in the same project. See [Choosing a package](14_Choosing_a_Package.md).
