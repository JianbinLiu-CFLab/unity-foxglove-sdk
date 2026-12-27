// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Plan 233-B1d Roslyn AST, Python AST, and registry contracts covering Phase 164-49..53 and Phase 164-4..8.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies Plan 233-B1d Roslyn AST, Python AST, and reflection registry contracts
    /// migrated from Phase 164-49, 164-4, 164-50, 164-51, 164-52, 164-53, 164-5, 164-6, and 164-8 runtime validations.
    /// </summary>
    public sealed class RuntimeSchemaSessionAndTransportContractsTests
    {
        private const string SchemaInfoWriterPath = "Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxRunSchemaInfoWriter.cs";
        private const string ModelValidatorPath = "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxRunDescriptor/FoxRunGenerationModelValidator.cs";
        private const string ManifestHasherPath = "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxRunManifest/FoxRunManifestHasher.cs";
        private const string AssetRegistryPath = "Packages/dev.unity2foxglove.sdk/Runtime/Core/Assets/FoxgloveAssetRegistry.cs";
        private const string SessionParamsPath = "Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/FoxgloveSession.Parameters.cs";
        private const string GraphHandlerPath = "Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/SessionGraphHandler.cs";
        private const string SessionServicesPath = "Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/FoxgloveSession.Services.cs";
        private const string ServiceValidatorPath = "Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunServiceValidator.cs";
        private const string DtoReflectionMembersPath = "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxServiceDtoValidation/FoxServiceDtoReflectionMembers.cs";
        private const string ServiceSchemaBuilderPath = "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxServiceSchema/FoxServiceSchemaReflectionBuilder.cs";
        private const string McapDataLoaderPath = "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/DataLoader/McapDataLoader.cs";
        private const string R2fuSelectionPath = "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelection.cs";
        private const string Phase127SmokePath = "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase127R2FURealProjectSmoke.cs";
        private const string Phase16Path = "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase16Validation.cs";
        private const string Phase105Path = "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase105Validation.cs";
        private const string WsSendQueuePath = "Packages/dev.unity2foxglove.sdk/Runtime/Transport/WebSocket/WsSendQueue.cs";
        private const string WsConnectionPath = "Packages/dev.unity2foxglove.sdk/Runtime/Transport/WebSocket/WsConnection.cs";
        private const string BinaryEncodingPath = "Packages/dev.unity2foxglove.sdk/Runtime/Protocol/BinaryEncoding.cs";
        private const string McapReplayEnginePath = "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/McapReplayEngine.cs";
        private const string CursorEndpointPath = "Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs";

        /// <summary>
        /// Verifies Phase 164-49 schema/hasher and Phase 164-4 asset/parameter/graph/service hot-path contracts.
        /// </summary>
        [Fact]
        public void Phase16449And1644SchemaAssetAndSessionContractsHold()
        {
            var writerRoots = B1dSsParseAcrossProfiles(SchemaInfoWriterPath);
            B1dSsAssertNoNamespaceUsing(writerRoots, "System.Linq");
            var genMethods = B1dSsFindMethods(writerRoots, "GenerateSource");
            var verMethods = B1dSsFindMethods(writerRoots, "VerifyGeneratedInfo");
            Assert.NotEmpty(genMethods);
            Assert.NotEmpty(verMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(genMethods, "Sum");
            RoslynNegativeContractAssert.AssertNoInvocation(verMethods, "Sum");
            Assert.Empty(B1dSsFindMethods(writerRoots, "StringLiteral"));

            var valRoots = B1dSsParseAcrossProfiles(ModelValidatorPath);
            var validateTopicMethods = B1dSsFindMethods(valRoots, "ValidateTopicGroups");
            Assert.NotEmpty(validateTopicMethods);
            foreach (var m in validateTopicMethods)
            {
                Assert.Empty(m.DescendantNodes().OfType<LocalFunctionStatementSyntax>()
                    .Where(f => string.Equals(f.Identifier.ValueText, "ValidateDirectionalJsonNames", StringComparison.Ordinal)
                                || string.Equals(f.Identifier.ValueText, "HasMixedSchedule", StringComparison.Ordinal)));
            }

            var hashRoots = B1dSsParseAcrossProfiles(ManifestHasherPath);
            var shaMethods = B1dSsFindMethods(hashRoots, "Sha256Hex");
            Assert.NotEmpty(shaMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(shaMethods, "ToString",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "b", StringComparison.Ordinal)
                        && call.ArgumentList.Arguments.Count == 1
                        && call.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                        && string.Equals(lit.Token.ValueText, "x2", StringComparison.Ordinal));
            foreach (var m in shaMethods)
            {
                Assert.Empty(m.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                    .Where(o => string.Equals(o.Type.ToString(), "StringBuilder", StringComparison.Ordinal)));
            }

            var assetRoots = B1dSsParseAcrossProfiles(AssetRegistryPath);
            B1dSsAssertNoNamespaceUsing(assetRoots, "System.Linq");
            var tryResolveMethods = B1dSsFindMethods(assetRoots, "TryResolve");
            var tryReadMethods = B1dSsFindMethods(assetRoots, "TryReadResolvedFile");
            Assert.NotEmpty(tryResolveMethods);
            Assert.NotEmpty(tryReadMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(tryResolveMethods, "OrderByDescending");
            RoslynNegativeContractAssert.AssertNoInvocation(tryResolveMethods, "ToList");
            foreach (var m in tryReadMethods)
            {
                Assert.Empty(m.DescendantNodes().OfType<ArrayCreationExpressionSyntax>()
                    .Where(a => a.Type.ElementType is PredefinedTypeSyntax pt && pt.Keyword.IsKind(SyntaxKind.ByteKeyword)));
            }

            var paramRoots = B1dSsParseAcrossProfiles(SessionParamsPath);
            B1dSsAssertNoNamespaceUsing(paramRoots, "System.Linq");
            var setParamMethods = B1dSsFindMethods(paramRoots, "HandleSetParameters");
            var broadcastParamMethods = B1dSsFindMethods(paramRoots, "BroadcastParameterValues");
            Assert.NotEmpty(setParamMethods);
            Assert.NotEmpty(broadcastParamMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(setParamMethods, "Select");
            RoslynNegativeContractAssert.AssertNoInvocation(setParamMethods, "Where");
            foreach (var m in broadcastParamMethods)
            {
                Assert.Empty(m.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                    .Where(o => o.Type is GenericNameSyntax g && string.Equals(g.Identifier.ValueText, "HashSet", StringComparison.Ordinal)
                                && (o.ArgumentList == null || o.ArgumentList.Arguments.Count == 0)));
            }

            var graphRoots = B1dSsParseAcrossProfiles(GraphHandlerPath);
            var graphBroadcastMethods = B1dSsFindMethods(graphRoots, "BroadcastUpdate");
            Assert.NotEmpty(graphBroadcastMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(graphBroadcastMethods, "GetSubscribers",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "_graph", StringComparison.Ordinal));

            var serviceRoots = B1dSsParseAcrossProfiles(SessionServicesPath);
            RoslynNegativeContractAssert.AssertNoInvocation(serviceRoots, "GetPendingCalls",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "_services", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoInvocation(serviceRoots, "DrainCompleted",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "_services", StringComparison.Ordinal));
        }

        /// <summary>
        /// Verifies Phase 164-50..53 reflection, DataLoader, smoke wait, and validation helper optimization contracts.
        /// </summary>
        [Fact]
        public void Phase16450To16453ReflectionDataLoaderSmokeAndValidationContractsHold()
        {
            var svcValRoots = B1dSsParseAcrossProfiles(ServiceValidatorPath);
            var byRefMethods = B1dSsFindMethods(svcValRoots, "IsByRefLike");
            Assert.NotEmpty(byRefMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(byRefMethods, "GetProperty",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && ma.Expression is TypeOfExpressionSyntax);

            var dtoMemRoots = B1dSsParseAcrossProfiles(DtoReflectionMembersPath);
            B1dSsAssertNoNamespaceUsing(dtoMemRoots, "System.Linq");
            var serMethods = B1dSsFindMethods(dtoMemRoots, "SerializableMembers");
            var ignMethods = B1dSsFindMethods(dtoMemRoots, "IsIgnored");
            Assert.NotEmpty(serMethods);
            Assert.NotEmpty(ignMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(serMethods, "OrderBy");
            RoslynNegativeContractAssert.AssertNoInvocation(ignMethods, "Any");

            var schemaBuilderRoots = B1dSsParseAcrossProfiles(ServiceSchemaBuilderPath);
            var buildMethods = B1dSsFindMethods(schemaBuilderRoots, "Build");
            Assert.NotEmpty(buildMethods);
            foreach (var m in buildMethods)
            {
                Assert.Empty(m.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.IdentifierToken)
                                && string.Equals(t.ValueText, "AssemblyQualifiedName", StringComparison.Ordinal)));
            }

            var loaderRoots = B1dSsParseAcrossProfiles(McapDataLoaderPath);
            var initMethods = B1dSsFindMethods(loaderRoots, "Initialize");
            var backfillMethods = B1dSsFindMethods(loaderRoots, "GetBackfill");
            var decIterMethods = B1dSsFindMethods(loaderRoots, "CreateDecodedIterator");
            Assert.NotEmpty(initMethods);
            Assert.NotEmpty(backfillMethods);
            Assert.NotEmpty(decIterMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(initMethods, "BuildChannelMap");
            RoslynNegativeContractAssert.AssertNoInvocation(initMethods, "BuildQueryMaps");
            Assert.Empty(B1dSsFindMethods(loaderRoots, "BuildChannelMap"));
            Assert.Empty(B1dSsFindMethods(loaderRoots, "BuildQueryMaps"));
            foreach (var m in backfillMethods)
            {
                Assert.Empty(m.DescendantNodes().OfType<BinaryExpressionSyntax>()
                    .Where(b => b.IsKind(SyntaxKind.CoalesceExpression)
                                && b.Right is ObjectCreationExpressionSyntax o
                                && string.Equals(o.Type.ToString(), "McapDataLoaderBackfillQuery", StringComparison.Ordinal)));
            }
            RoslynNegativeContractAssert.AssertNoInvocation(decIterMethods, "CreateDecodeRegistry",
                call => call.ArgumentList.Arguments.Count == 1
                        && string.Equals(call.ArgumentList.Arguments[0].Expression.ToString(), "options", StringComparison.Ordinal));

            var selRoots = B1dSsParseAcrossProfiles(R2fuSelectionPath);
            RoslynNegativeContractAssert.AssertNoInvocation(selRoots, "Matches",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "Regex", StringComparison.Ordinal));

            var pyReport = RuntimeTransformCursorAndCoreContractsTests.B1dRunPythonReport(
                "import ast, json, pathlib, sys\n"
                + "root = pathlib.Path(sys.argv[1])\n"
                + B1dBuildPythonFacadeAstHelpers()
                + "p127 = [root / 'Scripts/smoke/ros2/phase127_r2fu_real_project_acceptance.py']\n"
                + "fn_wait = find_unique_func(p127, 'wait_for_subscription')\n"
                + "fn_echo = find_unique_func(p127, 'echo_unity_tick')\n"
                + "def has_sleep2(fn):\n"
                + "    return any(isinstance(n, ast.Call) and qname(n.func) == 'time.sleep' and len(n.args) == 1 and isinstance(n.args[0], ast.Constant) and n.args[0].value in (2, 2.0) for n in ast.walk(fn))\n"
                + "adapter_files = resolve_facade_files(root / 'Scripts/ros2forunity/windows/humble/validate_ros2forunity_package.py')\n"
                + "fn_text = find_unique_func(adapter_files, 'check_text_boundaries', require_exported_in_all=True)\n"
                + "no_combined = not any(isinstance(n, ast.Assign) and any(isinstance(t, ast.Name) and t.id == 'combined' for t in n.targets) for n in ast.walk(fn_text))\n"
                + "no_manifest_read = not any(isinstance(n, ast.Call) and qname(n.func) == 'MANIFEST.read_text' for n in ast.walk(fn_text))\n"
                + "print(json.dumps({\n"
                + "    'wait_clean': not has_sleep2(fn_wait),\n"
                + "    'echo_clean': not has_sleep2(fn_echo),\n"
                + "    'text_clean': no_combined and no_manifest_read,\n"
                + "}))\n");
            Assert.Contains("\"wait_clean\": true", pyReport, StringComparison.Ordinal);
            Assert.Contains("\"echo_clean\": true", pyReport, StringComparison.Ordinal);
            Assert.Contains("\"text_clean\": true", pyReport, StringComparison.Ordinal);

            var smokeRoots = B1dSsParseAcrossProfiles(Phase127SmokePath);
            var ensureExecMethods = B1dSsFindMethods(smokeRoots, "EnsureExecutorStarted");
            Assert.NotEmpty(ensureExecMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(ensureExecMethods, "GetMethod",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && ma.Expression is TypeOfExpressionSyntax toe
                        && string.Equals(toe.Type.ToString(), "ROS2UnityComponent", StringComparison.Ordinal));

            var p16Roots = B1dSsParseAcrossProfiles(Phase16Path);
            RoslynNegativeContractAssert.AssertNoInvocation(p16Roots, "EnumerateDirectories",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "Directory", StringComparison.Ordinal)
                        && call.ArgumentList.Arguments.Count == 3
                        && string.Equals(call.ArgumentList.Arguments[0].Expression.ToString(), "packagesDir", StringComparison.Ordinal)
                        && call.ArgumentList.Arguments[1].Expression is LiteralExpressionSyntax lit
                        && string.Equals(lit.Token.ValueText, "*", StringComparison.Ordinal)
                        && string.Equals(call.ArgumentList.Arguments[2].Expression.ToString(), "SearchOption.AllDirectories", StringComparison.Ordinal));

            var p105Roots = B1dSsParseAcrossProfiles(Phase105Path);
            var winBeforeMethods = B1dSsFindMethods(p105Roots, "WindowBefore");
            Assert.NotEmpty(winBeforeMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(winBeforeMethods, "Join",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && (string.Equals(ma.Expression.ToString(), "string", StringComparison.Ordinal)
                            || string.Equals(ma.Expression.ToString(), "String", StringComparison.Ordinal)));
            RoslynNegativeContractAssert.AssertNoInvocation(winBeforeMethods, "Skip",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "lines", StringComparison.Ordinal));
        }

        /// <summary>
        /// Verifies Phase 164-5 WebSocket, Phase 164-6 binary encoding, and Phase 164-8 replay/cursor contracts.
        /// </summary>
        [Fact]
        public void Phase1645To1648TransportEncodingAndReplayContractsHold()
        {
            var queueRoots = B1dSsParseAcrossProfiles(WsSendQueuePath);
            var clearMethods = B1dSsFindMethods(queueRoots, "ClearDataFrames");
            Assert.NotEmpty(clearMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(clearMethods, "Dequeue",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "_dataFrames", StringComparison.Ordinal));

            var wsConnRoots = B1dSsParseAcrossProfiles(WsConnectionPath);
            var monoMethods = B1dSsFindMethods(wsConnRoots, "MonotonicMilliseconds");
            Assert.NotEmpty(monoMethods);
            foreach (var m in monoMethods)
            {
                Assert.Empty(m.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                    .Where(ma => string.Equals(ma.Expression.ToString(), "Stopwatch", StringComparison.Ordinal)
                                 && string.Equals(ma.Name.Identifier.ValueText, "Frequency", StringComparison.Ordinal)));
                Assert.Empty(m.DescendantNodes().OfType<BinaryExpressionSyntax>()
                    .Where(b => b.IsKind(SyntaxKind.ModuloExpression)));
            }

            var binRoots = B1dSsParseAcrossProfiles(BinaryEncodingPath);
            var encRespMethods = B1dSsFindMethods(binRoots, "EncodeServerServiceCallResponse");
            Assert.NotEmpty(encRespMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(encRespMethods, "GetBytes",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "Encoding.UTF8", StringComparison.Ordinal)
                        && call.ArgumentList.Arguments.Count == 1
                        && call.ArgumentList.Arguments[0].Expression is BinaryExpressionSyntax bin
                        && bin.IsKind(SyntaxKind.CoalesceExpression)
                        && string.Equals(bin.Left.ToString(), "encoding", StringComparison.Ordinal));

            var replayRoots = B1dSsParseAcrossProfiles(McapReplayEnginePath);
            var snapMethods = B1dSsFindMethods(replayRoots, "Snapshot");
            var histMethods = replayRoots.SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "History", StringComparison.Ordinal)
                            && m.ParameterList.Parameters.Count == 5)
                .ToArray();
            Assert.NotEmpty(snapMethods);
            Assert.NotEmpty(histMethods);
            foreach (var m in snapMethods)
            {
                Assert.Empty(m.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                    .Where(o => o.Type is GenericNameSyntax g && string.Equals(g.Identifier.ValueText, "Dictionary", StringComparison.Ordinal)
                                && g.TypeArgumentList.Arguments.Count == 2
                                && string.Equals(g.TypeArgumentList.Arguments[0].ToString(), "ushort", StringComparison.Ordinal)
                                && string.Equals(g.TypeArgumentList.Arguments[1].ToString(), "McapMessage", StringComparison.Ordinal)));
            }
            RoslynNegativeContractAssert.AssertNoInvocation(histMethods, "Insert",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "result", StringComparison.Ordinal));

            var cursorRoots = B1dSsParseAcrossProfiles(CursorEndpointPath);
            foreach (var root in cursorRoots)
            {
                Assert.Empty(root.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                    .Where(v => string.Equals(v.Identifier.ValueText, "_readBodyBuffer", StringComparison.Ordinal)));
                Assert.Empty(root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Where(m => string.Equals(m.Identifier.ValueText, "TryWrite", StringComparison.Ordinal)
                                && m.ParameterList.Parameters.Count == 3
                                && string.Equals(m.ParameterList.Parameters[0].Type?.ToString(), "HttpListenerContext", StringComparison.Ordinal)
                                && string.Equals(m.ParameterList.Parameters[1].Type?.ToString(), "int", StringComparison.Ordinal)
                                && string.Equals(m.ParameterList.Parameters[2].Type?.ToString(), "byte[]", StringComparison.Ordinal)));
            }
            var readBodyMethods = B1dSsFindMethods(cursorRoots, "ReadBody");
            Assert.NotEmpty(readBodyMethods);
            foreach (var m in readBodyMethods)
            {
                Assert.Empty(m.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                    .Where(o => string.Equals(o.Type.ToString(), "MemoryStream", StringComparison.Ordinal)));
            }
            RoslynNegativeContractAssert.AssertNoInvocation(readBodyMethods, "ToArray",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "memory", StringComparison.Ordinal));
        }

        /// <summary>
        /// Verifies PhaseValidationRegistry wiring for Phase 164-49..53 and Phase 164-4..8.
        /// </summary>
        [Fact]
        public void Phase16449To1648RegistryWiringContractsHold()
        {
            var entries = PhaseRegistryReflectionContract.LoadAllKnownEntries();
            PhaseRegistryReflectionContract.AssertNoDuplicateFlags(entries);

            var expected = new[]
            {
                ("--phase164-49", "Phase164_49Validation.Validate", true),
                ("--phase164-4", "Phase164_4Validation.Validate", false),
                ("--phase164-50", "Phase164_50Validation.Validate", false),
                ("--phase164-51", "Phase164_51Validation.Validate", false),
                ("--phase164-52", "Phase164_52Validation.Validate", false),
                ("--phase164-53", "Phase164_53Validation.Validate", false),
                ("--phase164-5", "Phase164_5Validation.Validate", false),
                ("--phase164-6", "Phase164_6Validation.Validate", false),
                ("--phase164-8", "Phase164_8Validation.Validate", false),
            };

            foreach (var item in expected)
            {
                var entry = PhaseRegistryReflectionContract.RequireFlagEntry(entries, item.Item1);
                Assert.Equal("Ci", entry.Kind);
                Assert.Equal(item.Item2, entry.TargetMethodExpression);
                if (item.Item3)
                    Assert.True(entry.IncludeInDefault, item.Item1 + " must remain in the default validation lane.");
            }
        }

        /// <summary>
        /// Verifies the Python AST facade resolver validates static and dynamic __all__ exports and rejects duplicate, unexported, or rebound definitions.
        /// </summary>
        [Fact]
        public void PythonFacadeAstProbeRejectsDuplicateUnexportedAndReboundDefinitions()
        {
            var tempRoot = Path.Combine(Path.GetTempPath(), "u2f-b1d-pyast-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            try
            {
                var duplicateWaitFile = Path.Combine(tempRoot, "dup_wait.py");
                File.WriteAllText(duplicateWaitFile,
                    "import time\n"
                    + "def wait_for_subscription(remaining):\n"
                    + "    time.sleep(min(2.0, remaining))\n"
                    + "def wait_for_subscription(remaining):\n"
                    + "    time.sleep(2)\n");

                var checkDupScript =
                    "import ast, json, pathlib, sys\n"
                    + "root = pathlib.Path(sys.argv[1])\n"
                    + B1dBuildPythonFacadeAstHelpers()
                    + "fn = find_unique_func([root / 'dup_wait.py'], 'wait_for_subscription')\n"
                    + "print(json.dumps({'ok': fn is not None}))\n";
                Assert.Throws<InvalidOperationException>(() =>
                    RuntimeTransformCursorAndCoreContractsTests.B1dRunPythonReport(checkDupScript, rootOverride: tempRoot));

                var pkgDir = Path.Combine(tempRoot, "my_facade");
                Directory.CreateDirectory(pkgDir);
                File.WriteAllText(Path.Combine(tempRoot, "my_facade.py"),
                    "from my_facade import *\n");
                File.WriteAllText(Path.Combine(pkgDir, "__init__.py"),
                    "from . import exported_mod as _m0\n");
                File.WriteAllText(Path.Combine(pkgDir, "exported_mod.py"),
                    "def check_text_boundaries():\n"
                    + "    return True\n"
                    + "__all__ = [name for name in globals() if not name.startswith('__')]\n");
                File.WriteAllText(Path.Combine(pkgDir, "unimported_decoy.py"),
                    "__all__ = ['check_text_boundaries']\n"
                    + "def check_text_boundaries():\n"
                    + "    combined = 'bad'\n");

                var facadeScript =
                    "import ast, json, pathlib, sys\n"
                    + "root = pathlib.Path(sys.argv[1])\n"
                    + B1dBuildPythonFacadeAstHelpers()
                    + "files = resolve_facade_files(root / 'my_facade.py')\n"
                    + "fn = find_unique_func(files, 'check_text_boundaries', require_exported_in_all=True)\n"
                    + "print(json.dumps({'name': fn.name, 'file_count': len(files)}))\n";
                var cleanDynReport = RuntimeTransformCursorAndCoreContractsTests.B1dRunPythonReport(facadeScript, rootOverride: tempRoot);
                Assert.Contains("\"name\": \"check_text_boundaries\"", cleanDynReport, StringComparison.Ordinal);

                File.WriteAllText(Path.Combine(pkgDir, "exported_mod.py"),
                    "def check_text_boundaries():\n"
                    + "    return True\n"
                    + "__all__ = [name for name in globals() if not name.startswith('__') and name != 'check_text_boundaries']\n");
                Assert.Throws<InvalidOperationException>(() =>
                    RuntimeTransformCursorAndCoreContractsTests.B1dRunPythonReport(facadeScript, rootOverride: tempRoot));

                File.WriteAllText(Path.Combine(pkgDir, "exported_mod.py"),
                    "def check_text_boundaries():\n"
                    + "    return True\n"
                    + "def _unoptimized_check_text_boundaries():\n"
                    + "    combined = MANIFEST.read_text(encoding='utf-8')\n"
                    + "    return combined\n"
                    + "check_text_boundaries = _unoptimized_check_text_boundaries\n"
                    + "__all__ = [name for name in globals() if not name.startswith('__')]\n");
                Assert.Throws<InvalidOperationException>(() =>
                    RuntimeTransformCursorAndCoreContractsTests.B1dRunPythonReport(facadeScript, rootOverride: tempRoot));

                File.WriteAllText(Path.Combine(pkgDir, "exported_mod.py"),
                    "def check_text_boundaries():\n"
                    + "    return True\n"
                    + "def _unoptimized_check_text_boundaries():\n"
                    + "    combined = MANIFEST.read_text(encoding='utf-8')\n"
                    + "    return combined\n"
                    + "if True:\n"
                    + "    check_text_boundaries = _unoptimized_check_text_boundaries\n"
                    + "__all__ = [name for name in globals() if not name.startswith('__')]\n");
                Assert.Throws<InvalidOperationException>(() =>
                    RuntimeTransformCursorAndCoreContractsTests.B1dRunPythonReport(facadeScript, rootOverride: tempRoot));

                File.WriteAllText(Path.Combine(pkgDir, "exported_mod.py"),
                    "def check_text_boundaries():\n"
                    + "    return True\n"
                    + "def _unoptimized_check_text_boundaries():\n"
                    + "    return ''\n"
                    + "try:\n"
                    + "    check_text_boundaries = _unoptimized_check_text_boundaries\n"
                    + "except Exception:\n"
                    + "    pass\n"
                    + "__all__ = [name for name in globals() if not name.startswith('__')]\n");
                Assert.Throws<InvalidOperationException>(() =>
                    RuntimeTransformCursorAndCoreContractsTests.B1dRunPythonReport(facadeScript, rootOverride: tempRoot));

                File.WriteAllText(Path.Combine(pkgDir, "exported_mod.py"),
                    "def check_text_boundaries():\n"
                    + "    return True\n"
                    + "__all__ = [name for name in globals() if not name.startswith('__')]\n"
                    + "if True:\n"
                    + "    __all__ = ['other_fn']\n");
                Assert.Throws<InvalidOperationException>(() =>
                    RuntimeTransformCursorAndCoreContractsTests.B1dRunPythonReport(facadeScript, rootOverride: tempRoot));

                File.WriteAllText(Path.Combine(pkgDir, "exported_mod.py"),
                    "__all__ = ['other_fn']\n"
                    + "def check_text_boundaries():\n"
                    + "    return True\n");
                Assert.Throws<InvalidOperationException>(() =>
                    RuntimeTransformCursorAndCoreContractsTests.B1dRunPythonReport(facadeScript, rootOverride: tempRoot));

                File.WriteAllText(Path.Combine(pkgDir, "exported_mod.py"),
                    "__all__ = ['other_fn']\n"
                    + "def other_fn():\n"
                    + "    return True\n");
                Assert.Throws<InvalidOperationException>(() =>
                    RuntimeTransformCursorAndCoreContractsTests.B1dRunPythonReport(facadeScript, rootOverride: tempRoot));
            }
            finally
            {
                try { Directory.Delete(tempRoot, recursive: true); } catch { }
            }
        }

        internal static string B1dBuildPythonFacadeAstHelpers()
        {
            return "def qname(n):\n"
                + "    if isinstance(n, ast.Name): return n.id\n"
                + "    if isinstance(n, ast.Attribute):\n"
                + "        p = qname(n.value)\n"
                + "        return (p + '.' + n.attr) if p else n.attr\n"
                + "    return ''\n"
                + "def resolve_facade_files(facade_path):\n"
                + "    facade_path = pathlib.Path(facade_path)\n"
                + "    tree = ast.parse(facade_path.read_text(encoding='utf-8'), filename=str(facade_path))\n"
                + "    pkg_name = facade_path.stem\n"
                + "    pkg_dir = facade_path.with_suffix('')\n"
                + "    init_path = pkg_dir / '__init__.py'\n"
                + "    imports_pkg = any(\n"
                + "        isinstance(node, ast.ImportFrom) and node.module == pkg_name\n"
                + "        for node in ast.walk(tree))\n"
                + "    if not (imports_pkg and init_path.is_file()):\n"
                + "        return [facade_path]\n"
                + "    init_tree = ast.parse(init_path.read_text(encoding='utf-8'), filename=str(init_path))\n"
                + "    resolved = [facade_path, init_path]\n"
                + "    seen = {facade_path.resolve(), init_path.resolve()}\n"
                + "    for node in ast.walk(init_tree):\n"
                + "        if isinstance(node, ast.ImportFrom) and node.level == 1:\n"
                + "            if node.module is None:\n"
                + "                for alias in node.names:\n"
                + "                    if alias.name == '*': raise ValueError(f'wildcard import in {init_path}')\n"
                + "                    cand = pkg_dir / (alias.name + '.py')\n"
                + "                    if not cand.is_file(): raise ValueError(f'missing imported module {cand}')\n"
                + "                    rc = cand.resolve()\n"
                + "                    if rc not in seen: seen.add(rc); resolved.append(cand)\n"
                + "            else:\n"
                + "                cand = pkg_dir / (node.module.split('.')[0] + '.py')\n"
                + "                if not cand.is_file(): raise ValueError(f'missing imported module {cand}')\n"
                + "                rc = cand.resolve()\n"
                + "                if rc not in seen: seen.add(rc); resolved.append(cand)\n"
                + "    return resolved\n"
                + "def _is_globals_non_dunder_comp(expr):\n"
                + "    if not isinstance(expr, ast.ListComp) or len(expr.generators) != 1: return False\n"
                + "    gen = expr.generators[0]\n"
                + "    if not (isinstance(gen.target, ast.Name) and isinstance(expr.elt, ast.Name) and gen.target.id == expr.elt.id): return False\n"
                + "    if not (isinstance(gen.iter, ast.Call) and isinstance(gen.iter.func, ast.Name) and gen.iter.func.id == 'globals' and not gen.iter.args and not gen.iter.keywords): return False\n"
                + "    if len(gen.ifs) != 1: return False\n"
                + "    cond = gen.ifs[0]\n"
                + "    if not (isinstance(cond, ast.UnaryOp) and isinstance(cond.op, ast.Not) and isinstance(cond.operand, ast.Call)): return False\n"
                + "    c = cond.operand\n"
                + "    return (isinstance(c.func, ast.Attribute) and isinstance(c.func.value, ast.Name) and c.func.value.id == gen.target.id\n"
                + "            and c.func.attr == 'startswith' and len(c.args) == 1 and not c.keywords\n"
                + "            and isinstance(c.args[0], ast.Constant) and c.args[0].value == '__')\n"
                + "def _iter_scope_stmts(stmts, nested=False):\n"
                + "    for stmt in stmts:\n"
                + "        yield stmt, nested\n"
                + "        if isinstance(stmt, (ast.FunctionDef, ast.AsyncFunctionDef, ast.ClassDef)):\n"
                + "            continue\n"
                + "        for attr in ('body', 'orelse', 'finalbody'):\n"
                + "            sub = getattr(stmt, attr, None)\n"
                + "            if isinstance(sub, list):\n"
                + "                yield from _iter_scope_stmts(sub, True)\n"
                + "        for h in getattr(stmt, 'handlers', []) or []:\n"
                + "            yield from _iter_scope_stmts(h.body, True)\n"
                + "        for case in getattr(stmt, 'cases', []) or []:\n"
                + "            yield from _iter_scope_stmts(case.body, True)\n"
                + "def _iter_target_nodes(tgt):\n"
                + "    yield tgt\n"
                + "    if isinstance(tgt, (ast.Tuple, ast.List)):\n"
                + "        for e in tgt.elts:\n"
                + "            yield from _iter_target_nodes(e)\n"
                + "    elif isinstance(tgt, ast.Starred):\n"
                + "        yield from _iter_target_nodes(tgt.value)\n"
                + "def _verify_symbol_exported_in_all(tree, symbol, path):\n"
                + "    # Closed-world whitelist (PASS/FAIL/UNSUPPORTED): exactly one top-level __all__ assignment\n"
                + "    # using either a static string sequence or [v for v in globals() if not v.startswith('__')].\n"
                + "    all_stmts = []\n"
                + "    for node in ast.walk(tree):\n"
                + "        if isinstance(node, ast.Delete) and any(isinstance(t, ast.Name) and t.id == '__all__' for t in node.targets):\n"
                + "            raise ValueError(f'UNSUPPORTED: __all__ deleted in {path}')\n"
                + "        if isinstance(node, ast.AugAssign) and isinstance(node.target, ast.Name) and node.target.id == '__all__':\n"
                + "            raise ValueError(f'UNSUPPORTED: __all__ mutated via AugAssign in {path}')\n"
                + "        if isinstance(node, ast.Call) and isinstance(node.func, ast.Attribute) and isinstance(node.func.value, ast.Name) and node.func.value.id == '__all__':\n"
                + "            raise ValueError(f'UNSUPPORTED: __all__ mutated via method call in {path}')\n"
                + "    for stmt, nested in _iter_scope_stmts(tree.body):\n"
                + "        is_all_assign = False\n"
                + "        val = None\n"
                + "        if isinstance(stmt, ast.Assign) and any(isinstance(t, ast.Name) and t.id == '__all__' for r in stmt.targets for t in _iter_target_nodes(r)):\n"
                + "            is_all_assign, val = True, stmt.value\n"
                + "        elif isinstance(stmt, ast.AnnAssign) and isinstance(stmt.target, ast.Name) and stmt.target.id == '__all__' and stmt.value is not None:\n"
                + "            is_all_assign, val = True, stmt.value\n"
                + "        if is_all_assign:\n"
                + "            if nested:\n"
                + "                raise ValueError(f'UNSUPPORTED: conditional or nested-block __all__ assignment in {path}')\n"
                + "            all_stmts.append(val)\n"
                + "    if len(all_stmts) != 1:\n"
                + "        raise ValueError(f'UNSUPPORTED: expected unique top-level __all__ assignment in {path}, found {len(all_stmts)}')\n"
                + "    expr = all_stmts[0]\n"
                + "    if isinstance(expr, (ast.List, ast.Tuple, ast.Set)) and all(isinstance(e, ast.Constant) and isinstance(e.value, str) for e in expr.elts):\n"
                + "        if symbol not in {e.value for e in expr.elts}:\n"
                + "            raise ValueError(f'FAIL: symbol {symbol} in {path} is not exported via __all__')\n"
                + "        return\n"
                + "    if _is_globals_non_dunder_comp(expr):\n"
                + "        if symbol.startswith('__'):\n"
                + "            raise ValueError(f'FAIL: dunder symbol {symbol} in {path} is excluded by __all__')\n"
                + "        return\n"
                + "    raise ValueError(f'UNSUPPORTED: dynamic __all__ expression outside whitelist in {path}')\n"
                + "def _assert_symbol_not_rebound(trees, def_path, name, export_symbol):\n"
                + "    # Closed-world whitelist (PASS/FAIL/UNSUPPORTED): target symbols must not be rebound, deleted,\n"
                + "    # or shadowed in module/class scope (including if/try/with/for/while/match control-flow blocks).\n"
                + "    watched = {name, export_symbol}\n"
                + "    for p, tree in trees:\n"
                + "        scopes = [tree.body] + [stmt.body for stmt in tree.body if isinstance(stmt, ast.ClassDef) and stmt.name == export_symbol]\n"
                + "        for body in scopes:\n"
                + "            for stmt, nested in _iter_scope_stmts(body):\n"
                + "                targets = []\n"
                + "                if isinstance(stmt, ast.Assign): targets = stmt.targets\n"
                + "                elif isinstance(stmt, (ast.AnnAssign, ast.AugAssign)): targets = [stmt.target]\n"
                + "                elif isinstance(stmt, ast.Delete): targets = stmt.targets\n"
                + "                for root_tgt in targets:\n"
                + "                    for tgt in _iter_target_nodes(root_tgt):\n"
                + "                        if isinstance(tgt, ast.Name) and tgt.id in watched:\n"
                + "                            raise ValueError(f'UNSUPPORTED: symbol {tgt.id} is rebound or deleted in {p}')\n"
                + "                        if isinstance(tgt, ast.Attribute) and tgt.attr == name and isinstance(tgt.value, ast.Name) and tgt.value.id == export_symbol:\n"
                + "                            raise ValueError(f'UNSUPPORTED: attribute {export_symbol}.{name} is rebound or deleted in {p}')\n"
                + "                if isinstance(stmt, (ast.Import, ast.ImportFrom)):\n"
                + "                    for alias in stmt.names:\n"
                + "                        bound = alias.asname or alias.name.split('.')[0]\n"
                + "                        if bound in watched:\n"
                + "                            is_reexport = ((not nested) and p != def_path and isinstance(stmt, ast.ImportFrom) and alias.asname is None and stmt.module is not None and stmt.module.split('.')[-1] == def_path.stem)\n"
                + "                            if not is_reexport:\n"
                + "                                raise ValueError(f'UNSUPPORTED: symbol {bound} is shadowed by import in {p}')\n"
                + "        for node in ast.walk(tree):\n"
                + "            if isinstance(node, ast.Assign):\n"
                + "                for tgt in node.targets:\n"
                + "                    if isinstance(tgt, ast.Subscript) and isinstance(tgt.value, ast.Call) and isinstance(tgt.value.func, ast.Name) and tgt.value.func.id == 'globals':\n"
                + "                        if isinstance(tgt.slice, ast.Constant) and tgt.slice.value in (watched | {'__all__'}):\n"
                + "                            raise ValueError(f'UNSUPPORTED: symbol {tgt.slice.value} is rebound via globals() in {p}')\n"
                + "            if isinstance(node, ast.Call) and isinstance(node.func, ast.Name) and node.func.id in ('setattr', 'delattr') and len(node.args) >= 2:\n"
                + "                if isinstance(node.args[1], ast.Constant) and node.args[1].value in (watched | {'__all__'}):\n"
                + "                    raise ValueError(f'UNSUPPORTED: symbol {node.args[1].value} is mutated via {node.func.id}() in {p}')\n"
                + "def find_unique_func(paths, name, require_exported_in_all=False):\n"
                + "    parsed = [(p, ast.parse(p.read_text(encoding='utf-8'), filename=str(p))) for p in paths]\n"
                + "    matches = []\n"
                + "    for p, tree in parsed:\n"
                + "        parent_map = {}\n"
                + "        for parent in ast.walk(tree):\n"
                + "            for child in ast.iter_child_nodes(parent):\n"
                + "                parent_map[child] = parent\n"
                + "        for n in ast.walk(tree):\n"
                + "            if isinstance(n, (ast.FunctionDef, ast.AsyncFunctionDef)) and n.name == name:\n"
                + "                enclosing = parent_map.get(n)\n"
                + "                export_symbol = enclosing.name if isinstance(enclosing, ast.ClassDef) else name\n"
                + "                matches.append((p, tree, n, export_symbol))\n"
                + "    if len(matches) != 1:\n"
                + "        raise ValueError(f'expected unique function {name}, found {len(matches)} across {[str(p) for p, _, _, _ in matches]}')\n"
                + "    p, tree, fn, export_symbol = matches[0]\n"
                + "    if require_exported_in_all:\n"
                + "        _verify_symbol_exported_in_all(tree, export_symbol, p)\n"
                + "    _assert_symbol_not_rebound(parsed, p, name, export_symbol)\n"
                + "    return fn\n";
        }

        internal static bool B1dTcTryLocateTypeScriptRuntime(out string nodeExe, out string tsModulePath)
        {
            nodeExe = null;
            tsModulePath = null;
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var tsCandidates = new[]
            {
                Path.Combine(repoRoot, "Tools", "foxglove-extensions", "unity-cursor-bridge", "node_modules", "typescript", "lib", "typescript.js"),
                Path.Combine(repoRoot, "Tools", "foxglove-extensions", "foxrun-publish-panel", "node_modules", "typescript", "lib", "typescript.js"),
            };
            tsModulePath = tsCandidates.FirstOrDefault(p => File.Exists(p));
            if (tsModulePath == null)
                return false;

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "node",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                };
                psi.ArgumentList.Add("--version");
                using (var proc = Process.Start(psi))
                {
                    if (proc == null)
                        return false;
                    var o = proc.StandardOutput.ReadToEndAsync();
                    var e = proc.StandardError.ReadToEndAsync();
                    if (!proc.WaitForExit(5000))
                    {
                        try { proc.Kill(entireProcessTree: true); } catch { }
                        return false;
                    }
                    _ = o.GetAwaiter().GetResult();
                    _ = e.GetAwaiter().GetResult();
                    if (proc.ExitCode == 0)
                    {
                        nodeExe = "node";
                        return true;
                    }
                }
            }
            catch
            {
            }

            return false;
        }

        internal static string B1dTcRunNodeTypeScriptAstProbe(string nodeExe, string tsModulePath, bool useStdin, string stdinText)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            const string jsScript =
                "const fs = require('fs');\n"
                + "const path = require('path');\n"
                + "const ts = require(process.argv[1]);\n"
                + "const useStdin = process.argv[2] === '1';\n"
                + "const rootDir = process.argv[3];\n"
                + "function collectTsFiles(dir) {\n"
                + "  const out = [];\n"
                + "  for (const ent of fs.readdirSync(dir, { withFileTypes: true }).sort((a, b) => a.name.localeCompare(b.name))) {\n"
                + "    const full = path.join(dir, ent.name);\n"
                + "    if (ent.isDirectory()) out.push(...collectTsFiles(full));\n"
                + "    else if (ent.isFile() && ent.name.endsWith('.ts')) out.push(full);\n"
                + "  }\n"
                + "  return out;\n"
                + "}\n"
                + "const sources = useStdin\n"
                + "  ? [{ file: 'stdin.ts', text: fs.readFileSync(0, 'utf8') }]\n"
                + "  : collectTsFiles(path.join(rootDir, 'Tools', 'foxglove-extensions', 'unity-cursor-bridge', 'src')).map(f => ({ file: f, text: fs.readFileSync(f, 'utf8') }));\n"
                + "const sfs = sources.map(s => {\n"
                + "  const sf = ts.createSourceFile(s.file, s.text, ts.ScriptTarget.Latest, true, ts.ScriptKind.TS);\n"
                + "  if (sf.parseDiagnostics && sf.parseDiagnostics.length > 0) throw new Error('TS parse error in ' + s.file + ': ' + sf.parseDiagnostics[0].messageText);\n"
                + "  return sf;\n"
                + "});\n"
                + "const sendCursors = [], follows = [], onRenders = [];\n"
                + "function walk(node, fn) { fn(node); ts.forEachChild(node, c => walk(c, fn)); }\n"
                + "for (const sf of sfs) {\n"
                + "  walk(sf, n => {\n"
                + "    if (ts.isFunctionDeclaration(n) && n.name && n.body) {\n"
                + "      const isAsync = (n.modifiers || []).some(m => m.kind === ts.SyntaxKind.AsyncKeyword);\n"
                + "      if (isAsync && n.name.text === 'sendCursor') sendCursors.push(n.body);\n"
                + "      if (!isAsync && n.name.text === 'buildFollowPayload') follows.push(n.body);\n"
                + "    }\n"
                + "    if (ts.isBinaryExpression(n) && n.operatorToken.kind === ts.SyntaxKind.EqualsToken\n"
                + "        && ts.isPropertyAccessExpression(n.left) && ts.isIdentifier(n.left.expression)\n"
                + "        && n.left.expression.text === 'context' && n.left.name.text === 'onRender') {\n"
                + "      if ((ts.isArrowFunction(n.right) || ts.isFunctionExpression(n.right)) && ts.isBlock(n.right.body))\n"
                + "        onRenders.push(n.right.body);\n"
                + "      else throw new Error('unsupported context.onRender handler form');\n"
                + "    }\n"
                + "  });\n"
                + "}\n"
                + "if (sendCursors.length !== 1) throw new Error('expected unique async sendCursor, found ' + sendCursors.length);\n"
                + "if (follows.length !== 1) throw new Error('expected unique buildFollowPayload, found ' + follows.length);\n"
                + "if (onRenders.length !== 1) throw new Error('expected unique context.onRender, found ' + onRenders.length);\n"
                + "let inlineHeaders = false;\n"
                + "walk(sendCursors[0], n => {\n"
                + "  if (ts.isVariableDeclaration(n) && ts.isIdentifier(n.name) && n.name.text === 'headers' && n.initializer && ts.isObjectLiteralExpression(n.initializer)) {\n"
                + "    const props = n.initializer.properties;\n"
                + "    if (props.length === 1 && ts.isPropertyAssignment(props[0])) {\n"
                + "      const key = ts.isStringLiteral(props[0].name) || ts.isIdentifier(props[0].name) ? props[0].name.text : null;\n"
                + "      const val = ts.isStringLiteral(props[0].initializer) ? props[0].initializer.text : null;\n"
                + "      if (key === 'Content-Type' && val === 'application/json') inlineHeaders = true;\n"
                + "    }\n"
                + "  }\n"
                + "});\n"
                + "const retObjs = [];\n"
                + "function walkShallow(node, fn) {\n"
                + "  fn(node);\n"
                + "  ts.forEachChild(node, c => { if (!ts.isFunctionLike(c)) walkShallow(c, fn); });\n"
                + "}\n"
                + "walkShallow(follows[0], n => { if (ts.isReturnStatement(n) && n.expression && ts.isObjectLiteralExpression(n.expression)) retObjs.push(n.expression); });\n"
                + "if (retObjs.length !== 1) throw new Error('expected unique return object, found ' + retObjs.length);\n"
                + "function hasSpread(name) {\n"
                + "  let found = false;\n"
                + "  walk(retObjs[0], n => {\n"
                + "    if ((ts.isSpreadAssignment(n) || ts.isSpreadElement(n)) && ts.isIdentifier(n.expression) && n.expression.text === name)\n"
                + "      found = true;\n"
                + "  });\n"
                + "  return found;\n"
                + "}\n"
                + "let renderInterval = false;\n"
                + "walk(onRenders[0], n => {\n"
                + "  if (ts.isVariableDeclaration(n) && ts.isIdentifier(n.name) && n.name.text === 'minIntervalMs'\n"
                + "      && n.parent && ts.isVariableDeclarationList(n.parent) && (n.parent.flags & ts.NodeFlags.Const) !== 0\n"
                + "      && n.initializer) {\n"
                + "    walk(n.initializer, sub => {\n"
                + "      if (ts.isBinaryExpression(sub) && sub.operatorToken.kind === ts.SyntaxKind.SlashToken\n"
                + "          && ts.isNumericLiteral(sub.left) && sub.left.text === '1000'\n"
                + "          && ts.isPropertyAccessExpression(sub.right) && ts.isIdentifier(sub.right.expression)\n"
                + "          && sub.right.expression.text === 'state' && sub.right.name.text === 'maxHz') {\n"
                + "        renderInterval = true;\n"
                + "      }\n"
                + "    });\n"
                + "  }\n"
                + "});\n"
                + "console.log(JSON.stringify({ no_inline_headers: !inlineHeaders, no_start_spread: !hasSpread('startTime'), no_end_spread: !hasSpread('endTime'), no_render_interval: !renderInterval }));\n";

            var psi = new ProcessStartInfo
            {
                FileName = nodeExe,
                UseShellExecute = false,
                RedirectStandardInput = useStdin,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-e");
            psi.ArgumentList.Add(jsScript);
            psi.ArgumentList.Add(tsModulePath);
            psi.ArgumentList.Add(useStdin ? "1" : "0");
            psi.ArgumentList.Add(repoRoot);
            using (var proc = Process.Start(psi))
            {
                if (proc == null)
                    throw new InvalidOperationException("Failed to start Node.js for TypeScript AST probe.");
                var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                var stderrTask = proc.StandardError.ReadToEndAsync();
                if (useStdin)
                {
                    proc.StandardInput.Write(stdinText ?? string.Empty);
                    proc.StandardInput.Close();
                }
                if (!proc.WaitForExit(30000))
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    throw new TimeoutException("Node.js TypeScript AST probe timed out.");
                }
                var stdout = stdoutTask.GetAwaiter().GetResult();
                var stderr = stderrTask.GetAwaiter().GetResult();
                if (proc.ExitCode != 0)
                    throw new InvalidOperationException("TypeScript AST probe failed (exit " + proc.ExitCode + "): " + stderr);
                return stdout.Trim();
            }
        }

        private static void B1dSsAssertNoNamespaceUsing(IEnumerable<CompilationUnitSyntax> roots, string ns)
        {
            foreach (var root in roots)
            {
                Assert.Empty(root.DescendantNodes().OfType<UsingDirectiveSyntax>()
                    .Where(u => u.Alias == null && string.Equals(u.Name?.ToString(), ns, StringComparison.Ordinal)));
            }
        }

        private static IReadOnlyList<CompilationUnitSyntax> B1dSsParseAcrossProfiles(string relativePath)
        {
            var roots = new List<CompilationUnitSyntax>();
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var files = new List<string> { relativePath };
            var fullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath);
            var decomposedDir = Path.Combine(Path.GetDirectoryName(fullPath), "Decomposed", Path.GetFileNameWithoutExtension(fullPath));
            if (Directory.Exists(decomposedDir))
            {
                foreach (var child in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    files.Add(Path.GetRelativePath(repoRoot, child).Replace('\\', '/'));
                }
            }

            foreach (var file in files)
                roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file));
            Assert.NotEmpty(roots);
            return roots;
        }

        private static MethodDeclarationSyntax[] B1dSsFindMethods(
            IEnumerable<CompilationUnitSyntax> roots,
            string methodName)
        {
            return roots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, methodName, StringComparison.Ordinal))
                .ToArray();
        }
    }
}
