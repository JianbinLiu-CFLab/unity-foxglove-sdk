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
    public sealed class RuntimePhase16449To1648SchemaSessionAndTransportContractsTests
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

            var pyReport = B1dSsRunPythonReport(
                "import ast, json, pathlib, sys\n"
                + "root = pathlib.Path(sys.argv[1])\n"
                + "def qname(n):\n"
                + "    if isinstance(n, ast.Name): return n.id\n"
                + "    if isinstance(n, ast.Attribute):\n"
                + "        p = qname(n.value)\n"
                + "        return (p + '.' + n.attr) if p else n.attr\n"
                + "    return ''\n"
                + "def find_func(paths, name):\n"
                + "    for p in paths:\n"
                + "        tree = ast.parse(p.read_text(encoding='utf-8'), filename=str(p))\n"
                + "        for n in ast.walk(tree):\n"
                + "            if isinstance(n, ast.FunctionDef) and n.name == name:\n"
                + "                return n\n"
                + "    return None\n"
                + "p127 = [root / 'Scripts/smoke/ros2/phase127_r2fu_real_project_acceptance.py']\n"
                + "fn_wait = find_func(p127, 'wait_for_subscription')\n"
                + "fn_echo = find_func(p127, 'echo_unity_tick')\n"
                + "def has_sleep2(fn):\n"
                + "    return any(isinstance(n, ast.Call) and qname(n.func) == 'time.sleep' and len(n.args) == 1 and isinstance(n.args[0], ast.Constant) and n.args[0].value in (2, 2.0) for n in ast.walk(fn))\n"
                + "adapter_files = [root / 'Scripts/ros2forunity/windows/humble/validate_ros2forunity_package.py'] + sorted((root / 'Scripts/ros2forunity/windows/humble/validate_ros2forunity_package').glob('*.py'))\n"
                + "fn_text = find_func(adapter_files, 'check_text_boundaries')\n"
                + "no_combined = fn_text is not None and not any(isinstance(n, ast.Assign) and any(isinstance(t, ast.Name) and t.id == 'combined' for t in n.targets) for n in ast.walk(fn_text))\n"
                + "no_manifest_read = fn_text is not None and not any(isinstance(n, ast.Call) and qname(n.func) == 'MANIFEST.read_text' for n in ast.walk(fn_text))\n"
                + "print(json.dumps({\n"
                + "    'wait_clean': fn_wait is not None and not has_sleep2(fn_wait),\n"
                + "    'echo_clean': fn_echo is not None and not has_sleep2(fn_echo),\n"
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

        private static string B1dSsRunPythonReport(string script)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var candidates = OperatingSystem.IsWindows()
                ? new[] { "python", "python3" }
                : new[] { "python3", "python" };
            foreach (var candidate in candidates)
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = candidate,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                    };
                    psi.ArgumentList.Add("-c");
                    psi.ArgumentList.Add(script);
                    psi.ArgumentList.Add(repoRoot);
                    using (var proc = Process.Start(psi))
                    {
                        if (proc == null)
                            continue;
                        var stdout = proc.StandardOutput.ReadToEnd();
                        var stderr = proc.StandardError.ReadToEnd();
                        proc.WaitForExit(30000);
                        if (proc.ExitCode == 0)
                            return stdout.Trim();
                        if (proc.ExitCode == 9009)
                            continue;
                        throw new InvalidOperationException("Python probe failed: " + stderr);
                    }
                }
                catch (System.ComponentModel.Win32Exception)
                {
                }
            }

            throw new InvalidOperationException("Unable to locate Python interpreter for probe.");
        }
    }
}
