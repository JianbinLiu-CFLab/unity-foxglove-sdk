# IL2CPP Build Guide

## Prerequisites

- Unity 6000.0 LTSC or later (developed on 6000.3.14f1 LTSC; compatible with 6000.0.74f1 LTSC)
- Windows Build Support (IL2CPP) installed via Unity Hub
- Cysharp `YetAnotherHttpHandler`, only for live output (Git dependency, see Prerequisites)

## Build

1. Open `Edit > Project Settings > Player` and set `Scripting Backend` to `IL2CPP`
2. Open `File > Build Profiles` and select the `Windows` platform
3. Add the scene that contains `RerunManager` to the scene list
4. Click `Build` and choose an output folder outside `Assets`

## Player.log Location

`%USERPROFILE%\AppData\LocalLow\<CompanyName>\<ProductName>\Player.log`

## Common Issues

### asmdef / DLL load error

- Verify all DLLs in `Runtime/Plugins` match `Runtime/Unity.RerunSDK.asmdef` references
- Verify `Runtime/link.xml` preserves all required assemblies

### IL2CPP stripping / missing method

- The package gives its own `Runtime/link.xml` to every build. You do not need to copy it
- It also keeps `YetAnotherHttpHandler` for live output
- A `link.xml` in your `Assets` folder is used in addition to it

### Protobuf / Arrow missing methods

- Google.Protobuf and Apache.Arrow require reflection support
- Both are kept by the `link.xml` of the package

### RRD footer verify fails

- The SDK writes the footer when recording stops, so quit the Player normally before you verify
- A Player that was killed leaves a file without a footer. You can still open it in Rerun Viewer
