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
using Unity.FoxgloveSDK.UnitTests.TestHelpers;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies Plan 233-B1d Roslyn AST, Python AST, and reflection registry contracts
    /// migrated from Phase 164-49, 164-4, 164-50, 164-51, 164-52, 164-53, 164-5, 164-6, and 164-8 runtime validations.
    /// </summary>
    public sealed class RuntimeSchemaSessionAndTransportContractsTests
    {
        private const string SchemaInfoWriterPath = "Packages/backends/dev.terun.foxglove/Editor/Terun/TerunSchemaInfoWriter.cs";
        private const string ModelValidatorPath = "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunGenerationModelValidator.cs";
        private const string ManifestHasherPath = "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunManifest/TerunManifestHasher.cs";
        private const string AssetRegistryPath = "Packages/backends/dev.terun.foxglove/Runtime/Core/Assets/FoxgloveAssetRegistry.cs";
        private const string SessionParamsPath = "Packages/backends/dev.terun.foxglove/Runtime/Core/Session/FoxgloveSession.Parameters.cs";
        private const string GraphHandlerPath = "Packages/backends/dev.terun.foxglove/Runtime/Core/Session/SessionGraphHandler.cs";
        private const string SessionServicesPath = "Packages/backends/dev.terun.foxglove/Runtime/Core/Session/FoxgloveSession.Services.cs";
        private const string ServiceValidatorPath = "Packages/backends/dev.terun.foxglove/Editor/Terun/TerunServiceValidator.cs";
        private const string DtoReflectionMembersPath = "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunServiceDtoValidation/TerunServiceDtoReflectionMembers.cs";
        private const string ServiceSchemaBuilderPath = "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunServiceSchema/TerunServiceSchemaReflectionBuilder.cs";
        private const string McapDataLoaderPath = "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/DataLoader/McapDataLoader.cs";
        private const string R2fuSelectionPath = "Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimeSelection.cs";
        private const string Phase127SmokePath = "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase127R2FURealProjectSmoke.cs";
        private const string WsSendQueuePath = "Packages/backends/dev.terun.foxglove/Runtime/Transport/WebSocket/WsSendQueue.cs";
        private const string WsConnectionPath = "Packages/backends/dev.terun.foxglove/Runtime/Transport/WebSocket/WsConnection.cs";
        private const string BinaryEncodingPath = "Packages/backends/dev.terun.foxglove/Runtime/Protocol/BinaryEncoding.cs";
        private const string McapReplayEnginePath = "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Replay/McapReplayEngine.cs";
        private const string CursorEndpointPath = "Packages/backends/dev.terun.foxglove/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs";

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

            var pyReport = PythonAstProbeHelpers.B1dRunPythonReport(
                "import ast, json, pathlib, sys\n"
                + "root = pathlib.Path(sys.argv[1])\n"
                + PythonAstProbeHelpers.B1dBuildPythonFacadeAstHelpers()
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
                    + PythonAstProbeHelpers.B1dBuildPythonFacadeAstHelpers()
                    + "fn = find_unique_func([root / 'dup_wait.py'], 'wait_for_subscription')\n"
                    + "print(json.dumps({'ok': fn is not None}))\n";
                Assert.Throws<InvalidOperationException>(() =>
                    PythonAstProbeHelpers.B1dRunPythonReport(checkDupScript, rootOverride: tempRoot));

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
                    + PythonAstProbeHelpers.B1dBuildPythonFacadeAstHelpers()
                    + "files = resolve_facade_files(root / 'my_facade.py')\n"
                    + "fn = find_unique_func(files, 'check_text_boundaries', require_exported_in_all=True)\n"
                    + "print(json.dumps({'name': fn.name, 'file_count': len(files)}))\n";
                var cleanDynReport = PythonAstProbeHelpers.B1dRunPythonReport(facadeScript, rootOverride: tempRoot);
                Assert.Contains("\"name\": \"check_text_boundaries\"", cleanDynReport, StringComparison.Ordinal);

                File.WriteAllText(Path.Combine(pkgDir, "exported_mod.py"),
                    "def check_text_boundaries():\n"
                    + "    return True\n"
                    + "__all__ = [name for name in globals() if not name.startswith('__') and name != 'check_text_boundaries']\n");
                Assert.Throws<InvalidOperationException>(() =>
                    PythonAstProbeHelpers.B1dRunPythonReport(facadeScript, rootOverride: tempRoot));

                File.WriteAllText(Path.Combine(pkgDir, "exported_mod.py"),
                    "def check_text_boundaries():\n"
                    + "    return True\n"
                    + "def _unoptimized_check_text_boundaries():\n"
                    + "    combined = MANIFEST.read_text(encoding='utf-8')\n"
                    + "    return combined\n"
                    + "check_text_boundaries = _unoptimized_check_text_boundaries\n"
                    + "__all__ = [name for name in globals() if not name.startswith('__')]\n");
                Assert.Throws<InvalidOperationException>(() =>
                    PythonAstProbeHelpers.B1dRunPythonReport(facadeScript, rootOverride: tempRoot));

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
                    PythonAstProbeHelpers.B1dRunPythonReport(facadeScript, rootOverride: tempRoot));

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
                    PythonAstProbeHelpers.B1dRunPythonReport(facadeScript, rootOverride: tempRoot));

                File.WriteAllText(Path.Combine(pkgDir, "exported_mod.py"),
                    "def check_text_boundaries():\n"
                    + "    return True\n"
                    + "__all__ = [name for name in globals() if not name.startswith('__')]\n"
                    + "if True:\n"
                    + "    __all__ = ['other_fn']\n");
                Assert.Throws<InvalidOperationException>(() =>
                    PythonAstProbeHelpers.B1dRunPythonReport(facadeScript, rootOverride: tempRoot));

                File.WriteAllText(Path.Combine(pkgDir, "exported_mod.py"),
                    "__all__ = ['other_fn']\n"
                    + "def check_text_boundaries():\n"
                    + "    return True\n");
                Assert.Throws<InvalidOperationException>(() =>
                    PythonAstProbeHelpers.B1dRunPythonReport(facadeScript, rootOverride: tempRoot));

                File.WriteAllText(Path.Combine(pkgDir, "exported_mod.py"),
                    "__all__ = ['other_fn']\n"
                    + "def other_fn():\n"
                    + "    return True\n");
                Assert.Throws<InvalidOperationException>(() =>
                    PythonAstProbeHelpers.B1dRunPythonReport(facadeScript, rootOverride: tempRoot));
            }
            finally
            {
                try { Directory.Delete(tempRoot, recursive: true); } catch { }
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
