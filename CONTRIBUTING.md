# Contributing to Unity2Foxglove

## Code Style

- C# code follows standard .NET conventions (PascalCase for public members, `_camelCase` for private fields)
- XML doc comments (`/// <summary>`) on all public types, methods, and properties
- No `<param>`, `<returns>`, or `<exception>` tags — summary-only style
- Section separators use `// ── Name ──` (box-drawing characters)

## Pull Request Process

1. Create a feature branch from `main`
2. Keep commits focused — one logical change per commit
3. Run the test suite before submitting:

   ```bash
   dotnet test Packages/dev.unity2foxglove.sdk/Tests/Unit/FoxgloveSdk.UnitTests.csproj
   dotnet test Packages/dev.unity2foxglove.ros2bridge/Tests/Unit/Unity2Foxglove.Ros2Bridge.UnitTests.csproj
   ```
   
4. Ensure the Source Generator project builds:

```bash
dotnet build Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/FoxgloveLogSourceGenerator.csproj
```
   
5. Open a PR against `main` with a clear description of the change

## Environment preparation

After cloning, run `python Scripts/setup/restore_third_party.py --restore` to restore the pinned third-party repositories used by repository scripts.

## Testing

- Add new unit, protocol, IO, and behavior tests as xUnit tests under [`Packages/dev.unity2foxglove.sdk/Tests/Unit/`](Packages/dev.unity2foxglove.sdk/Tests/Unit/) (ROS 2 Bridge tests go in `Packages/dev.unity2foxglove.ros2bridge/Tests/Unit/`).
- Place SDK tests in the **first matching** domain directory below:

  | Subject under test | Directory |
  | --- | --- |
  | Tests requiring the Adapter or Native compile surface, including `TerunRos2*` | `Ros2ForUnity` |
  | Repository scripts, sample sync, and guard self-tests | `Harness` |
  | Package, assembly, and repository asset boundaries | `Architecture` |
  | `[Terun]` declarations, source generators, analyzers, and editor tooling | `Terun` |
  | Terun services | `TerunService` |
  | Session, clock, and runtime core | `Core` |
  | WebSocket, connection, and TLS | `Transport` |
  | Certificate generation and replacement | `Certificates` |
  | Protocol messages and codecs | `Protocol` |
  | Schemas and message definitions | `Schemas` |
  | Component MessagePack encoding | `ComponentMessagePack` |
  | MCAP reading and writing | `Mcap` |
  | Replay | `Replay` |
  | Camera, LiDAR, IMU, and point cloud | `Sensors` |
  | Profiling markers and sampling | `Profiling` |
  | Sink and channel filtering or routing | `Routing` |
  | Publisher component contracts and encoding policies | `Components` |
  | `FoxgloveManager`, its Inspector logic, and transport selection | `Manager` |
  | Editor tools not covered above | `Editor` |

- Non-test directories under SDK `Tests/Unit/`: `Fixtures` (compiled Unity stubs), `TestHelpers` (shared helpers), and `TestHelpers/Fixtures` (non-compiled source samples and golden files).
- If a test still fits two directories, follow the directory of the production code under test. Do not add new files at the `Tests/Unit/` root or inside `Decomposed/` directories; `SdkRosBoundaryValidation` is legacy and merges into `Architecture`.
- Bridge `Tests/Unit/` uses `Protocol`, `Schemas`, `Terun`, `Harness`, `Runtime` (clock, connection, queue, session), and `Architecture` (package boundaries and wiring). Do not add new files at the Bridge root or inside `Ros2BridgeRuntimeValidation/`.
- **Naming and splitting rules**:
  - Name files after the subject under test (e.g., `<Subject>Tests.cs`); put scenarios in test method names.
  - Never include internal numbering (`Phase###`, `Plan###`, `Workstream`), batch words (`Review`, `Optimization`, `Closure`, `Workstream`, `StructuralContract`, `RuntimeValidation`, case-sensitive), or mechanical split suffixes.
  - Avoid joining unrelated topics with `And` — split independent subjects into separate files; keep filenames generally under 50 characters.
  - Place partial files beside the primary file as `<ClassName>.<Responsibility>.cs`; if more than 4 partials exist, group them under a `<ClassName>/` directory alongside the primary file. Do not create `Decomposed/`, `Parts/`, or `Part1/` directories.
- **Guards and mandatory tests**:
  - `TestPlacementContractTests` (in `Tests/Unit/Harness/`, run in `linux-xunit`) enforces R1 (allowed top-level directories and ratchet-down legacy counts), R2 (case-sensitive batch-word ceiling), R3 (no forwarding from one test class to another test method), and R4 (every `.csproj` with an `xunit` `PackageReference` runs via `dotnet test` in `.github/workflows/dotnet-tests.yml`). Until Plan 245 T3 moves legacy non-script tests out of `Harness/`, adding a legitimate script, sample-sync, or guard test file (or splitting one) in `Harness/` requires updating the `Harness` count in `TestPlacementContractTests.cs` in the same PR.
  - Never add new direct or helper-indirected source-text assertions; `NoSourceTextAssertionsContractTests` enforces a ratchet-down allowlist.
  - Register mandatory CI behavior tests in `Scripts/validation/required_behavior_runs.json`.
- **What to run locally vs. in CI**:

  | Change scope | Local command | CI job |
  | --- | --- | --- |
  | SDK logic | `dotnet test Packages/dev.unity2foxglove.sdk/Tests/Unit/FoxgloveSdk.UnitTests.csproj --filter <TestClass>` | `linux-xunit`, `windows-xunit` |
  | ROS 2 Bridge | `dotnet test Packages/dev.unity2foxglove.ros2bridge/Tests/Unit/Unity2Foxglove.Ros2Bridge.UnitTests.csproj --filter <TestClass>` | `linux-xunit` |
  | R2FU adapter | Optional: `python -B Scripts/release/run_ci.py --only xunit-native` | `optional-ros2-native`, `windows-ros2-native` |
  | Unity components, Inspector, scenes | Relevant EditMode or PlayMode category | `unity-compile.yml` |
  | Rerun package | `dotnet test Packages/dev.unity2foxglove.rerun/Tests/Runtime/Unity.RerunSDK.Core.Tests/Unity.RerunSDK.Core.Tests.csproj --filter <TestClass>` | Rerun xUnit step, `unity-rerun-integration` |
  | Repository scripts | Corresponding `regression_checks` module (or `python -B Scripts/release/run_ci.py --only <lane>`) | `linux-python-regressions` |

- Manual MCAP, ROS 2 bridge, and remote data loader CLI utilities live in [`Tools/terun_dev_cli/TerunDevCli.csproj`](Tools/terun_dev_cli/TerunDevCli.csproj) (not run in CI test lanes).
- Manual Unity Editor smoke tests are required for Unity-specific changes (Play Mode, IL2CPP build).

### Unity compile gate

- Pull requests that change Unity import inputs need a successful self-hosted `unity-compile` run; see
  [Unity Self-Hosted Runner](docs/unity-self-hosted-runner.md) for runner setup, auto-start and machine changes.

## License

By contributing, you agree that your contributions will be licensed under the Apache License 2.0.
