# Test Migration Tracker (Phase 140B)

Maps console validation phases (`Tests/Runtime/Phase*Validation.cs`) to their
xUnit equivalents under `Tests/Unit/`. Behavioral checks move to xUnit; real
socket/integration and source-text/structural checks stay in the console runner
for now (the latter migrate to Roslyn syntax-tree tests in Phase 3).

**Console checks for rows marked `full` are deleted after Phase 4
reconciliation**, once equivalent xUnit (or Roslyn-backed xUnit) coverage exists.
Rows marked `partial` keep their remaining console coverage.

Status: `full` = whole file's behavioral checks migrated; `partial` = only a
subset migrated (remainder noted).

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

The runtime checks are being regrouped by product module instead of by phase number. The CLI stays the same: every flag, alias, order, category, evidence tag, default selection and failure keeps its registration in `Runtime/PhaseValidationRegistry.cs`. `--phase31` is the reference split.

- **Names.** An entry keeps its `Phase N` prefix and then says what it checks. For an entry that only reads source code, the description starts with `source constraints on` and does not claim a runtime measurement. At startup the registry rejects any new name that is only a phase number (`--phase164-59`).
- **Domain folders.** Organize checks retained in the runtime validation runner under `Runtime/<Module>/<Topic>Checks.cs`. `<Module>` is the production module name, such as `FoxRun`, `Mcap`, `Replay`, `Transport`, `Session`, `Sensors` or `Ros2`. Each file holds one `internal static class` with the same name as the file, and the name never starts with `Phase`. Use xUnit in `Tests/Unit/` for new pure behavior and unit tests.
- **Thin forwarder.** The old `PhaseNNValidation.cs` stays at its path and keeps its `Purpose:` header, its `.meta` GUID and its public `Validate()` method. `Validate()` keeps the original log lines and calls the domain checks in the original order, so the first failure and its message do not change.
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
| Phase10 | Mcap | `Mcap/McapRecordRoundtripTests` | full | Links shared `McapRecordReader` helper. Chunk message, multi-message, dual-write and close checks carry the full console assertions. |
| Phase24D | Mcap | `Mcap/McapMixedSchemaGuardTests` | full | |
| Phase34 | Mcap | `Mcap/McapAttachmentAndSummaryCrcTests` | full | |
| Phase37 | Mcap | `Mcap/McapDirectMessageRecordsTests` | full | |
| Phase148 | Routing | `Routing/SinkChannelFilterTests` | full | Pure per-sink channel filtering behavior is covered in xUnit with semantic test names. Filters are start-time/static routing policy: configure before `FoxgloveRuntime.Start`, stop before changing, and do not hot-swap during an active session. |
| Phase150 | Schemas | `Schemas/ProtoSchemaCatalogTests` | partial | Pure CLR-type protobuf catalog lookup behavior is covered in xUnit. Manager channel facade/source-shape and Unity-facing API boundaries stay in the console runner. |
| Phase179 | FoxRun native ROS2 subscriptions | `FoxRun/FoxRunEndpointResolverTests`, `FoxRun/FoxRunRos2BindingGenerationTests`, `FoxRun/FoxRunInboundTests`, `Ros2ForUnity/FoxRunRos2NativeSubscriptionAdapterTests` | partial | Pure provider, diagnostic, router coexistence, generated-binding, latest-wins, and optional-runtime behavior run in xUnit. Repository/CI wiring, public sample/Player builder shape, and Linux/Unity Editor/Player interoperability remain in the console runner or local manual matrix. |
| Phase36 | Transport | `Transport/TransportStatsSnapshotTests` | partial | Pure-logic 36A / 36B-1..6 migrated. Real-socket `TestDisconnectedClientDropsRetained` + `TestRuntimeAccessorLifecycle` stay in console (integration, handled later). |
| Phase7 | Protocol | `Protocol/ServiceAndCapabilityTests` | full | Capabilities, logger, service registry/call, param subscription and time-frame checks, plus the Stop/Start parameter survival and handler delegate checks on an injected fake transport. |
| Phase6 | Protocol | `Protocol/ParameterAndServiceTests` | full | All checks are fake-transport pure logic (capabilities, parameter store/subscriptions, service advertise, binary codec, call timeout/sweep). |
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

## Moving checks to xUnit

A runtime check that observes behavior in process moves to xUnit, and its flag is retired. Plan 221 batch A is the reference.

