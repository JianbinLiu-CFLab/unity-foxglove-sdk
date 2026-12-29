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
Every entry name describes what it checks. All legacy registry entries are retired in Plan 243 W4f; remaining manual CLI tools are scheduled for W5.
Run one xUnit test with
`dotnet test Packages/dev.unity2foxglove.sdk/Tests/Unit/FoxgloveSdk.UnitTests.csproj --filter "FullyQualifiedName~<TestName>"`.

| Feature | Where it is checked | How to run |
|---|---|---|
| Terun source generator output | [`Unit/Terun/SourceGeneratorEmissionTests.cs`](Terun/SourceGeneratorEmissionTests.cs) | xUnit `SourceGeneratorEmissionTests` |
| MCAP CRC32, malformed input, recorder stream ownership and close | [`Unit/Mcap/McapIntegrityAndOwnershipTests.cs`](Mcap/McapIntegrityAndOwnershipTests.cs) | xUnit `McapIntegrityAndOwnershipTests` |
| MCAP replay load of unfinalized files and stream release | [`Unit/Mcap/McapIntegrityAndOwnershipTests.cs`](Mcap/McapIntegrityAndOwnershipTests.cs) | xUnit `ReplayRejectsUnfinalizedFileAndDisposesPreviousStreamOnReload` |
| A retired replay cursor HTTP worker cannot overwrite a newer cursor | [`Unit/Replay/UnityReplayCursorEndpointGenerationTests.cs`](Replay/UnityReplayCursorEndpointGenerationTests.cs) | xUnit `RetiredGenerationCannotOverwriteNewerCursor` |
| A cursor seek takes a scene snapshot; an advance dispatches a range | [`Unit/Replay/CursorProgress/ExternalReplayCursorProgressTests.SceneDispatch.cs`](Replay/CursorProgress/ExternalReplayCursorProgressTests.SceneDispatch.cs) | xUnit `ExternalSeekTakesSceneSnapshotAndAdvanceDispatchesRangeWithoutReplayFrames` |
| New cursor bridge extension test files are included in the TypeScript project | [`unity-cursor-bridge/tests/testTypecheckDiscovery.test.ts`](../../../../Tools/foxglove-extensions/unity-cursor-bridge/tests/testTypecheckDiscovery.test.ts) | `npm run typecheck` and `npm test` in `Tools/foxglove-extensions/unity-cursor-bridge` |
| Older source-shape checks for the cursor endpoint, tick, extension and wiring | Retired in Plan 243 W3d-1 (`--phase163-38`) | xUnit harness contracts |

## Runtime validation layout

Phase 221 W2 layout-only moves group checks retained in the runtime runner by
product module. Each moved entry keeps its flag, aliases, order, category,
evidence and default selection in `Runtime/PhaseValidationRegistry.cs`, along
with its existing failure behavior. Earlier `--phase31` (retired in Plan 243 W3d-2, PR `#1263`) established the reference split.

- **Names.** An entry keeps its `Phase N` prefix and then says what it checks. For an entry that only reads source code, the description starts with `source constraints on` and does not claim a runtime measurement. At startup the registry rejects any new name that is only a phase number (`--phase164-59`).
- **Domain folders.** Organize checks retained in the runtime validation runner under `Runtime/<Module>/<Topic>Checks.cs`. `<Module>` is the production module name, such as `Terun`, `Mcap`, `Replay`, `Transport`, `Session`, `Sensors` or `Ros2`. Each file holds one `internal static class` with the same name as the file, and the name never starts with `Phase`. Use xUnit in `Tests/Unit/` for new pure behavior and unit tests.
- **Thin forwarder.** For a layout-only move, the old `PhaseNNValidation.cs` stays at its path and keeps its `Purpose:` header, its `.meta` GUID and its public `Validate()` method. `Validate()` keeps the original log lines and calls the domain checks in the original order, preserving the first failure and its message.
- **Move, do not rewrite.** A method body moves unchanged; only its access modifier and its class qualifier change. Each domain class keeps its own copy of the original `Check` helper and its message. Do not add source-text assertions.
- **Summaries.** Give each member that the move makes `internal` a one-line `/// <summary>` that says what the check guarantees. Moved code keeps any gap it already had.
- **Helpers.** A helper stays private to its class unless another domain class needs it. In that case only that helper becomes `internal`, and callers call it through its class name, for example `RecordingAndIntegrityChecks.BuildMinimalSummaryOnlyMcap()`. A non-private helper needs a name that no other test source uses.
- **Wiring.** `FoxgloveSdk.Tests.csproj` sets `EnableDefaultCompileItems` to false, so each new file needs one explicit `<Compile Include>`. Each new file and folder needs a Unity `.meta` with a new 32-hex GUID. When a `Decomposed/PhaseNN…` folder is removed, also remove its `phase_paths` entry from `Scripts/architecture/structure_guard_baseline.json`.
- **Order of work.** Moves and migrations land in one PR. Keep `NoSourceTextAssertionsContractTests` green by lowering or removing legacy allowlist entries in the same PR whenever source-text assertions are removed, and register required replacement tests in `Scripts/validation/required_behavior_runs.json`.
- **Proof.** For every split, check the following:
  - each moved body is unchanged apart from its modifier and qualifier;
  - `Validate()` calls the same checks in the same order;
  - a failure injected in each new file fails the old flag at the injected check;
  - the old flag still passes.

