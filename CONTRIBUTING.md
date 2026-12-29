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

- Add new unit, protocol, IO, and behavior tests as xUnit tests in [`Packages/dev.unity2foxglove.sdk/Tests/Unit/`](Packages/dev.unity2foxglove.sdk/Tests/Unit/) (ROS 2 / Bridge tests go in `Packages/dev.unity2foxglove.ros2bridge/Tests/Unit/`)
- Group tests by feature domain (`Core`, `Mcap`, `Replay`, `Transport`, `Protocol`, `Sensors`, `Schemas`, `Terun`, `Architecture`, `Harness`) and name them after the behavior they verify — never by `Phase` number
- Put shared non-test helpers and source fixtures under `Packages/dev.unity2foxglove.sdk/Tests/Unit/TestHelpers/` (exclude source-only fixtures from compilation)
- Manual MCAP, ROS 2 bridge, and remote data loader CLI utilities live in [`Tools/terun_dev_cli/TerunDevCli.csproj`](Tools/terun_dev_cli/TerunDevCli.csproj) (not run in CI test lanes)
- Never add new direct or helper-indirected source-text assertions; `NoSourceTextAssertionsContractTests` enforces a ratchet-down allowlist
- Register mandatory CI behavior tests in `Scripts/validation/required_behavior_runs.json`
- Manual Unity Editor smoke tests are required for Unity-specific changes (Play Mode, IL2CPP build)

### Unity compile gate

- Pull requests that change Unity import inputs need a successful self-hosted `unity-compile` run; see
  [Unity Self-Hosted Runner](docs/unity-self-hosted-runner.md) for runner setup, auto-start and machine changes.

## License

By contributing, you agree that your contributions will be licensed under the Apache License 2.0.
