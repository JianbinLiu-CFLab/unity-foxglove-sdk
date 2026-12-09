# Test Migration Tracker (Phase 140B)

This tracker maps runtime validations to equivalent tests under `Tests/Unit/`.
Behavior checks can move to xUnit, including real socket checks that run
reliably over loopback on ephemeral ports. The runtime runner retains checks
that need its environment or provide independent structural coverage.

A `full` row has xUnit coverage for all of its behavior checks. A `partial` row
records the coverage that still lives in the runtime runner. The
[retired flags table](#retired-runtime-flags) records CLI removals.

## Find checks by feature

To search the runtime entries by keyword, run
`dotnet run --project Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj -- --list-validations`.
Every entry name describes what it checks. Run one entry with its flag, for example `-- --phase31`.
Run one xUnit test with
`dotnet test Packages/dev.unity2foxglove.sdk/Tests/Unit/FoxgloveSdk.UnitTests.csproj --filter "FullyQualifiedName~<TestName>"`.

| Feature | Where it is checked | How to run |
|---|---|---|
| FoxRun source generator output | [`Runtime/FoxRun/SourceGeneratorOutputChecks.cs`](../Runtime/FoxRun/SourceGeneratorOutputChecks.cs) | `--phase31` |
| MCAP CRC32, malformed input, recorder stream ownership and close | [`Runtime/Mcap/RecordingAndIntegrityChecks.cs`](../Runtime/Mcap/RecordingAndIntegrityChecks.cs) | `--phase31` |
| MCAP replay load of unfinalized files and stream release | [`Runtime/Replay/McapReplayLoadChecks.cs`](../Runtime/Replay/McapReplayLoadChecks.cs) | `--phase31` |
| A retired replay cursor HTTP worker cannot overwrite a newer cursor | [`Unit/Replay/UnityReplayCursorEndpointGenerationTests.cs`](Replay/UnityReplayCursorEndpointGenerationTests.cs) | xUnit `RetiredGenerationCannotOverwriteNewerCursor` |
| A cursor seek takes a scene snapshot; an advance dispatches a range | [`Unit/Replay/CursorProgress/ExternalReplayCursorProgressTests.SceneDispatch.cs`](Replay/CursorProgress/ExternalReplayCursorProgressTests.SceneDispatch.cs) | xUnit `ExternalSeekTakesSceneSnapshotAndAdvanceDispatchesRangeWithoutReplayFrames` |
| New cursor bridge extension test files are included in the TypeScript project | [`unity-cursor-bridge/tests/testTypecheckDiscovery.test.ts`](../../../../Tools/foxglove-extensions/unity-cursor-bridge/tests/testTypecheckDiscovery.test.ts) | `npm run typecheck` and `npm test` in `Tools/foxglove-extensions/unity-cursor-bridge` |
| Older source-shape checks for the cursor endpoint, tick, extension and wiring | [`Runtime/Phase163_38Validation.cs`](../Runtime/Phase163_38Validation.cs) | `--phase163-38` (Structural source-shape checks) |

## Runtime validation layout

Phase 221 W2 layout-only moves group checks retained in the runtime runner by
product module. Each moved entry keeps its flag, aliases, order, category,
evidence and default selection in `Runtime/PhaseValidationRegistry.cs`, along
with its existing failure behavior. `--phase31` is the reference split.

- **Names.** An entry keeps its `Phase N` prefix and then says what it checks. For an entry that only reads source code, the description starts with `source constraints on` and does not claim a runtime measurement. At startup the registry rejects any new name that is only a phase number (`--phase164-59`).
- **Domain folders.** Organize checks retained in the runtime validation runner under `Runtime/<Module>/<Topic>Checks.cs`. `<Module>` is the production module name, such as `FoxRun`, `Mcap`, `Replay`, `Transport`, `Session`, `Sensors` or `Ros2`. Each file holds one `internal static class` with the same name as the file, and the name never starts with `Phase`. Use xUnit in `Tests/Unit/` for new pure behavior and unit tests.
- **Thin forwarder.** For a layout-only move, the old `PhaseNNValidation.cs` stays at its path and keeps its `Purpose:` header, its `.meta` GUID and its public `Validate()` method. `Validate()` keeps the original log lines and calls the domain checks in the original order, preserving the first failure and its message.
- **Move, do not rewrite.** A method body moves unchanged; only its access modifier and its class qualifier change. Each domain class keeps its own copy of the original `Check` helper and its message. Do not add source-text assertions.
- **Summaries.** Give each member that the move makes `internal` a one-line `/// <summary>` that says what the check guarantees. Then `--phase137g` reports no new summary gap. Moved code keeps any gap it already had.
- **Helpers.** A helper stays private to its class unless another domain class needs it. In that case only that helper becomes `internal`, and callers call it through its class name, for example `RecordingAndIntegrityChecks.BuildMinimalSummaryOnlyMcap()`. A non-private helper needs a name that no other test source uses.
- **Wiring.** `FoxgloveSdk.Tests.csproj` sets `EnableDefaultCompileItems` to false, so each new file needs one explicit `<Compile Include>`. Each new file and folder needs a Unity `.meta` with a new 32-hex GUID. When a `Decomposed/PhaseNN…` folder is removed, also remove its `phase_paths` entry from `Scripts/architecture/structure_guard_baseline.json`.
- **Order of work.** Start with files that have no source-text inventory rows and no path readers. A file that has them moves only after a separate, earlier PR adds its exact approval to `Scripts/validation/source_text_ratchet_replacements.json`.
- **Proof.** For every split, check the following:
  - each moved body is unchanged apart from its modifier and qualifier;
  - `Validate()` calls the same checks in the same order;
  - a failure injected in each new file fails the old flag at the injected check;
  - the old flag still passes;
  - `--phase137g` reports no more failures than on the base commit.

| Source (console) | Domain | xUnit class | Status | Notes |
|---|---|---|---|---|
| Phase140_17 | Lidar | `Sensors/LidarProfileAndPatternTests` | partial | Behavioral 140-17D/E only. Source-text checks (Slice/Contains on `.cs`) stay → Phase 3 Roslyn. |
| Phase134_8 | Mcap | `Mcap/McapLengthPrefixBoundsTests` | full | |
| Phase134_9 | Mcap | `Mcap/McapReaderIndexingTests` | full | |
| Phase10 | Mcap | `Mcap/McapRecordRoundtripTests` | full | Runtime flag retired. Tests decode chunk and recorder output and verify close is idempotent. |
| Phase24D | Mcap | `Mcap/McapMixedSchemaGuardTests` | full | Runtime flag retired. |
| Phase34 | Mcap | `Mcap/McapAttachmentAndSummaryCrcTests` | full | Runtime flag retired. |
| Phase37 | Mcap | `Mcap/McapDirectMessageRecordsTests` | full | Runtime flag retired. |
| Phase148 | Routing | `Routing/SinkChannelFilterTests` | partial | Pure per-sink channel filtering behavior is covered in xUnit with semantic test names. Filters are start-time/static routing policy: configure before `FoxgloveRuntime.Start`, stop before changing, and do not hot-swap during an active session. Console phase remains as a compatibility runner and registry check during Phase148. |
| Phase150 | Schemas | `Schemas/ProtoSchemaCatalogTests` | partial | Pure CLR-type protobuf catalog lookup behavior is covered in xUnit. Manager channel facade/source-shape and Unity-facing API boundaries stay in the console runner. |
| Phase179 | FoxRun native ROS2 subscriptions | `FoxRun/FoxRunEndpointResolverTests`, `FoxRun/FoxRunRos2BindingGenerationTests`, `FoxRun/FoxRunInboundTests`, `Ros2ForUnity/FoxRunRos2NativeSubscriptionAdapterTests` | partial | Pure provider, diagnostic, router coexistence, generated-binding, latest-wins, and optional-runtime behavior run in xUnit. Repository/CI wiring, public sample/Player builder shape, and Linux/Unity Editor/Player interoperability remain in the console runner or local manual matrix. |
| Phase36 | Transport | `Transport/TransportStatsSnapshotTests` | partial | Pure-logic 36A / 36B-1..6 migrated. Real-socket `TestDisconnectedClientDropsRetained` + `TestRuntimeAccessorLifecycle` stay in console (integration, handled later). |
| Phase7 | Protocol | `Protocol/ServiceAndCapabilityTests` | full | Runtime flag retired. Restart and handler checks start a real server on an ephemeral loopback port. |
| Phase6 | Protocol | `Protocol/ParameterAndServiceTests`, `Core/Session/FoxgloveSessionWireTests` | full | Runtime flag retired. Tests cover capabilities, parameter subscriptions, service routing, and timeout boundaries. |
| Phase40 | Sensors | `Sensors/CameraBackpressurePolicyTests` | partial | Runtime retains the Unity Editor inspector layout checks. |
| Phase67 | Protocol | `Core/Session/FoxgloveSessionWireTests` | partial | Runtime retains the Manager status facade and Unity logger routing source checks. |
| Phase140_21 | Harness | `Harness/LegacyPhaseOptimizationTests` | full | Source-shape and pure validator checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_22 | Harness | `Harness/LegacyPhaseOptimizationTests` | full | Source-shape checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_23 | Harness | `Harness/LegacyPhaseOptimizationTests` | full | Source-shape checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_24 | Harness | `Harness/LegacyPhaseOptimizationTests` | full | Source-shape and manifest-format checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_27 | Harness | `Harness/LegacyPhaseOptimizationTests` | full | Source-shape checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_64 | Harness | `Harness/SensorRos2OptimizationTests` | full | Source-shape and pure behavior checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_65 | Harness | `Harness/SensorRos2OptimizationTests` | full | Source-shape and pure behavior checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_66 | Harness | `Harness/SensorRos2OptimizationTests` | full | Source-shape and pure behavior checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_67 | Harness | `Harness/SensorRos2OptimizationTests` | full | Source-shape and pure behavior checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_68 | Harness | `Harness/GenerationEditorOptimizationTests` | full | Source-shape and pure API checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_69 | Harness | `Harness/GenerationEditorOptimizationTests` | full | Source-shape checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_70 | Harness | `Harness/GenerationEditorOptimizationTests` | full | Source-shape checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_71 | Harness | `Harness/GenerationEditorOptimizationTests` | full | Source-shape checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_72 | Harness | `Harness/GenerationEditorOptimizationTests` | full | Source-shape checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_73 | Harness | `Harness/GenerationEditorOptimizationTests` | full | Source-shape checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_74 | Harness | `Harness/SampleToolingOptimizationTests` | full | Source-shape checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_75 | Harness | `Harness/SampleToolingOptimizationTests` | full | Source-shape checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_76 | Harness | `Harness/SampleToolingOptimizationTests` | full | Source-shape checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_78 | Harness | `Harness/SampleToolingOptimizationTests` | full | Source-shape checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_79 | Harness | `Harness/SampleToolingOptimizationTests` | full | Source-shape checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_80 | Harness | `Harness/SampleToolingOptimizationTests` | full | Source-shape checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_81 | Harness | `Harness/SampleToolingOptimizationTests` | full | Source-shape checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_82 | Harness | `Harness/SampleToolingOptimizationTests` | full | Source-shape checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_83 | Harness | `Harness/R2fuGuardHelperOptimizationTests` | full | Source-shape checks migrated to Roslyn/xUnit; console checks removed in Phase 4. |
| Phase140_89 | Harness | `Harness/RuntimeValidationOptimizationTests` | full | Source-shape checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_90 | Harness | `Harness/RuntimeValidationOptimizationTests` | full | Source-shape checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_91 | Harness | `Harness/RuntimeValidationOptimizationTests` | full | Source-shape checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_92 | Harness | `Harness/RuntimeValidationOptimizationTests` | full | Source-shape checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_94 | Harness | `Harness/RuntimeValidationOptimizationTests` | full | Source-shape checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_95 | Harness | `Harness/RemoteTimelineOptimizationTests` | full | Source-shape checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_96 | Harness | `Harness/ConformancePerformanceOptimizationTests` | full | Source-shape and hygiene-scope checks migrated to Roslyn/xUnit; console checks removed in Phase 4. |

## Retired runtime flags

Phase 221 W3 retires redundant checks once equivalent coverage is verified and
any required Ratchet approval is on the trusted base. When all checks under a
flag can retire, remove the registry entry, implementation and runner wiring.
When a flag still serves an independent check, keep that entry and describe the
evidence it provides. The table records each retired flag's replacement and
any manual tool kept in the runner.

| Retired flag | Replacement | Kept in runner |
|---|---|---|
| `--phase1` | `Core/Session/FoxgloveSessionWireTests`, `Transport/ManagedWebSocketClientContractTests` | None |
| `--phase10` | `Mcap/McapRecordRoundtripTests` | None |
| `--phase134-34` | MCAP, WebSocket, and FoxRun behavior suites listed here for `--phase24d`, `--phase28`, `--phase33`, `--phase34`, and `--phase41` | None |
| `--phase138f` | `Sensors/ImuSamplingGridTests`, `Sensors/ImuSampleQueueTests` | None |
| `--phase2` | `Core/Session/FoxgloveSessionWireTests`, `Transport/ManagedWebSocketClientContractTests` | None |
| `--phase24d` | `Mcap/McapMixedSchemaGuardTests` | None |
| `--phase28` | `Transport/ManagedWebSocketClientContractTests` | None |
| `--phase3` | `Schemas/CoreSchemaWireMessageTests`, `Transport/ManagedWebSocketClientContractTests` | None |
| `--phase33` | `Transport/TransportStatsSnapshotTests`, `Transport/SegmentedDataFanoutTests` | None |
| `--phase34` | `Mcap/McapAttachmentAndSummaryCrcTests` | None |
| `--phase37` | `Mcap/McapDirectMessageRecordsTests` | None |
| `--phase4` | `Core/Session/FoxgloveSessionWireTests` | None |
| `--phase41` | `FoxRun/FoxRunChangePolicyTests` | None |
| `--phase5` | `Transport/PlaybackClockContractTests`, `Core/Session/FoxgloveSessionWireTests`, `Architecture/UnityDemoSamplesAssetsTests` | None |
| `--phase6` | `Protocol/ParameterAndServiceTests`, `Core/Session/FoxgloveSessionWireTests` | None |
| `--phase65` | `Core/Session/FoxgloveSessionWireTests` | None |
| `--phase68` | `Mcap/McapIndexedReaderQueryTests`, `Mcap/McapIndexedReaderLifecycleTests` | `--phase68-indexed-reader-smoke` |
| `--phase7` | `Protocol/ServiceAndCapabilityTests` | None |
| `--phase8` | `Core/Session/FoxgloveSessionWireTests` | None |
| `--phase9` | `Core/FoxgloveAssetRegistryTests`, `Core/Session/FoxgloveSessionWireTests`, `Transport/PlaybackClockContractTests` | None |

## Deferred (not yet migrated)

- **Real-socket / integration** (stay in console for now): the two Phase36 socket checks above.
- **Source-text / structural** (→ Roslyn, Phase 3): the `source` bucket from the
  Phase 0 triage manifest.
- **Repo hygiene / file existence** (stay in console permanently): the `hygiene`
  bucket.

## Phase 5 Audit

- CI runs both the runtime validation runner and the xUnit unit test project.
- Fully migrated Phase140B rows above now have xUnit coverage plus removal guards
  that assert their old console entries are absent.
- Partial rows keep their remaining console coverage until their unmigrated
  socket, source-shape, or hygiene checks have an equivalent target.
- The runtime runner covers repository hygiene, Unity/ROS2/Foxglove Desktop
  acceptance, and integration or other remaining checks that still need the runner.