| Source (console) | Domain | xUnit class | Status | Notes |
|---|---|---|---|---|
| Phase140_17 | Lidar | `Sensors/LidarProfileAndPatternTests` | partial | Behavioral 140-17D/E only. Source-text checks (Slice/Contains on `.cs`) stay → Phase 3 Roslyn. |
| Phase134_8 | Mcap | `Mcap/McapLengthPrefixBoundsTests` | full | |
| Phase134_9 | Mcap | `Mcap/McapReaderIndexingTests` | full | |
| Phase10 | Mcap | `Mcap/McapRecordRoundtripTests` | full | Runtime flag retired. Links shared `McapRecordReader` helper. Chunk message, multi-message, dual-write and close checks carry the full console assertions. |
| Phase11 | Mcap | `Mcap/McapReaderAndReplayLoadTests` | full | Runtime flag retired. |
| Phase12 | Mcap | `Mcap/McapCompressionAndSessionMetadataTests` | full | Runtime flag retired. |
| Phase163_7 | Mcap | `Mcap/McapAmendmentWriterBackupTests`, `Mcap/McapSpecComplianceTests`, `Mcap/RecordingConfigurationSnapshotTests`, `Mcap/RecordingControllerLifecycleTests` | full | Runtime flag retired. The file-open test calls `Enable` reentrantly on the attach thread after path selection and verifies that the path, compression and both recorded coordinate modes come from the initial snapshot. The two-thread test signals task start before calling `Enable` and checks the original recording's input coordinate mode after both calls finish. In production, `Enable` and attach share the lifecycle lock. Accepted gap: 163-7F redundant `SetRecorder(null)` in Stop (no observable difference). See #902. |
| Phase163_9 | Mcap | `Mcap/McapWriterRecordEncodingTests`, `Mcap/McapSpecComplianceTests` | full | Runtime flag retired. Accepted gaps: 163-9F recovery gate for a stream that stops seeking after construction; 163-9E restore failure after a failed promotion. See #902. |
| Phase164_7 | Mcap | `Mcap/McapWriterAllocationTests`, `Mcap/McapWriterRecordEncodingTests`, `Mcap/RecordingConfigurationSnapshotTests` | full | Runtime flag retired. |
| Phase164_9 | Mcap | `Mcap/McapWriterAllocationTests`, `Mcap/McapWriterRecordEncodingTests`, `Mcap/McapSpecComplianceTests` | full | Runtime flag retired. Disposal tests verify that `Dispose()` releases both the recorder-owned zstd compressor and the retained managed output buffer after a normal final chunk write and after a recovered write failure. |
| Phase119 | Mcap | `Mcap/RemoteMcapPrototypeContractTests` | full | Runtime flag retired. |
| Phase149A | Mcap | `Mcap/McapIndexedReaderLazyTraversalTests`, `Mcap/McapDataLoaderLazyTraversalTests` | full | Runtime flag retired. |
| Phase24D | Mcap | `Mcap/McapMixedSchemaGuardTests` | full | Runtime flag retired. |
| Phase34 | Mcap | `Mcap/McapAttachmentAndSummaryCrcTests` | full | Runtime flag retired. |
| Phase37 | Mcap | `Mcap/McapDirectMessageRecordsTests` | full | Runtime flag retired. |
| Phase148 | Routing | `Routing/SinkChannelFilterTests` | full | Pure per-sink channel filtering behavior is covered in xUnit with semantic test names. Filters are start-time/static routing policy: configure before `FoxgloveRuntime.Start`, stop before changing, and do not hot-swap during an active session. |
| Phase150 | Schemas | `Schemas/ProtoSchemaCatalogTests` | partial | Pure CLR-type protobuf catalog lookup behavior is covered in xUnit. Manager channel facade/source-shape and Unity-facing API boundaries stay in the console runner. |
| Phase179 | Terun native ROS2 subscriptions | `Terun/TerunInboundTests`, `Ros2ForUnity/TerunRos2NativeSubscriptionAdapterTests` | partial | Pure provider, diagnostic, router coexistence, generated-binding, latest-wins, and optional-runtime behavior run in xUnit. Repository/CI wiring, public sample/Player builder shape, and Linux/Unity Editor/Player interoperability remain in the console runner or local manual matrix. |
| Phase36 | Transport | `Transport/TransportStatsSnapshotTests` | full | Runtime flag retired in Plan 243 W4a-1. |
| Phase7 | Protocol | `Protocol/ServiceAndCapabilityTests` | full | Runtime flag retired. Capabilities, logger, service registry/call, param subscription and time-frame checks, plus the Stop/Start parameter survival and handler delegate checks on an injected fake transport. |
| Phase6 | Protocol | `Protocol/ParameterAndServiceTests`, `Core/Session/FoxgloveSessionWireTests` | full | Runtime flag retired. Tests cover capabilities, parameter subscriptions, service routing, and timeout boundaries. |
| Phase40 | Sensors | `Sensors/CameraBackpressurePolicyTests` | partial | Runtime retains the Unity Editor inspector layout checks. |
| Phase67 | Protocol | `Core/Session/FoxgloveSessionWireTests`, PlayMode `ManagerStatusFacadeTests` | full | Runtime flag retired in Plan 243 W3c. |
| Phase134_35 | Mcap | | runtime | Checks the runtime MCAP test parser's own record, channel and chunk limits and the `Scripts/mcap/McapInspector.cs` limits. |
| Phase144 | Transport | `Transport/WebSocketFrameAndQueueEdgeTests`, `Transport/WebSocketSecurityAndTlsTests`, `Core/Session/SessionHardeningAndRoutingTests` | full | Runtime flag retired in Plan 243 W4a-2. |
| Phase140_21 | Harness | `Harness/LegacyPhaseOptimizationTests` | full | Source-shape and pure validator checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_22 | Harness | none | retired | The remaining xUnit checks only read old test sources and were deleted. |
| Phase140_23 | Harness | none | retired | The remaining xUnit checks only read old test sources and were deleted. |
| Phase140_24 | Harness | `Harness/LegacyPhaseOptimizationTests` | full | Source-shape and manifest-format checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_27 | Harness | `Harness/LegacyPhaseOptimizationTests` | full | Source-shape checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_64 | Harness | `Harness/SensorRos2OptimizationTests` | full | Source-shape and pure behavior checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_65 | Harness | `Harness/SensorRos2OptimizationTests` | full | Source-shape and pure behavior checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_66 | Harness | `Harness/SensorRos2OptimizationTests` | full | Source-shape and pure behavior checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_67 | Harness | `Harness/SensorRos2OptimizationTests` | full | Source-shape and pure behavior checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_68 | Harness | `Harness/GenerationEditorOptimizationTests` | full | Source-shape and pure API checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_69 | Harness | none | retired | The remaining xUnit checks only read old test sources and were deleted. |
| Phase140_70 | Harness | none | retired | The remaining xUnit checks only read old test sources and were deleted. |
| Phase140_71 | Harness | `Harness/GenerationEditorOptimizationTests` | full | Source-shape checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_72 | Harness | `Harness/GenerationEditorOptimizationTests` | full | Source-shape checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_73 | Harness | none | retired | The remaining xUnit checks only read old test sources and were deleted. |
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
| Phase140_90 | Harness | none | retired | The remaining xUnit checks only read old test sources and were deleted. |
| Phase140_91 | Harness | none | retired | The remaining xUnit checks only read old test sources and were deleted. |
| Phase140_92 | Harness | none | retired | The remaining xUnit checks only read old test sources and were deleted. |
| Phase140_94 | Harness | `Harness/RuntimeValidationOptimizationTests` | full | Source-shape checks migrated to xUnit; console checks removed in Phase 4. |
| Phase140_95 | Harness | `Harness/UnitPublisherTimelineEvidenceAndClosureContractsTests` | full | Covers the cursor bridge render loop. The checks that only read old test sources were deleted. |
| Phase140_96 | Harness | `Harness/ConformancePerformanceOptimizationTests` | full | Source-shape and hygiene-scope checks migrated to Roslyn/xUnit; console checks removed in Phase 4. |

