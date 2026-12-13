# Plan 226A Baseline and Route Audit

Status: PARTIAL

## Repository and toolchain

| Item | Evidence |
|---|---|
| `unity-foxglove-sdk` | `d33dc0e1fa9c9f010f61cbd343eb965f295f36cc` |
| `unity-rerun-sdk` source baseline | `276f27bbeb69d66898eb4936ea5b0233749ba231` |
| `unity-rerun-sdk` P0 dependency commit | `dbc7c37` on local `feature/phase226a-protobuf-3293` |
| .NET SDK | `11.0.100` |
| Python | `3.13.9` |
| Unity | `6000.3.14f1` exists at `C:\Program Files\Unity\Hub\Editor\6000.3.14f1` |
| Rerun CLI | `rerun-cli 0.31.4` |
| GitHub CLI | Authenticated as `JianbinLiu-CFLab` |
| Open Plan 226 PRs | None at pre-flight |

## Dependency ownership

The active runtime owner policy is one package owner per assembly name. The
Foxglove package remains the owner for the shared `Google.Protobuf`, LZ4, and
xxHash runtime assemblies in the combined integration profile. Analyzer-local
copies under `Editor/SourceGenerators/analyzers` are excluded from runtime
ownership checks. The standalone Rerun package keeps its own copies.

| Assembly | Foxglove SHA-256 | Rerun SHA-256 after P0 prep | Decision |
|---|---|---|---|
| `Google.Protobuf.dll` | `ECAF748CFADF8663D6EDC0377E905A844813DF1FC9C4A451B9A00C307227DE55` | same | Converged to `3.29.3.0` |
| `K4os.Compression.LZ4.dll` | `864B0A485DF3231D3CB6DB994E927D553AAAECA7838E1194A680EB614D2246EB` | same | Shared bytes, one combined owner |
| `K4os.Hash.xxHash.dll` | `B213904CC22C78A94677C478C9C6B64590B30853B6F53154C48138F398C9D330` | same | Shared bytes, one combined owner |

`rerun_dependency_uniqueness_tests.py` provides the deterministic ownership
check and rejects duplicate active runtime paths even when bytes are identical.

## Baseline test evidence

| Check | Result | Evidence |
|---|---|---|
| Foxglove unit build with `IncludeManagerProductionBoundary=true` | BUILD PASS, TEST NOT_RUN | `build/226/baseline/foxglove-unit.log`; local testhost package `microsoft.testplatform.testhost/17.12.0` is missing |
| Rerun Core build | BUILD PASS, TEST NOT_RUN | `build/226/baseline/rerun-core.log`; local testhost package `microsoft.testplatform.testhost/17.11.1` is missing |
| Rerun CLI version | PASS | `build/226/baseline/rerun-version.log` |
| Existing RRD footer verification | PASS | `rerun rrd verify` on `Unity2Rerun/build/RRD/phase10_scene.rrd` |
| Runtime DLL uniqueness tests | PASS | `python -m pytest Scripts/release/regression_checks/test_release_tooling/rerun_dependency_uniqueness_tests.py` |
| Windows Editor compile | NOT_RUN | Unity batch compile requires project import and is deferred to the phase CI lane |
| Windows Standalone IL2CPP | NOT_RUN | Requires Unity batch build and a clean combined UPM project |

The missing .NET testhost is an environment issue. No test result is marked
PASS on the basis of compilation alone.

## Route and demand-gate audit

| Route | `_foxgloveOutputEnabled=false` behavior | Clock / ownership | Evidence and status |
|---|---|---|---|
| FoxRun generated transport | Transport session capture occurs before the WebSocket early return | `LogTimeNs`; generated snapshot owned by core | `FoxgloveManager.Server.cs` calls session capture before line 51 return; PASS for seam |
| Ordinary transport mapper | Manager fanout uses frozen sessions before endpoint write | `LogTimeNs`; mapper owns payload adapter | `PublishOrdinaryTransports` and `HasOrdinaryTransportDemand`; PASS for seam |
| Manual JSON / protobuf / MessagePack | Existing APIs remain WebSocket-owned | Foxglove clock and existing channel ownership | No Rerun route exists in P0; NOT_RUN and deferred to 226C/226G |
| Camera JPEG / raw / video | Existing publisher demand gates are independent code paths | Capture-owned byte buffers | Full sensor audit requires the optional package; NOT_RUN |
| PointCloud raw / Draco | Existing publisher demand gates are independent code paths | Capture-owned byte buffers | Full sensor audit requires the optional package; NOT_RUN |
| LaserScan / IMU / Transform / calibration / scene update | Existing publisher demand gates are independent code paths | Existing publisher timestamps | Full sensor audit requires the optional package; NOT_RUN |
| ROS2 Native inbound | Native bridges expose frame events independent of WebSocket | ROS2 header stamp; frame slot is recycled after callback | Ingress ownership audit deferred to 226D; NOT_RUN |
| ROS2 Bridge inbound | Bridge path remains separate from Native bridge | Bridge message timestamp | Explicit support audit deferred to 226D; NOT_RUN |
| Replay suppression / `IFoxgloveMirrorSink` | Existing Replay path is unchanged | Replay source time | Deferred to 226G; NOT_RUN |

The existing startup seam is confirmed. `StartServer` calls
`BeginFoxRunTransportSessionIfNeeded()` and `BeginFoxRunPublishSessionIfNeeded()`
before the `_foxgloveOutputEnabled` early return. `SetupRecording()` remains
inside the WebSocket-enabled branch, so MCAP-without-WebSocket is not claimed.

## Blocked / deferred items

- Windows Editor and IL2CPP combined builds were not run locally. They require
  a clean UPM project import and the self-hosted Unity lane.
- Both standalone test runs are blocked by the machine's missing .NET testhost
  packages after successful compilation. Restore or CI execution is required
  before the P0 exit gate can be called complete.
- The optional Rerun package and all sensor/ROS2 routes remain for 226B onward.