- **Place.** Put the tests in `Tests/Unit/<Domain>/<Feature>Tests.cs`. Tests of another package's code go to that package's unit project, for example ROS2 CDR builders to `dev.unity2foxglove.ros2bridge/Tests/Unit/`. Name the class after the feature, not the phase. One runtime type may split into several classes when it covers unrelated features.
- **Shape.** Use namespace `Unity.FoxgloveSDK.UnitTests.<Domain>`. In `Protocol/` and `Schemas/` use `Unity.FoxgloveSDK.UnitTests`, as the existing files there do, because a `.Protocol` or `.Schemas` segment hides the product namespace of the same name. Declare a `public sealed class` with `[Trait("Domain", "<Domain>")]` and a one-line `/// <summary>`, and give the file a Unity `.meta`.
- **Port.** Each old check method becomes one `[Fact]`, named without its `Test` or `Verify` prefix. `Check(condition, message)` becomes `Assert.True(condition, message)` with the same message. Drop pass counters, console output and `Validate()`. Fixtures and nested fakes keep their bodies and names, and helpers stay `private`. Write a lambda instead of a method group, so that `source_text_delegate_targets.tsv` gains no rows.
- **Already covered.** When an existing xUnit test has the same setup, input, observation and failure, delete the runtime check. When the existing test is weaker, copy the missing assertions into it.
- **Source-text sub-checks.** Replace them with behavior, such as a call, a thrown exception or a compile-time typed read, or drop them with a reason listed below. Never move a source-text assertion into xUnit.
- **Retire.** Remove the registry entry, the runtime file and its `Decomposed/` partials with their `.meta`, the `Compile Include`, the delegate manifest rows, and the stale `phase_paths` in `structure_guard_baseline.json`. Update the external callers of the flag. Keep any manual tool on its flag under `Runtime/<Module>/`.
- **Stay in the runner.** A check stays when it has a path reader whose change needs a ratchet approval, needs Unity, ROS2 or Foxglove Desktop, or only reads source.

## Retired runtime flags

| Retired flag | Replacement | Kept in runner |
|---|---|---|
| `--phase14` | `FoxRun/FoxRunAttributeTests` | |
| `--phase44` | `Schemas/OfficialProtobufSchemaCoverageTests` | `--phase44-all-schemas-mcap` tool in [`Runtime/Schemas/AllSchemasMcapGenerator.cs`](../Runtime/Schemas/AllSchemasMcapGenerator.cs) |
| `--phase48` | `Sensors/CameraCompressedImageBuilderTests` | |
| `--phase49` | `Sensors/SensorMessageBuilderTests` | |
| `--phase134-7` | `Protocol/PlaybackControlRequestBoundsTests`, `Core/InputValidationPolicyTests` | |
| `--phase134-8` | `Mcap/McapLengthPrefixBoundsTests` | |
| `--phase134-9` | `Mcap/McapReaderIndexingTests` | |
| `--phase134-10` | `Replay/McapDataLoaderQueryBudgetTests` | |
| `--phase134-11` | `Schemas/SchemaDescriptorImmutabilityTests`; the SceneUpdate CDR guard is in ros2bridge `Schemas/Ros2CdrSchemaHelperTests` | |
| `--phase134-15` | ros2bridge `Schemas/Ros2CdrSchemaHelperTests` | |
| `--phase138d` | `Sensors/ImuSchemaRegistrationTests` | |
| `--phase147` | `FoxRun/GeneratedSourceLiteralTests` | |
| `--phase148` | `Routing/SinkChannelFilterTests` | |
| `--phase149c` | `Mcap/McapPrivateRecordTests` | |

`--phase5`, `--phase7`, `--phase8` and `--phase10` already have full xUnit replacements: `Core/RuntimeClockAndLifecycleTests` and `Core/PackageLinkXmlTests`, `Protocol/ServiceAndCapabilityTests`, `Protocol/ConnectionGraphAndClientPublishTests` and `Mcap/McapRecordRoundtripTests`. Their runtime files stay until batch B, because `--phase134-33` reads them by path.

Checks that were not carried over:
- 134-11D-1 and 134-15H-4 asserted comment text. `DefaultRegistryClonesRawContentOnRegister` and the 134-15H-1..3 writer checks cover the behavior.
- 134-11K-1 read the `FoxgloveTimeUtil` source for a tick-precision anchor; no deterministic test can observe it. `NowUnixTimeNsInWindow` covers the clock window.
- 134-15A-3 read the source of the runtime test helper `Ros2CdrTestReader`, not product code.
- 134-15D-8 read whether the schema-name source references builder constants; 134-15D-1..7 assert the values.
- Phase5 `Assets/link.xml` absence is already asserted by `Harness/Phase173109ReviewTests.FoxRunGeneratedLinkXmlIsIgnoredAndDemoLinkCopyIsRemoved`.
- 147-14 and the Phase148 and Phase149C registry checks asserted their own registry entries.

Checks replaced by behavior: 134-11I-2 reads each primitive list through its concrete type; 134-11J-1 and 134-15G-1..3 serialize unsupported SceneUpdate primitives, an out-of-range deletion type and an unmapped point-cloud field type. 134-10L-1 now fails the test that leaves its temporary MCAP behind.

## Deferred (not yet migrated)

- **Real-socket / integration** (stay in console for now): Phase1, Phase3,
  Phase28, Phase33, and the two Phase36 socket checks above.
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
- Runtime runner ownership remains limited to repository hygiene, true
  integration/socket checks, Unity/ROS2/Foxglove Desktop acceptance boundaries,
  and not-yet-migrated partial coverage.