## Moving checks to xUnit

Plan 221 batch A is the reference for moving runtime behavior to xUnit.

- **Place.** Put the tests in `Tests/Unit/<Domain>/<Feature>Tests.cs`. Tests of another package's code go to that package's unit project, for example ROS2 CDR builders to `dev.unity2foxglove.ros2bridge/Tests/Unit/`. Name the class after the feature, not the phase. One runtime type may split into several classes when it covers unrelated features.
- **Shape.** Use namespace `Unity.FoxgloveSDK.UnitTests.<Domain>`. In `Protocol/` and `Schemas/` use `Unity.FoxgloveSDK.UnitTests`, as the existing files there do, because a `.Protocol` or `.Schemas` segment hides the product namespace of the same name. Declare a `public sealed class` with `[Trait("Domain", "<Domain>")]` and a one-line `/// <summary>`, and give the file a Unity `.meta`.
- **Port.** Each old check method becomes one `[Fact]`, named without its `Test` or `Verify` prefix. `Check(condition, message)` becomes `Assert.True(condition, message)` with the same message. Drop pass counters, console output and `Validate()`. Fixtures and nested fakes keep their bodies and names, and helpers stay `private`.
- **Already covered.** When an existing xUnit test has the same setup, input, observation and failure, delete the runtime check. When the existing test is weaker, copy the missing assertions into it.
- **Source-text sub-checks.** Replace them with behavior, such as a call, a thrown exception or a compile-time typed read, or drop them with a reason listed below. Never move a source-text assertion into xUnit.
- **Retire.** Remove the registry entry, the runtime file and its `Decomposed/` partials with their `.meta`, the `Compile Include`, any allowlist entry in `NoSourceTextAssertionsContractTests`, and the stale `phase_paths` in `structure_guard_baseline.json`. Update the external callers of the flag. Keep any manual tool on its flag under `Runtime/<Module>/`.
- **Stay in the runner.** A check stays when it needs Unity, ROS2 or Foxglove Desktop, or only reads source.

## Retired runtime flags

Phase 221 W3 retires redundant checks once equivalent coverage is verified. When all checks under a
flag can retire, remove the registry entry, implementation and runner wiring.
When a flag still serves an independent check, keep that entry and describe the
evidence it provides. The table records each retired flag's replacement and
any manual tool kept in the runner.

| Retired flag | Replacement | Kept in runner |
|---|---|---|
| `--phase1` | `Core/Session/FoxgloveSessionWireTests`, `Transport/ManagedWebSocketClientContractTests` | |
| `--phase2` | `Core/Session/FoxgloveSessionWireTests`, `Transport/ManagedWebSocketClientContractTests` | |
| `--phase3` | `Schemas/CoreSchemaWireMessageTests`, `Transport/ManagedWebSocketClientContractTests` | |
| `--phase4` | `Core/Session/FoxgloveSessionWireTests` | |
| `--phase5` | `Core/RuntimeClockAndLifecycleTests`, `Core/PackageLinkXmlTests` | |
| `--phase6` | `Protocol/ParameterAndServiceTests`, `Core/Session/FoxgloveSessionWireTests` | |
| `--phase7` | `Protocol/ServiceAndCapabilityTests` | |
| `--phase8` | `Protocol/ConnectionGraphAndClientPublishTests` | |
| `--phase9` | `Core/FoxgloveAssetRegistryTests`, `Core/Session/FoxgloveSessionWireTests`, `Transport/PlaybackClockContractTests` | |
| `--phase10` | `Mcap/McapRecordRoundtripTests` | |
| `--phase11` | `Mcap/McapReaderAndReplayLoadTests` | |
| `--phase12` | `Mcap/McapCompressionAndSessionMetadataTests` | |
| `--phase14` | `Terun/TerunAttributeTests` | |
| `--phase24d` | `Mcap/McapMixedSchemaGuardTests` | |
| `--phase28` | `Transport/ManagedWebSocketClientContractTests` | |
| `--phase33` | `Transport/TransportStatsSnapshotTests`, `Transport/SegmentedDataFanoutTests` | |
| `--phase34` | `Mcap/McapAttachmentAndSummaryCrcTests` | |
| `--phase37` | `Mcap/McapDirectMessageRecordsTests` | |
| `--phase41` | `Terun/TerunChangePolicyTests` | |
| `--phase44` | `Schemas/OfficialProtobufSchemaCoverageTests` | `all-schemas-mcap` in [`Tools/terun_dev_cli/TerunDevCli.csproj`](../../../../Tools/terun_dev_cli/TerunDevCli.csproj) |
| `--phase48` | `Sensors/CameraCompressedImageBuilderTests` | |
| `--phase49` | `Sensors/SensorMessageBuilderTests` | |
| `--phase65` | `Core/Session/FoxgloveSessionWireTests` | |
| `--phase119` | `Mcap/RemoteMcapPrototypeContractTests` | |
| `--phase85` | `Harness/LegacyTransportCadenceFfmpegAndBridgeNeutralityContractsTests` | |
| `--phase134-7` | `Protocol/PlaybackControlRequestBoundsTests`, `Core/InputValidationPolicyTests` | |
| `--phase134-8` | `Mcap/McapLengthPrefixBoundsTests` | |
| `--phase134-9` | `Mcap/McapReaderIndexingTests` | |
| `--phase134-10` | `Replay/McapDataLoaderQueryBudgetTests` | |
| `--phase134-11` | `Schemas/SchemaDescriptorImmutabilityTests`; `Core/RuntimeClockAndLifecycleTests.UnixAnchorPreservesSubMillisecondTicks`; the SceneUpdate CDR guard is in ros2bridge `Schemas/Ros2CdrSchemaHelperTests` | |
| `--phase134-13` | `Sensors/VideoFrameGeometryContractTests`, `Sensors/VideoEncoderConcurrencyContractTests`, `Sensors/CameraReadbackRetirementTests` | |
| `--phase134-15` | ros2bridge `Schemas/Ros2CdrSchemaHelperTests` | |
| `--phase134-22` | `Harness/BundledRosTimeSourceTests`, `Harness/BundledRosWrapperTests` | |
| `--phase134-34` | MCAP, WebSocket, and Terun behavior suites listed here for `--phase24d`, `--phase28`, `--phase33`, `--phase34`, and `--phase41` | |
| `--phase137g` | none; it reported style gaps | |
| `--phase138d` | `Sensors/ImuSchemaRegistrationTests` | |
| `--phase138f` | `Sensors/ImuSamplingGridTests`, `Sensors/ImuSampleQueueTests` | |
| `--phase140-6` | `Transport/PlaybackClockContractTests`, `Harness/SessionReplayAndTransportSecurityContractsTests` | |
| `--phase140-10` | `Replay/Plan230McapReplayContractBehaviorTests`, `Replay/ReplayControllerLifecycleTests` | |
| `--phase146a` | `Harness/EditorInspectorAndPanelStructuralContractTests`, `Harness/R2fuRuntimeSelectionAndLifecycleStructuralContractTests`, `Harness/DataTransportInspectorAndReplayAdapterContractsTests` | |
| `--phase147` | `Terun/GeneratedSourceLiteralTests` | |
| `--phase148` | `Routing/SinkChannelFilterTests` | |
| `--phase149a` | `Mcap/McapIndexedReaderLazyTraversalTests`, `Mcap/McapDataLoaderLazyTraversalTests` | |
| `--phase149c` | `Mcap/McapPrivateRecordTests` | |
| `--phase163-4` | `Core/ParameterGraphAndCadenceBehaviorTests`, `Core/ChannelRegistryOwnershipTests`, `Core/FoxgloveAssetRegistryTests`, `Terun/SessionRegistryBehaviorTests` | |
| `--phase163-7` | `Mcap/McapAmendmentWriterBackupTests`, `Mcap/McapSpecComplianceTests`, `Mcap/RecordingConfigurationSnapshotTests`, `Mcap/RecordingControllerLifecycleTests` | |
| `--phase163-9` | `Mcap/McapWriterRecordEncodingTests`, `Mcap/McapSpecComplianceTests` | |
| `--phase163-19` | ros2bridge `Schemas/Ros2CdrSchemaHelperTests`; `Harness/SchemaCatalogAndCdrGeneratorReviewContractsTests` | |
| `--phase163-36` | `Harness/R2fuActiveSelectorLyricalAndDemoSceneClosureContractsTests` | |
| `--phase163-47` | `Harness/McapReplayRemoteAndDecodeRegistryContractsTests`, `Harness/ProfilerTerunEmitterAndHarnessHygieneContractsTests` | |
| `--phase163-48` | `Harness/RuntimeHarnessAndValidationCacheContractsTests`, `Harness/ProfilerTerunEmitterAndHarnessHygieneContractsTests` | |
| `--phase163-49` | `Harness/ProfilerTerunEmitterAndHarnessHygieneContractsTests` | |
| `--phase163-50` | `Harness/ProfilerTerunEmitterAndHarnessHygieneContractsTests` | |
| `--phase163-51` | `Harness/HarnessCdrTimelineAndDataLoaderStructuralContractTests`, `Harness/ProfilerTerunEmitterAndHarnessHygieneContractsTests` | |
| `--phase163-53` | none; it only checked the registry entries of `--phase137g` and itself | |
| `--phase163-55` | `Harness/HarnessCdrTimelineAndDataLoaderStructuralContractTests`, `Harness/ProfilerTerunEmitterAndHarnessHygieneContractsTests` | |
| `--phase164-7` | `Mcap/McapWriterAllocationTests`, `Mcap/McapWriterRecordEncodingTests`, `Mcap/RecordingConfigurationSnapshotTests` | |
| `--phase164-9` | `Mcap/McapWriterAllocationTests`, `Mcap/McapWriterRecordEncodingTests`, `Mcap/McapSpecComplianceTests` | |
| `--phase17` | `Scripts/package/validate_unity_package.py` (`check_sample_hygiene_and_layout`), `Scripts/samples/sync_full_demo.py --mode validate`, `Architecture/UnityDemoSamplesAssetsTests` | |
| `--phase67` | PlayMode `ManagerStatusFacadeTests`, `Core/Session/FoxgloveSessionWireTests` | |
| `--phase71`, `--phase134-24`, `--phase145`, `--phase163-2`, `--phase163-14`, `--phase163-25`, `--phase163-26` | none; empty shells retired in Plan 243 W3c | |
| `--phase137e` | `Harness/EditorSplitAndValidationRobustnessStructuralContractTests.FoxgloveManagerEditorSplitContracts` | |
| `--phase140h` | PlayMode `ManagerPublishCadenceTests` | |
| `--phase164-36` | `Harness/TerunArtifactsScenesAndUnityAssetsContractsTests.UnityProjectSettingsAndSmokeSceneAssetContractsHold` | |
| Plan 243 W3d-1 (24 empty/self-registry read-only flags) | Retired; see `build/plan243/ledger.csv` | |
| Plan 243 W3d-2 (20 remaining read-only flags incl. `--phase31`) | `Terun/SourceGeneratorEmissionTests`, `Mcap/McapIntegrityAndOwnershipTests`, `test_validate_unity_package.py` (`test_tracked_files_exclude_openh264_draco_and_ffmpeg_installers`), `PublisherProcessAndAdapterSampleStructuralContractTests`; see `build/plan243/ledger.csv` | |
| Plan 243 W3a–W3b-2 (60 read-only flags, #1252, #1253, #1259) | See `build/plan243/ledger.csv` and PRs #1252, #1253, #1259 for per-check mappings | |
| `--phase36`, `--phase52`, `--phase54`, `--phase73`, `--phase163-5`, `--phase164-13` | `Transport/TransportStatsSnapshotTests`, `Transport/WebSocketSecurityAndTlsTests`, `Transport/WebSocketFrameAndQueueEdgeTests`, `Protocol/SessionProtocolHardeningTests`, `Core/Session/SubscriptionRegistrySharedChannelDemandTests`, `Protocol/BinaryEncodingStrictnessTests` | Retired in Plan 243 W4a-1 (`--phase163-5` AST checks superseded by existing behavioral tests) |
| `--phase134-2`, `--phase134-6`, `--phase144`, `--phase163-6`, `--phase138c2`, `--phase140-2`, `--phase140-7` | `Core/Session/SessionHardeningAndRoutingTests`, `Core/RuntimeUtilitiesEdgeTests`, `Transport/WebSocketFrameAndQueueEdgeTests`, `Transport/WebSocketSecurityAndTlsTests`, `Protocol/BinaryEncodingStrictnessTests` | Retired in Plan 243 W4a-2 |
| `--phase13`, `--phase32`, `--phase55`, `--phase114`, `--phase115d`, `--phase115g`, `--phase137b`, `--phase137d` | `Replay/ReplayPipelineAndArbitrationTests`, `Mcap/McapProtobufAndMetadataTests` | Retired in Plan 243 W4b-1 |

`--phase68` was retired to `Tests/Unit/Mcap/McapIndexedReaderAndHardeningTests.cs` in Plan 243 W4b-3; the manual `indexed-reader-smoke` CLI moved to [`Tools/terun_dev_cli/Commands/ExternalMcapIndexedReaderSmoke.cs`](../../../../Tools/terun_dev_cli/Commands/ExternalMcapIndexedReaderSmoke.cs) in W5-1.

Checks that were not carried over:
- 134-11D-1 and 134-15H-4 asserted comment text. `DefaultRegistryClonesRawContentOnRegister` and the 134-15H-1..3 writer checks cover the behavior.
- 134-15A-3 read the source of the runtime test helper `Ros2CdrTestReader`, not product code.
- 134-15D-8 read whether the schema-name source references builder constants; 134-15D-1..7 assert the values.
- Phase5 `Assets/link.xml` absence is already asserted by `Harness/Phase173109ReviewTests.TerunGeneratedLinkXmlIsIgnoredAndDemoLinkCopyIsRemoved`.
- 147-14 and the Phase148 and Phase149C registry checks asserted their own registry entries.
- Plan 243 W1 deleted the xUnit tests that only read old test sources: the guards that a retired console file, flag and compile entry stay absent, the registry wiring tests, and the syntax checks of the runner and of single `Phase*Validation.cs` files. `ContractFoundationSelfTests.RuntimeValidationRegistryOnlyShrinks` now blocks new registry entries.
- 163-19E compared the generated serializer path and its module comment. The path was that of the SDK package before the Bridge moved out, and the Bridge test project compiles the files at the new path.
- 163-36D-1 compared the Unity Cloud `projectName`, which must match the name of the cloud project.
- 163-4H registered two services with one name. The registry now rejects that, and `ServiceRegistryStoresAndReturnsDescriptorCopies` asserts it.

Checks replaced by behavior: 134-11I-2 reads each primitive list through its concrete type; 134-11J-1 and 134-15G-1..3 serialize unsupported SceneUpdate primitives, an out-of-range deletion type and an unmapped point-cloud field type. 134-10L-1 now fails the test that leaves its temporary MCAP behind.

## Deferred (not yet migrated)

- **Real-socket / integration** (stay in console for now): the two Phase36 socket checks above.
- **Source-text / structural** (→ Roslyn, Phase 3): the `source` bucket from the
  Phase 0 triage manifest.
- **Repo hygiene / file existence** (stay in console permanently): the `hygiene`
  bucket.

## Phase 5 Audit

- CI runs both the runtime validation runner and the xUnit unit test project.
- Fully migrated Phase140B rows above now have xUnit coverage.
- Partial rows keep their remaining console coverage until their unmigrated
  socket, source-shape, or hygiene checks have an equivalent target.
- The runtime runner covers repository hygiene, Unity/ROS2/Foxglove Desktop
  acceptance, and integration or other remaining checks that still need the runner.
